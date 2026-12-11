using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NoteManager.App.Interop;
using NoteManager.App.Services;
using NoteManager.App.Ui;
using NoteManager.Core.Config;
using NoteManager.Core.Models;
using NoteManager.Core.Services;
using Windows.Graphics;

namespace NoteManager.App;

public sealed partial class MainWindow : Window
{
    internal AppServices Services { get; }
    internal AppSettings S => Services.Settings;
    internal TrayHost? Tray { get; private set; }
    internal IntPtr Hwnd { get; }
    internal List<(string Action, string Chord)> GlobalHotkeyFailures { get; private set; } = new();

    private readonly DispatcherQueue _dq;
    private readonly DispatcherQueueTimer _saveTimer;
    private readonly DispatcherQueueTimer _cleanupTimer;
    private readonly DispatcherQueueTimer _toastTimer;
    private readonly DispatcherQueueTimer _placementTimer;
    private bool _exiting;
    private bool _everActivated;
    private string? _page;

    internal MainWindow(AppServices services, bool startMinimized)
    {
        Services = services;
        InitializeComponent();
        _dq = DispatcherQueue.GetForCurrentThread();
        Hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragRegion);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (File.Exists(iconPath)) AppWindow.SetIcon(iconPath);
        AppWindow.Title = "Note Manager";
        SystemBackdrop = new MicaBackdrop();

        _saveTimer = _dq.CreateTimer();
        _saveTimer.Interval = TimeSpan.FromMilliseconds(400);
        _saveTimer.IsRepeating = false;
        _saveTimer.Tick += async (_, _) => await SaveNowAsync();

        _cleanupTimer = _dq.CreateTimer();
        _cleanupTimer.Interval = TimeSpan.FromMinutes(10);
        _cleanupTimer.IsRepeating = true;
        _cleanupTimer.Tick += async (_, _) => await RunCleanupAsync();

        _toastTimer = _dq.CreateTimer();
        _toastTimer.IsRepeating = false;
        _toastTimer.Tick += (_, _) => Toast.Visibility = Visibility.Collapsed;

        _placementTimer = _dq.CreateTimer();
        _placementTimer.Interval = TimeSpan.FromSeconds(1);
        _placementTimer.IsRepeating = false;
        _placementTimer.Tick += (_, _) => { CapturePlacement(); _ = Services.SaveSettingsAsync(); };

        Root.Loaded += (_, _) =>
        {
            UiX.Root = Root.XamlRoot;
            UpdateCaptionInset();
            if (Services.StartupWarning != null)
                ShowMessage(InfoBarSeverity.Warning, "Upozorenje", Services.StartupWarning);
        };
        Root.ActualThemeChanged += (_, _) => UpdateCaptionColors();
        Root.PreviewKeyDown += Root_PreviewKeyDown;
        AppWindow.Closing += AppWindow_Closing;
        AppWindow.Changed += (_, e) =>
        {
            if (e.DidPositionChange || e.DidSizeChange || e.DidPresenterChange) { _placementTimer.Stop(); _placementTimer.Start(); }
            if (e.DidSizeChange) UpdateCaptionInset();
        };

        ApplyTheme();
        InitEditor();
        LoadSession();
        ApplyCompact();
        RestorePlacement();

        _ = RunCleanupAsync();
        _cleanupTimer.Start();

        InitTray();
        StartShowListener();
        _ = RefreshCounterAsync();
        StartUpdateChecks();

        if (!startMinimized) ShowFromTray();
    }

    // ------------------------------------------------------------------ prozor, tray, izlaz

    internal void ShowFromTray()
    {
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter op && op.State == OverlappedPresenterState.Minimized) op.Restore();
        Activate();
        if (!_everActivated)
        {
            _everActivated = true;
            if (S.Window.Maximized && AppWindow.Presenter is OverlappedPresenter p) p.Maximize();
        }
        Native.SetForegroundWindow(Hwnd);
    }

    private void InitTray()
    {
        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
            Tray = new TrayHost(iconPath, a => _dq.TryEnqueue(() => a()));
            Tray.DoubleClicked += ShowFromTray;
            Tray.MenuCommand += OnTrayCommand;
            Tray.HotkeyPressed += a => ExecuteAction(a, fromGlobal: true);
            ApplyGlobalHotkeys();
        }
        catch (Exception ex) { Log.Error("tray", ex); }
    }

    private void StartShowListener()
    {
        var ev = Program.ShowEvent;
        if (ev == null) return;
        var t = new Thread(() =>
        {
            while (true)
            {
                try { ev.WaitOne(); } catch { return; }
                if (_exiting) return;
                _dq.TryEnqueue(ShowFromTray);
            }
        }) { IsBackground = true, Name = "NoteManager.ShowListener" };
        t.Start();
    }

    private void OnTrayCommand(int cmd)
    {
        switch (cmd)
        {
            case TrayHost.CmdShow: ShowFromTray(); break;
            case TrayHost.CmdNew: ShowFromTray(); ShowEditor(); NewTab(); break;
            case TrayHost.CmdHistory: ShowFromTray(); ShowPage("history"); break;
            case TrayHost.CmdSettings: ShowFromTray(); ShowPage("settings"); break;
            case TrayHost.CmdExit: ExitApp(); break;
        }
    }

    private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_exiting) return;
        if (S.General.CloseToTray && Tray != null)
        {
            args.Cancel = true;
            CapturePlacement();
            _ = Services.SaveSettingsAsync();
            _ = SaveNowAsync();
            AppWindow.Hide();
            return;
        }
        args.Cancel = true;
        ExitApp();
    }

    /// <summary>Bezbedan izlaz: sinhrono čuva sve podatke, pa završava proces.</summary>
    internal void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        _saveTimer.Stop();
        _cleanupTimer.Stop();
        CommitFocusedField();
        try
        {
            Services.Db.SaveSession(SnapshotTabs(), _active?.TabId);
            foreach (var t in _tabs.Where(t => t.Counted)) Services.Db.UpdateCountedEntry(t.EntryId, t.Fields);
        }
        catch (Exception ex) { Log.Error("exit-save", ex); }
        CapturePlacement();
        Services.SaveSettingsNow();
        try { Tray?.Dispose(); } catch { }
        try { Services.Dispose(); } catch { }
        try { Program.ShowEvent?.Set(); } catch { }
        Close();
        Application.Current.Exit();
    }

    private void CapturePlacement()
    {
        if (AppWindow.Presenter is not OverlappedPresenter op) return;
        if (op.State == OverlappedPresenterState.Minimized) return;
        S.Window.Maximized = op.State == OverlappedPresenterState.Maximized;
        if (!S.Window.Maximized && AppWindow.IsVisible)
        {
            S.Window.X = AppWindow.Position.X;
            S.Window.Y = AppWindow.Position.Y;
            S.Window.Width = AppWindow.Size.Width;
            S.Window.Height = AppWindow.Size.Height;
        }
    }

    /// <summary>Vraća veličinu i poziciju; ako monitor više nije dostupan, prozor ide na vidljivi ekran.</summary>
    private void RestorePlacement()
    {
        var w = S.Window;
        var primary = DisplayArea.Primary.WorkArea;
        if (w.Width >= 360 && w.Height >= 300 && w.X != int.MinValue)
        {
            var rect = new RectInt32(w.X, w.Y, w.Width, w.Height);
            // naslovna traka mora biti na nekom postojećem ekranu
            var titleProbe = new RectInt32(w.X + 40, w.Y + 4, Math.Max(1, w.Width - 80), 24);
            var area = DisplayArea.GetFromRect(titleProbe, DisplayAreaFallback.None);
            if (area != null)
            {
                var wa = area.WorkArea;
                rect.Width = Math.Min(rect.Width, wa.Width);
                rect.Height = Math.Min(rect.Height, wa.Height);
                AppWindow.MoveAndResize(rect);
                return;
            }
            int width = Math.Min(w.Width, primary.Width), height = Math.Min(w.Height, primary.Height);
            AppWindow.MoveAndResize(new RectInt32(primary.X + (primary.Width - width) / 2, primary.Y + (primary.Height - height) / 2, width, height));
            return;
        }
        var scale = GetScale();
        int dw = Math.Min((int)(1000 * scale), primary.Width), dh = Math.Min((int)(780 * scale), primary.Height);
        AppWindow.MoveAndResize(new RectInt32(primary.X + (primary.Width - dw) / 2, primary.Y + (primary.Height - dh) / 2, dw, dh));
    }

    private double GetScale()
    {
        try { return GetDpiForWindow(Hwnd) / 96.0; } catch { return 1.0; }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);

    private void UpdateCaptionInset()
    {
        var scale = Root.XamlRoot?.RasterizationScale ?? GetScale();
        var inset = AppWindow.TitleBar.RightInset / scale;
        NavButtons.Margin = new Thickness(0, 0, Math.Max(inset, 0) + 4, 0);
    }

    // ------------------------------------------------------------------ tema i kompaktni režim

    internal void ApplyTheme()
    {
        Root.RequestedTheme = S.Appearance.Theme switch
        {
            ThemeMode.Light => ElementTheme.Light,
            ThemeMode.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        UpdateCaptionColors();
    }

    private void UpdateCaptionColors()
    {
        var tb = AppWindow.TitleBar;
        bool dark = Root.ActualTheme == ElementTheme.Dark;
        tb.ButtonBackgroundColor = Colors.Transparent;
        tb.ButtonInactiveBackgroundColor = Colors.Transparent;
        tb.ButtonForegroundColor = dark ? Colors.White : Colors.Black;
        tb.ButtonInactiveForegroundColor = dark ? Windows.UI.Color.FromArgb(255, 150, 150, 150) : Windows.UI.Color.FromArgb(255, 120, 120, 120);
        tb.ButtonHoverBackgroundColor = dark ? Windows.UI.Color.FromArgb(30, 255, 255, 255) : Windows.UI.Color.FromArgb(20, 0, 0, 0);
        tb.ButtonHoverForegroundColor = dark ? Colors.White : Colors.Black;
        tb.ButtonPressedBackgroundColor = dark ? Windows.UI.Color.FromArgb(50, 255, 255, 255) : Windows.UI.Color.FromArgb(40, 0, 0, 0);
    }

    internal void ApplyCompact()
    {
        bool c = S.Appearance.Compact;
        EditorStack.Spacing = c ? 4 : 10;
        EditorStack.Padding = c ? new Thickness(12, 6, 12, 6) : new Thickness(20, 14, 20, 14);
        foreach (var b in new[] { ProblemBox, KayakoBox, PortalBox }) b.MinHeight = c ? 44 : 72;
        PasteBox.MaxHeight = c ? 34 : 90;
        IdRow.ColumnSpacing = MenuRow.ColumnSpacing = c ? 8 : 12;
        BottomBar.Padding = c ? new Thickness(12, 6, 12, 4) : new Thickness(20, 10, 20, 8);
        BottomBar.RowSpacing = c ? 2 : 6;
    }

    // ------------------------------------------------------------------ obaveštenja

    internal void ShowToast(string text, bool error = false)
    {
        if (!error && !S.Notifications.CopyToastEnabled) return;
        ToastText.Text = text;
        ToastIcon.Glyph = error ? "" : "";
        ToastIcon.Foreground = new SolidColorBrush(error ? UiX.ParseColor("#EF4444") : UiX.ParseColor("#22C55E"));
        Toast.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(error ? Math.Max(4, S.Notifications.CopyToastSeconds) : S.Notifications.CopyToastSeconds);
        _toastTimer.Start();
    }

    internal void ShowMessage(InfoBarSeverity severity, string title, string message, params (string Label, Action Click)[] actions)
    {
        MessageBar.Severity = severity;
        MessageBar.Title = title;
        MessageBar.Message = message;
        if (actions.Length > 0)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 8) };
            foreach (var (label, click) in actions)
            {
                var b = new Button { Content = label };
                b.Click += (_, _) => { MessageBar.IsOpen = false; click(); };
                row.Children.Add(b);
            }
            MessageBar.Content = row;
        }
        else MessageBar.Content = null;
        MessageBar.IsOpen = true;
    }

    private void MessageBar_Closed(InfoBar sender, InfoBarClosedEventArgs args) => sender.Content = null;

    // ------------------------------------------------------------------ pomoćne sekcije

    internal void ShowPage(string page)
    {
        CommitFocusedField();
        _page = page;
        UIElement content;
        switch (page)
        {
            case "history": PageTitle.Text = "Istorija"; content = new Views.HistoryView(this); break;
            case "templates": PageTitle.Text = "Šabloni"; content = new Views.TemplatesView(this); break;
            case "stats": PageTitle.Text = "Statistika"; content = new Views.StatsView(this); break;
            default: PageTitle.Text = "Podešavanja"; content = new Views.SettingsView(this); break;
        }
        PageContent.Content = content;
        EditorView.Visibility = Visibility.Collapsed;
        PageHost.Visibility = Visibility.Visible;
    }

    internal void ShowEditor()
    {
        if (_page == null) return;
        _page = null;
        PageContent.Content = null;
        PageHost.Visibility = Visibility.Collapsed;
        EditorView.Visibility = Visibility.Visible;
        RefreshMenus();
        if (_active != null) LoadTabIntoEditor(_active);
        _ = RefreshCounterAsync();
    }

    private void HistoryNav_Click(object sender, RoutedEventArgs e) => TogglePage("history");
    private void TemplatesNav_Click(object sender, RoutedEventArgs e) => TogglePage("templates");
    private void StatsNav_Click(object sender, RoutedEventArgs e) => TogglePage("stats");
    private void SettingsNav_Click(object sender, RoutedEventArgs e) => TogglePage("settings");
    private void BackToEditor_Click(object sender, RoutedEventArgs e) => ShowEditor();

    private void TogglePage(string page)
    {
        if (_page == page) ShowEditor(); else ShowPage(page);
    }

    /// <summary>Primena svih podešavanja (posle uvoza ili vraćanja fabričkih podešavanja).</summary>
    internal async Task ApplyAllSettings()
    {
        ApplyTheme();
        ApplyCompact();
        RefreshMenus();
        ApplyCopyButtons();
        RefreshAllTabHeaders();
        ApplyGlobalHotkeys();
        try { AutoStart.Apply(S.General.StartWithWindows, S.General.StartMinimized); }
        catch (Exception ex) { Log.Error("autostart", ex); }
        await RunCleanupAsync();
    }

    // ------------------------------------------------------------------ automatsko čišćenje

    internal async Task RunCleanupAsync()
    {
        int days = S.Storage.RetentionDays;
        try
        {
            await Task.Run(() => Services.Db.Cleanup(days));
            bool changed = false;
            foreach (var t in _tabs) changed |= EntryLogic.PurgeExpiredUndo(t, days, DateTimeOffset.Now);
            if (changed) { UpdateUndoButton(); ScheduleSave(); }
        }
        catch (Exception ex) { Log.Error("cleanup", ex); }
    }
}

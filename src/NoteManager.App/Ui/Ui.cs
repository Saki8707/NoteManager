using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace NoteManager.App.Ui;

/// <summary>Pomoćne funkcije za pravljenje interfejsa iz koda i dijaloge.</summary>
internal static class UiX
{
    public static XamlRoot? Root;
    private static bool _dialogOpen;

    public static Color ParseColor(string? hex)
    {
        if (string.IsNullOrEmpty(hex) || hex.Length != 7 || hex[0] != '#') return Colors.Gray;
        try
        {
            return Color.FromArgb(255,
                Convert.ToByte(hex.Substring(1, 2), 16),
                Convert.ToByte(hex.Substring(3, 2), 16),
                Convert.ToByte(hex.Substring(5, 2), 16));
        }
        catch { return Colors.Gray; }
    }

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static Microsoft.UI.Xaml.Shapes.Ellipse Dot(string hex, double size = 9) => new()
    {
        Width = size, Height = size, Fill = new SolidColorBrush(ParseColor(hex)), VerticalAlignment = VerticalAlignment.Center,
    };

    public static TextBlock Text(string s, double size = 14, bool bold = false, bool secondary = false, bool wrap = false)
    {
        var t = new TextBlock { Text = s, FontSize = size, VerticalAlignment = VerticalAlignment.Center };
        if (bold) t.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        if (secondary) t.Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];
        if (wrap) t.TextWrapping = TextWrapping.Wrap;
        return t;
    }

    public static TextBlock Header(string s) => new()
    {
        Text = s, Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"], Margin = new Thickness(0, 8, 0, 4),
    };

    public static TextBlock Caption(string s) => new()
    {
        Text = s, FontSize = 12, TextWrapping = TextWrapping.Wrap,
        Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
    };

    public static Button Button(string label, RoutedEventHandler click, string? glyph = null, string? tooltip = null, bool accent = false)
    {
        var b = new Button();
        if (glyph != null)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            sp.Children.Add(new FontIcon { Glyph = glyph, FontSize = 13 });
            if (!string.IsNullOrEmpty(label)) sp.Children.Add(new TextBlock { Text = label });
            b.Content = sp;
        }
        else b.Content = label;
        b.Click += click;
        if (tooltip != null) ToolTipService.SetToolTip(b, tooltip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, string.IsNullOrEmpty(label) ? tooltip ?? "" : label);
        if (accent) b.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        return b;
    }

    public static Button IconButton(string glyph, string tooltip, RoutedEventHandler click)
    {
        var b = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = 13 },
            Padding = new Thickness(6), MinWidth = 0, Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0),
        };
        ToolTipService.SetToolTip(b, tooltip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, tooltip);
        b.Click += click;
        return b;
    }

    public static StackPanel Row(double spacing = 8, params UIElement[] children)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        foreach (var c in children) sp.Children.Add(c);
        return sp;
    }

    public static StackPanel Column(double spacing = 8, params UIElement[] children)
    {
        var sp = new StackPanel { Spacing = spacing };
        foreach (var c in children) sp.Children.Add(c);
        return sp;
    }

    public static Border Card(UIElement child) => new()
    {
        Child = child,
        Padding = new Thickness(16),
        CornerRadius = new CornerRadius(8),
        Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
        BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
        BorderThickness = new Thickness(1),
    };

    public static ToggleSwitch Toggle(string header, bool value, Action<bool> changed, string? on = "Uključeno", string? off = "Isključeno")
    {
        var t = new ToggleSwitch { Header = header, IsOn = value, OnContent = on, OffContent = off };
        t.Toggled += (_, _) => changed(t.IsOn);
        return t;
    }

    // ------------------------------------------------------------------ dijalozi

    private static async Task<ContentDialogResult> ShowAsync(ContentDialog d)
    {
        if (Root == null || _dialogOpen) return ContentDialogResult.None;
        d.XamlRoot = Root;
        d.Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"];
        if (Root.Content is FrameworkElement fe) d.RequestedTheme = fe.ActualTheme;
        _dialogOpen = true;
        try { return await d.ShowAsync(); }
        finally { _dialogOpen = false; }
    }

    public static bool DialogOpen => _dialogOpen;

    public static async Task<bool> Confirm(string title, string message, string yes = "Da", string no = "Otkaži", bool destructive = false)
    {
        var d = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = yes,
            CloseButtonText = no,
            DefaultButton = destructive ? ContentDialogButton.Close : ContentDialogButton.Primary,
        };
        return await ShowAsync(d) == ContentDialogResult.Primary;
    }

    public static async Task Info(string title, string message)
    {
        var d = new ContentDialog
        {
            Title = title,
            Content = new ScrollViewer { Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true }, MaxHeight = 420 },
            CloseButtonText = "Zatvori",
        };
        await ShowAsync(d);
    }

    /// <summary>Izbor jedne od ponuđenih vrednosti. Vraća null ako je otkazano.</summary>
    public static async Task<string?> Choose(string title, string message, IReadOnlyList<string> options, string ok = "Izaberi")
    {
        var rb = new RadioButtons();
        foreach (var o in options) rb.Items.Add(o);
        rb.SelectedIndex = 0;
        var d = new ContentDialog
        {
            Title = title,
            Content = Column(10, new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, rb),
            PrimaryButtonText = ok,
            CloseButtonText = "Otkaži",
            DefaultButton = ContentDialogButton.Primary,
        };
        return await ShowAsync(d) == ContentDialogResult.Primary ? rb.SelectedItem as string : null;
    }

    public static async Task<string?> Prompt(string title, string label, string initial, bool multiline = false, string ok = "Sačuvaj")
    {
        // AcceptsReturn MORA biti postavljen pre Text, inače TextBox odseca tekst posle prvog reda
        var tb = new TextBox { Header = label, AcceptsReturn = multiline, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap, MinWidth = 360 };
        tb.Text = initial;
        if (multiline) tb.MinHeight = 120;
        var d = new ContentDialog
        {
            Title = title, Content = tb, PrimaryButtonText = ok, CloseButtonText = "Otkaži", DefaultButton = ContentDialogButton.Primary,
        };
        d.Opened += (_, _) => { tb.Focus(FocusState.Programmatic); tb.SelectAll(); };
        return await ShowAsync(d) == ContentDialogResult.Primary ? tb.Text : null;
    }

    /// <summary>Dijalog sa proizvoljnim sadržajem; vraća true za primarno dugme.</summary>
    public static async Task<bool> Custom(string title, UIElement content, string ok = "Sačuvaj", Func<bool>? validate = null)
    {
        var d = new ContentDialog
        {
            Title = title, Content = content, PrimaryButtonText = ok, CloseButtonText = "Otkaži", DefaultButton = ContentDialogButton.Primary,
        };
        if (validate != null) d.PrimaryButtonClick += (_, e) => { if (!validate()) e.Cancel = true; };
        return await ShowAsync(d) == ContentDialogResult.Primary;
    }
}

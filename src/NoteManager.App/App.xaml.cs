using Microsoft.UI.Xaml;
using NoteManager.App.Services;

namespace NoteManager.App;

public partial class App : Application
{
    private MainWindow? _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            Log.Error("unhandled", e.Exception);
            e.Handled = true; // podaci su već automatski sačuvani; aplikacija nastavlja rad
        };
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error("task", e.Exception); e.SetObserved(); };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        AppServices services;
        try { services = new AppServices(); }
        catch (Exception ex)
        {
            Log.Error("startup", ex);
            var w = new Window { Title = "Note Manager – greška" };
            w.Content = new Microsoft.UI.Xaml.Controls.TextBlock
            {
                Text = "Note Manager ne može da se pokrene: lokalni podaci nisu dostupni (" + ex.GetType().Name + ").\n" +
                       "Proverite folder " + AppServices.DataDir,
                Margin = new Thickness(24), TextWrapping = TextWrapping.Wrap,
            };
            w.Activate();
            return;
        }
        _window = new MainWindow(services, Program.StartMinimized);
    }
}

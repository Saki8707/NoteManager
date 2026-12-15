using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace NoteManager.App;

public static class Program
{
    private const string MutexName = @"Local\NoteManager.SingleInstance.v1";
    private const string ShowEventName = @"Local\NoteManager.ShowWindow.v1";

    internal static EventWaitHandle? ShowEvent;
    internal static bool StartMinimized;

    [STAThread]
    public static int Main(string[] args)
    {
        // Velopack mora da se izvrši prvi: obrađuje instalaciju/ažuriranje/deinstalaciju i tada sam završava proces.
        // Automatska primena preuzetih paketa je isključena — instalira se samo paket čiji je potpis proveren.
        Velopack.VelopackApp.Build()
            .SetAutoApplyOnStartup(false)
            .OnFirstRun(_ => Services.InstallHooks.RemoveLegacyInstall("first-run"))
            .OnBeforeUninstallFastCallback(_ => Services.InstallHooks.BeforeUninstall())
            .Run();

        using var mutex = new Mutex(true, MutexName, out bool isFirst);
        if (!isFirst)
        {
            // Već radi jedna instanca: zatraži da prikaže prozor i izađi.
            try
            {
                using var ev = EventWaitHandle.OpenExisting(ShowEventName);
                ev.Set();
            }
            catch { }
            return 0;
        }
        ShowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        StartMinimized = args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(p =>
        {
            var ctx = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(ctx);
            _ = new App();
        });
        GC.KeepAlive(mutex);
        return 0;
    }
}

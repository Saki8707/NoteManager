using System.Net.Http;
using NoteManager.Core.Data;
using NoteManager.Core.Updates;

namespace NoteManager.App.Services;

/// <summary>
/// Ažuriranja preko javnih GitHub Releases (Velopack). Bez tokena i bez prijave.
/// Ceo tok instalacije je u <see cref="UpdateCoordinator"/> (Core, pokriven testovima):
/// potpis → preuzimanje → provera (uz jedan pokušaj sa punim paketom ako delta ne prođe) →
/// čuvanje stanja → rezervna kopija + provera kopije → instalacija.
/// </summary>
internal sealed class UpdateService
{
    public const string RepoUrl = "https://github.com/Saki8707/NoteManager";
    public const string PackageId = "NoteManagerApp";
    private const int KeepBackups = 3;

    private readonly IUpdateClient? _client;
    private static readonly HttpClient Http = CreateHttp();
    private readonly IUpdateLog _log = AppServices.UpdateLog;

    public UpdateCandidate? Available { get; private set; }
    public DateTimeOffset? LastCheck { get; private set; }
    public string? LastError { get; private set; }
    public bool Busy { get; private set; }
    public event Action? StateChanged;

    public UpdateService()
    {
        try { _client = new VelopackUpdateClient(RepoUrl, AssemblyVersion); }
        catch (Exception ex) { Log.Error("update-init", ex); }
    }

    private static string AssemblyVersion => typeof(App).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    /// <summary>Ažuriranje radi samo za instalaciju preko Setup.exe i kada nije pokrenuto iz druge aplikacije.</summary>
    public bool IsInstalled => _client?.IsInstalled == true;
    public bool BlockedByForeignPackage => AppServices.ForeignPackage != null;
    public bool CanUpdate => IsInstalled && !BlockedByForeignPackage;

    public string CurrentVersion => _client?.CurrentVersion ?? AssemblyVersion;
    public string? AvailableVersion => Available?.Version;
    public string? AvailableNotes => Available?.NotesMarkdown;

    private static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("NoteManager-Updater");
        return h;
    }

    private void Changed() => StateChanged?.Invoke();

    /// <summary>Proverava GitHub Releases. Ne preuzima i ne instalira ništa.</summary>
    public async Task<bool> CheckAsync()
    {
        if (_client == null || !CanUpdate || Busy) return false;
        Busy = true; LastError = null; Changed();
        try
        {
            Available = await _client.CheckAsync(CancellationToken.None);
            LastCheck = DateTimeOffset.Now;
            _log.Write("check", $"current={CurrentVersion} available={(Available?.Version ?? "-")} deltas={(Available?.HasDeltas.ToString() ?? "-")}");
            return Available != null;
        }
        catch (Exception ex)
        {
            Log.Error("update-check", ex);
            _log.Write("check-failed", ex.GetType().Name);
            LastError = UpdateCoordinator.IsNetwork(ex)
                ? "Nema veze sa GitHub-om. Proverite internet i pokušajte ponovo."
                : "Provera ažuriranja nije uspela.";
            return false;
        }
        finally { Busy = false; Changed(); }
    }

    /// <summary>
    /// Instalira dostupnu verziju. Vraća poruku o grešci ili null (tada se proces gasi radi instalacije).
    /// <paramref name="saveState"/> čuva podatke; <paramref name="restoreAfterFailure"/> vraća aplikaciju u normalan rad.
    /// </summary>
    public async Task<string?> InstallAsync(Action<int> progress, AppServices services, Action saveState, Action restoreAfterFailure)
    {
        if (_client == null || Available == null) return "Nema dostupnog ažuriranja.";
        if (!CanUpdate) return "Ažuriranje nije moguće u ovom režimu rada.";
        Busy = true; LastError = null; Changed();
        try
        {
            var backup = new AppUpdateBackup(services, KeepBackups);
            var coord = new UpdateCoordinator(_client, new HttpSignatureFetcher(Http, RepoUrl), backup, _log, UpdateSigningKey.PublicKey);
            var outcome = await coord.InstallAsync(Available, progress, saveState, restoreAfterFailure, CancellationToken.None);
            if (outcome.Status == UpdateStatus.Applied) return null;
            Log.Error("update-" + outcome.Status.ToString().ToLowerInvariant(), new InvalidOperationException(outcome.VerifyCode?.ToString() ?? outcome.Status.ToString()));
            return outcome.Message;
        }
        catch (Exception ex)
        {
            Log.Error("update-install", ex);
            _log.Write("install-exception", ex.GetType().Name);
            restoreAfterFailure();
            return "Ažuriranje nije uspelo. Trenutna verzija nastavlja da radi.";
        }
        finally { Busy = false; Changed(); }
    }

    /// <summary>Rezervna kopija iz baze koju aplikacija stvarno koristi, sa proverom pre instalacije.</summary>
    private sealed class AppUpdateBackup : IUpdateBackup
    {
        private readonly AppServices _s;
        private readonly int _keep;
        public AppUpdateBackup(AppServices s, int keep) { _s = s; _keep = keep; }

        public Task<BackupResult> CreateAndVerifyAsync(string fromVersion, string toVersion, CancellationToken ct) => Task.Run(() =>
        {
            var root = Path.Combine(AppServices.DataDir, "backups");
            var name = $"pre-update-{fromVersion}-to-{toVersion}-{DateTime.Now:yyyyMMdd-HHmmss}";
            var r = DataBackup.CreateAndVerify(_s.Db, _s.Protector, AppServices.DataDir, Path.Combine(root, name));
            if (r.Ok) DataBackup.Prune(root, _keep);
            return new BackupResult(r.Ok, r.Error, name);
        }, ct);
    }
}

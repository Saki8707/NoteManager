using System.Net.Http;
using NoteManager.Core.Updates;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace NoteManager.App.Services;

/// <summary>
/// Ažuriranja preko javnih GitHub Releases (Velopack). Bez tokena i bez prijave.
/// Tok: provera → (potvrda korisnika) → preuzimanje → provera SHA256 i digitalnog potpisa →
/// rezervna kopija podataka → čuvanje stanja → instalacija i ponovno pokretanje.
/// </summary>
internal sealed class UpdateService
{
    public const string RepoUrl = "https://github.com/Saki8707/NoteManager";
    public const string PackageId = "NoteManagerApp";
    private const int KeepBackups = 3;

    private readonly UpdateManager? _mgr;
    private static readonly HttpClient Http = CreateHttp();

    public UpdateInfo? Available { get; private set; }
    public DateTimeOffset? LastCheck { get; private set; }
    public string? LastError { get; private set; }
    public bool Busy { get; private set; }
    public event Action? StateChanged;

    public UpdateService()
    {
        try
        {
            _mgr = new UpdateManager(new GithubSource(RepoUrl, null, false), new UpdateOptions { AllowVersionDowngrade = false });
        }
        catch (Exception ex) { Log.Error("update-init", ex); }
    }

    /// <summary>Ažuriranje radi samo kada je aplikacija instalirana preko Setup.exe (Velopack).</summary>
    public bool IsInstalled
    {
        get { try { return _mgr?.IsInstalled == true; } catch { return false; } }
    }

    public string CurrentVersion
    {
        get
        {
            try { if (_mgr?.CurrentVersion is { } v) return v.ToString(); } catch { }
            return typeof(App).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        }
    }

    public string? AvailableVersion => Available?.TargetFullRelease.Version.ToString();
    public string? AvailableNotes => Available?.TargetFullRelease.NotesMarkdown;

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
        if (_mgr == null || !IsInstalled || Busy) return false;
        Busy = true; LastError = null; Changed();
        try
        {
            Available = await _mgr.CheckForUpdatesAsync();
            LastCheck = DateTimeOffset.Now;
            return Available != null;
        }
        catch (Exception ex)
        {
            Log.Error("update-check", ex);
            LastError = ex is HttpRequestException or TaskCanceledException
                ? "Nema veze sa GitHub-om. Proverite internet i pokušajte ponovo."
                : "Provera ažuriranja nije uspela.";
            return false;
        }
        finally { Busy = false; Changed(); }
    }

    /// <summary>
    /// Preuzima i proverava paket, pravi rezervnu kopiju podataka, poziva <paramref name="saveState"/>
    /// i tek onda instalira i ponovo pokreće aplikaciju. Ako bilo koji korak ne uspe, ništa se ne instalira
    /// i aplikacija nastavlja da radi u postojećoj verziji. Vraća poruku o grešci ili null (proces se tada gasi).
    /// </summary>
    public async Task<string?> DownloadVerifyAndApplyAsync(Action<int> progress, Func<string, Task> backup, Action saveState)
    {
        if (_mgr == null || Available == null) return "Nema dostupnog ažuriranja.";
        if (!UpdateSignature.IsConfigured) return "Aplikacija nema javni ključ za proveru potpisa.";
        var info = Available;
        var asset = info.TargetFullRelease;
        var version = asset.Version.ToString();
        Busy = true; LastError = null; Changed();
        try
        {
            await _mgr.DownloadUpdatesAsync(info, progress);

            // 1) kriptografska provera autentičnosti
            var path = Path.Combine(VelopackLocator.Current.PackagesDir!, asset.FileName);
            var sigUrl = $"{RepoUrl}/releases/download/v{version}/{UpdateSignature.SignatureAssetName(PackageId, version)}";
            SignatureDocument? doc = null;
            try { doc = UpdateSignature.ParseDocument(await Http.GetStringAsync(sigUrl)); }
            catch (HttpRequestException ex) when (ex.StatusCode is null || (int)ex.StatusCode >= 500 || ex.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
            {
                // problem sa vezom ili GitHub-om, a ne nedostajući potpis: ništa se ne instalira, pokušati kasnije
                TryDelete(path);
                Log.Error("update-signature-download", ex);
                return "Potpis ažuriranja nije mogao da se preuzme (veza sa GitHub-om). Ništa nije instalirano — pokušajte ponovo kasnije.";
            }
            catch (TaskCanceledException ex)
            {
                TryDelete(path);
                Log.Error("update-signature-download", ex);
                return "Preuzimanje potpisa je isteklo (veza sa GitHub-om). Ništa nije instalirano — pokušajte ponovo kasnije.";
            }
            catch (HttpRequestException) { /* 404 i slično: potpis ne postoji → doc ostaje null → odbijeno */ }
            var err = UpdateSignature.VerifyPackage(path, asset.PackageId, version, asset.SHA256, doc, UpdateSigningKey.PublicKey);
            if (err != null)
            {
                TryDelete(path);
                Log.Error("update-signature", new InvalidDataException(err));
                return "Ažuriranje je odbijeno: " + err + " Ništa nije instalirano.";
            }

            // 2) rezervna kopija podataka (za ručni povratak ako zatreba)
            var dir = Path.Combine(AppServices.DataDir, "backups", $"pre-update-{CurrentVersion}-to-{version}-{DateTime.Now:yyyyMMdd-HHmmss}");
            Directory.CreateDirectory(dir);
            await backup(dir);
            PruneBackups();

            // 3) sačuvaj sve i instaliraj — Velopack zamenjuje verziju atomski; ako primena ne uspe,
            //    ostaje i ponovo se pokreće prethodna verzija.
            saveState();
            _mgr.ApplyUpdatesAndRestart(asset);
            return null;
        }
        catch (Exception ex)
        {
            Log.Error("update-apply", ex);
            return ex is HttpRequestException or TaskCanceledException
                ? "Preuzimanje nije uspelo (veza sa GitHub-om). Trenutna verzija nastavlja da radi."
                : "Ažuriranje nije uspelo. Trenutna verzija nastavlja da radi.";
        }
        finally { Busy = false; Changed(); }
    }

    private static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { } }

    private static void PruneBackups()
    {
        try
        {
            var root = new DirectoryInfo(Path.Combine(AppServices.DataDir, "backups"));
            foreach (var d in root.GetDirectories("pre-update-*").OrderByDescending(d => d.CreationTimeUtc).Skip(KeepBackups))
                d.Delete(true);
        }
        catch (Exception ex) { Log.Error("backup-prune", ex); }
    }
}

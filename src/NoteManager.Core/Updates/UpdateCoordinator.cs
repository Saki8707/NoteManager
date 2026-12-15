using System.Net;
using System.Net.Http;

namespace NoteManager.Core.Updates;

/// <summary>Dostupna nova verzija (nezavisno od Velopack-a, da bi logika mogla da se testira).</summary>
public sealed record UpdateCandidate(string PackageId, string Version, string FileName, string? Sha256, string? NotesMarkdown, bool HasDeltas)
{
    /// <summary>Izvorni objekat biblioteke za ažuriranje (Velopack UpdateInfo).</summary>
    public object? Native { get; init; }
}

public interface IUpdateClient
{
    bool IsInstalled { get; }
    string CurrentVersion { get; }
    Task<UpdateCandidate?> CheckAsync(CancellationToken ct);
    /// <summary>Preuzima paket. forceFull=true: bez delta paketa, samo pun paket.</summary>
    Task DownloadAsync(UpdateCandidate c, bool forceFull, Action<int> progress, CancellationToken ct);
    string GetPackagePath(UpdateCandidate c);
    void DeletePackage(UpdateCandidate c);
    /// <summary>Zatvara aplikaciju, instalira i ponovo je pokreće. Ako uspe, ne vraća se.</summary>
    void ApplyAndRestart(UpdateCandidate c);
}

public enum SignatureFetchStatus { Ok, NotFound, Invalid, NetworkError }

public sealed record SignatureFetchResult(SignatureFetchStatus Status, SignatureDocument? Document, int? HttpStatus);

public interface ISignatureFetcher
{
    Task<SignatureFetchResult> FetchAsync(string packageId, string version, CancellationToken ct);
}

public sealed record BackupResult(bool Ok, string? Error, string? FolderName);

public interface IUpdateBackup
{
    /// <summary>Pravi rezervnu kopiju podataka i proverava je (integritet, potpunost, aktuelnost).</summary>
    Task<BackupResult> CreateAndVerifyAsync(string fromVersion, string toVersion, CancellationToken ct);
}

/// <summary>Dnevnik ažuriranja: samo događaji, kodovi, verzije, veličine i skraćeni kontrolni zbirovi.</summary>
public interface IUpdateLog
{
    void Write(string evt, string details);
}

public enum UpdateStatus { Applied, Rejected, NetworkError, BackupFailed, SaveFailed, ApplyFailed, Error }

public sealed record UpdateOutcome(UpdateStatus Status, string Message, VerifyCode? VerifyCode = null, bool UsedFullFallback = false);

/// <summary>
/// Tok instalacije ažuriranja. Redosled je obavezan i ne može se preskočiti:
/// preuzimanje → provera SHA256 i potpisa (pun paket; ako delta paket ne prođe — jednom ponovo kao pun paket
/// i ponovna provera) → čuvanje stanja → rezervna kopija + provera kopije → instalacija.
/// Bilo koji neuspeh = ništa se ne instalira i trenutna verzija nastavlja da radi.
/// </summary>
public sealed class UpdateCoordinator
{
    private readonly IUpdateClient _client;
    private readonly ISignatureFetcher _sig;
    private readonly IUpdateBackup _backup;
    private readonly IUpdateLog _log;
    private readonly string _publicKey;

    public UpdateCoordinator(IUpdateClient client, ISignatureFetcher sig, IUpdateBackup backup, IUpdateLog log, string publicKey)
    {
        _client = client; _sig = sig; _backup = backup; _log = log; _publicKey = publicKey;
    }

    public async Task<UpdateOutcome> InstallAsync(UpdateCandidate c, Action<int> progress, Action saveState, Action? onSaveRollback, CancellationToken ct)
    {
        var from = _client.CurrentVersion;
        _log.Write("update-start", $"from={from} to={c.Version} deltas={c.HasDeltas}");
        if (string.IsNullOrWhiteSpace(_publicKey))
            return Fail(new(UpdateStatus.Rejected, "Aplikacija nema javni ključ za proveru potpisa.", VerifyCode.NoPublicKey));

        // 1) potpis (mali fajl) — bez njega nema svrhe preuzimati paket
        var sig = await _sig.FetchAsync(c.PackageId, c.Version, ct);
        _log.Write("signature-fetch", $"status={sig.Status} http={(sig.HttpStatus?.ToString() ?? "-")}");
        if (sig.Status == SignatureFetchStatus.NetworkError)
            return Fail(new(UpdateStatus.NetworkError, "Potpis ažuriranja nije mogao da se preuzme (veza sa GitHub-om). Ništa nije instalirano — pokušajte ponovo kasnije."));
        if (sig.Status != SignatureFetchStatus.Ok)
            return Fail(new(UpdateStatus.Rejected, "Ažuriranje je odbijeno: paket nema ispravan potpis. Ništa nije instalirano.", VerifyCode.NoSignature));

        // 2) preuzimanje (delta ako je moguće)
        var dl = await TryDownload(c, forceFull: false, progress, ct);
        if (dl != null) return Fail(dl);
        var v = Verify(c, sig.Document);
        _log.Write("verify", $"attempt=1 mode={(c.HasDeltas ? "delta-or-full" : "full")} {v.ForLog()}");
        bool fallback = false;

        // 3) delta/sastavljeni paket nije prošao → jednom pun paket, pa ponovna provera (bez ikakvog zaobilaženja)
        if (!v.Ok && v.IsPackageProblem)
        {
            _client.DeletePackage(c);
            _log.Write("fallback-full", $"reason={v.Code}");
            fallback = true;
            dl = await TryDownload(c, forceFull: true, progress, ct);
            if (dl != null) return Fail(dl with { UsedFullFallback = true });
            v = Verify(c, sig.Document);
            _log.Write("verify", $"attempt=2 mode=full {v.ForLog()}");
        }
        if (!v.Ok)
        {
            _client.DeletePackage(c);
            return Fail(new(UpdateStatus.Rejected, "Ažuriranje je odbijeno: " + v.Message + " Ništa nije instalirano.", v.Code, fallback));
        }

        // 4) sačuvaj stanje aplikacije (da rezervna kopija sadrži poslednje izmene)
        try { saveState(); }
        catch (Exception ex)
        {
            _log.Write("save-failed", ex.GetType().Name);
            onSaveRollback?.Invoke();
            return Fail(new(UpdateStatus.SaveFailed, "Podaci nisu mogli da se sačuvaju pre ažuriranja. Ništa nije instalirano.", null, fallback));
        }

        // 5) rezervna kopija + provera; bez ispravne kopije nema instalacije
        BackupResult b;
        try { b = await _backup.CreateAndVerifyAsync(from, c.Version, ct); }
        catch (Exception ex) { b = new(false, ex.GetType().Name, null); }
        _log.Write("backup", $"ok={b.Ok} folder={b.FolderName ?? "-"} error={b.Error ?? "-"}");
        if (!b.Ok)
        {
            onSaveRollback?.Invoke();
            return Fail(new(UpdateStatus.BackupFailed, "Rezervna kopija podataka nije uspešno napravljena ili proverena (" + b.Error + "). Ažuriranje je prekinuto, ništa nije instalirano.", null, fallback));
        }

        // 6) instalacija — ako uspe, proces se gasi i nova verzija se pokreće
        _log.Write("apply", $"to={c.Version} fallback={fallback}");
        try
        {
            _client.ApplyAndRestart(c);
            return new(UpdateStatus.Applied, "Instalacija je pokrenuta.", VerifyCode.Ok, fallback);
        }
        catch (Exception ex)
        {
            _log.Write("apply-failed", ex.GetType().Name);
            onSaveRollback?.Invoke();
            return Fail(new(UpdateStatus.ApplyFailed, "Instalacija nije pokrenuta. Trenutna verzija nastavlja da radi; rezervna kopija je sačuvana.", null, fallback));
        }
    }

    private VerificationResult Verify(UpdateCandidate c, SignatureDocument? doc) =>
        UpdateSignature.VerifyPackageDetailed(_client.GetPackagePath(c), c.PackageId, c.Version, c.Sha256, doc, _publicKey);

    private async Task<UpdateOutcome?> TryDownload(UpdateCandidate c, bool forceFull, Action<int> progress, CancellationToken ct)
    {
        try
        {
            await _client.DownloadAsync(c, forceFull, progress, ct);
            _log.Write("download", $"ok full={forceFull}");
            return null;
        }
        catch (Exception ex) when (IsNetwork(ex))
        {
            _log.Write("download-failed", $"network {ex.GetType().Name} full={forceFull}");
            _client.DeletePackage(c);
            return new(UpdateStatus.NetworkError, "Preuzimanje nije uspelo (veza sa GitHub-om). Ništa nije instalirano — trenutna verzija nastavlja da radi.");
        }
        catch (Exception ex)
        {
            _log.Write("download-failed", $"{ex.GetType().Name} full={forceFull}");
            _client.DeletePackage(c);
            return new(UpdateStatus.Error, "Preuzimanje nije uspelo. Ništa nije instalirano — trenutna verzija nastavlja da radi.");
        }
    }

    public static bool IsNetwork(Exception ex) => ex switch
    {
        HttpRequestException => true,
        TaskCanceledException => true,
        OperationCanceledException => true,
        IOException io when io.InnerException is System.Net.Sockets.SocketException => true,
        WebException => true,
        AggregateException ag => ag.InnerExceptions.Any(IsNetwork),
        _ => ex.InnerException != null && IsNetwork(ex.InnerException),
    };

    private UpdateOutcome Fail(UpdateOutcome o)
    {
        _log.Write("update-end", $"status={o.Status} code={(o.VerifyCode?.ToString() ?? "-")} fallback={o.UsedFullFallback}");
        return o;
    }
}

/// <summary>Kada prikazati obaveštenje o novoj verziji.</summary>
public static class UpdateNotificationPolicy
{
    /// <summary>
    /// Automatska (tiha) provera ne prikazuje obaveštenje za preskočenu verziju niti dvaput u istoj sesiji.
    /// Ručna provera uvek prikazuje dostupnu verziju (i preskočenu).
    /// </summary>
    public static bool ShouldNotify(bool silent, string? available, string? skipped, bool alreadyNotified)
    {
        if (string.IsNullOrEmpty(available)) return false;
        if (!silent) return true;
        if (alreadyNotified) return false;
        return !string.Equals(available, skipped, StringComparison.Ordinal);
    }
}

/// <summary>Preuzima fajl potpisa sa GitHub Releases. Razlikuje „nema potpisa“ od „nema veze“.</summary>
public sealed class HttpSignatureFetcher : ISignatureFetcher
{
    private readonly HttpClient _http;
    private readonly string _repoUrl;
    public HttpSignatureFetcher(HttpClient http, string repoUrl) { _http = http; _repoUrl = repoUrl.TrimEnd('/'); }

    public async Task<SignatureFetchResult> FetchAsync(string packageId, string version, CancellationToken ct)
    {
        var url = $"{_repoUrl}/releases/download/v{version}/{UpdateSignature.SignatureAssetName(packageId, version)}";
        try
        {
            using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            var code = (int)resp.StatusCode;
            if (resp.StatusCode == HttpStatusCode.NotFound) return new(SignatureFetchStatus.NotFound, null, code);
            if (code >= 500 || resp.StatusCode == HttpStatusCode.TooManyRequests || resp.StatusCode == HttpStatusCode.RequestTimeout)
                return new(SignatureFetchStatus.NetworkError, null, code);
            if (!resp.IsSuccessStatusCode) return new(SignatureFetchStatus.Invalid, null, code);
            const int max = 64 * 1024;
            if (resp.Content.Headers.ContentLength is > max) return new(SignatureFetchStatus.Invalid, null, code);
            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            var buf = new byte[max + 1];
            int total = 0, n;
            while (total < buf.Length && (n = await stream.ReadAsync(buf.AsMemory(total), ct)) > 0) total += n;
            if (total > max) return new(SignatureFetchStatus.Invalid, null, code);
            var text = System.Text.Encoding.UTF8.GetString(buf, 0, total);
            var doc = UpdateSignature.ParseDocument(text);
            return doc == null ? new(SignatureFetchStatus.Invalid, null, code) : new(SignatureFetchStatus.Ok, doc, code);
        }
        catch (Exception ex) when (UpdateCoordinator.IsNetwork(ex))
        {
            return new(SignatureFetchStatus.NetworkError, null, null);
        }
    }
}

/// <summary>Dnevnik u fajlu (logs\update.log), najviše ~512 KB; bez putanja i sadržaja unosa.</summary>
public sealed class FileUpdateLog : IUpdateLog
{
    private readonly string _path;
    private readonly object _gate = new();
    public FileUpdateLog(string path) { _path = path; }

    public void Write(string evt, string details)
    {
        try
        {
            lock (_gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                var fi = new FileInfo(_path);
                if (fi.Exists && fi.Length > 512 * 1024)
                {
                    var old = _path + ".1";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(_path, old);
                }
                File.AppendAllText(_path, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} [{evt}] {Sanitize(details)}{Environment.NewLine}");
            }
        }
        catch { /* dnevnik nikada ne sme da obori ažuriranje */ }
    }

    /// <summary>Uklanja eventualne putanje (sa korisničkim imenom) i prelome redova.</summary>
    public static string Sanitize(string s)
    {
        s = s.Replace('\r', ' ').Replace('\n', ' ');
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(profile)) s = s.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        return s.Length > 600 ? s[..600] : s;
    }
}

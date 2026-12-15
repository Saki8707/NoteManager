using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace NoteManager.Core.Updates;

/// <summary>Velopack implementacija <see cref="IUpdateClient"/> (javni GitHub Releases, bez tokena).</summary>
public sealed class VelopackUpdateClient : IUpdateClient
{
    private readonly UpdateManager _mgr;
    private readonly IVelopackLocator? _locator;
    private readonly string _fallbackVersion;

    public VelopackUpdateClient(string repoUrl, string fallbackVersion, IVelopackLocator? locator = null, IFileDownloader? downloader = null)
    {
        _locator = locator;
        _fallbackVersion = fallbackVersion;
        _mgr = new UpdateManager(new GithubSource(repoUrl, null, false, downloader), new UpdateOptions { AllowVersionDowngrade = false }, locator);
    }

    public bool IsInstalled
    {
        get { try { return _mgr.IsInstalled; } catch { return false; } }
    }

    public string CurrentVersion
    {
        get { try { if (_mgr.CurrentVersion is { } v) return v.ToString(); } catch { } return _fallbackVersion; }
    }

    private string PackagesDir => (_locator ?? VelopackLocator.Current).PackagesDir
                                  ?? throw new InvalidOperationException("Folder za pakete nije poznat.");

    public async Task<UpdateCandidate?> CheckAsync(CancellationToken ct)
    {
        var info = await _mgr.CheckForUpdatesAsync();
        if (info == null) return null;
        var a = info.TargetFullRelease;
        return new UpdateCandidate(a.PackageId, a.Version.ToString(), a.FileName, a.SHA256, a.NotesMarkdown, info.DeltasToTarget.Length > 0)
        { Native = info };
    }

    public async Task DownloadAsync(UpdateCandidate c, bool forceFull, Action<int> progress, CancellationToken ct)
    {
        var info = (UpdateInfo)c.Native!;
        if (forceFull) info = new UpdateInfo(info.TargetFullRelease, info.IsDowngrade, null, Array.Empty<VelopackAsset>());
        await _mgr.DownloadUpdatesAsync(info, progress, ct);
    }

    public string GetPackagePath(UpdateCandidate c) => Path.Combine(PackagesDir, c.FileName);

    public void DeletePackage(UpdateCandidate c)
    {
        foreach (var p in new[] { GetPackagePath(c), GetPackagePath(c) + ".partial" })
            try { if (File.Exists(p)) File.Delete(p); } catch { }
    }

    public void ApplyAndRestart(UpdateCandidate c) => _mgr.ApplyUpdatesAndRestart(((UpdateInfo)c.Native!).TargetFullRelease);
}

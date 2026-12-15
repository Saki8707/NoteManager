using System.Net;
using System.Net.Http;
using NoteManager.Core.Updates;

namespace NoteManager.Tests;

/// <summary>Tok instalacije ažuriranja — sa lažnim klijentom, potpisom, kopijom i dnevnikom (bez mreže).</summary>
public class UpdateCoordinatorTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly string _priv;
    private readonly string _pub;
    private static readonly byte[] Good = Enumerable.Range(0, 4096).Select(i => (byte)(i % 251)).ToArray();
    private static readonly byte[] Bad = Enumerable.Range(0, 4096).Select(i => (byte)(i % 13)).ToArray();

    public UpdateCoordinatorTests() { (_priv, _pub) = UpdateSignature.GenerateKeyPair(); }
    public void Dispose() => _dir.Dispose();

    private string Sha(byte[] b) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(b));

    private SignatureDocument SigFor(byte[] content) => new()
    {
        PackageId = "NoteManagerApp", Version = "1.1.2", Sha256 = Sha(content),
        Signature = UpdateSignature.Sign(UpdateSignature.Payload("NoteManagerApp", "1.1.2", Sha(content)), _priv),
    };

    private sealed class FakeClient : IUpdateClient
    {
        public string Dir = "";
        public Queue<Func<bool, byte[]?>> Downloads = new(); // param: forceFull; null = network failure
        public List<bool> DownloadCalls = new();
        public int Deletes;
        public bool Applied;
        public bool ApplyThrows;
        public bool IsInstalled => true;
        public string CurrentVersion => "1.1.1";
        public Task<UpdateCandidate?> CheckAsync(CancellationToken ct) => Task.FromResult<UpdateCandidate?>(null);
        public Task DownloadAsync(UpdateCandidate c, bool forceFull, Action<int> progress, CancellationToken ct)
        {
            DownloadCalls.Add(forceFull);
            var bytes = Downloads.Dequeue()(forceFull);
            if (bytes == null) { File.WriteAllBytes(GetPackagePath(c) + ".partial", new byte[10]); throw new HttpRequestException("veza prekinuta"); }
            File.WriteAllBytes(GetPackagePath(c), bytes);
            progress(100);
            return Task.CompletedTask;
        }
        public string GetPackagePath(UpdateCandidate c) => Path.Combine(Dir, c.FileName);
        public void DeletePackage(UpdateCandidate c)
        {
            Deletes++;
            foreach (var p in new[] { GetPackagePath(c), GetPackagePath(c) + ".partial" }) if (File.Exists(p)) File.Delete(p);
        }
        public void ApplyAndRestart(UpdateCandidate c) { if (ApplyThrows) throw new IOException("apply"); Applied = true; }
    }

    private sealed class FakeSig : ISignatureFetcher
    {
        public SignatureFetchResult Result = new(SignatureFetchStatus.NotFound, null, 404);
        public Task<SignatureFetchResult> FetchAsync(string p, string v, CancellationToken ct) => Task.FromResult(Result);
    }

    private sealed class FakeBackup : IUpdateBackup
    {
        public BackupResult Result = new(true, null, "pre-update-test");
        public int Calls;
        public Task<BackupResult> CreateAndVerifyAsync(string f, string t, CancellationToken ct) { Calls++; return Task.FromResult(Result); }
    }

    private sealed class MemLog : IUpdateLog
    {
        public List<string> Lines = new();
        public void Write(string evt, string details) => Lines.Add($"[{evt}] {details}");
        public string All => string.Join("\n", Lines);
    }

    private (UpdateCoordinator C, FakeClient Cl, FakeSig S, FakeBackup B, MemLog L) Make(byte[]? manifestFor = null)
    {
        var cl = new FakeClient { Dir = _dir.Path };
        var s = new FakeSig { Result = new(SignatureFetchStatus.Ok, SigFor(Good), 200) };
        var b = new FakeBackup();
        var l = new MemLog();
        return (new UpdateCoordinator(cl, s, b, l, _pub), cl, s, b, l);
    }

    private UpdateCandidate Cand(bool deltas, string? manifestSha = null) =>
        new("NoteManagerApp", "1.1.2", "NoteManagerApp-1.1.2-full.nupkg", manifestSha ?? Sha(Good), "novosti", deltas);

    [Fact]
    public async Task Happy_path_full_package_is_verified_saved_backed_up_then_applied()
    {
        var (c, cl, _, b, l) = Make();
        cl.Downloads.Enqueue(_ => Good);
        var order = new List<string>();
        var o = await c.InstallAsync(Cand(false), _ => { }, () => order.Add("save"), () => order.Add("rollback"), default);
        Assert.Equal(UpdateStatus.Applied, o.Status);
        Assert.True(cl.Applied);
        Assert.Equal(1, b.Calls);
        Assert.Equal(new[] { "save" }, order);
        Assert.Contains("code=Ok", l.All);
    }

    [Fact]
    public async Task Delta_that_fails_verification_falls_back_to_full_and_is_verified_again()
    {
        var (c, cl, _, _, l) = Make();
        cl.Downloads.Enqueue(_ => Bad);   // sastavljeni paket iz delte — pogrešan sadržaj
        cl.Downloads.Enqueue(_ => Good);  // pun paket
        var o = await c.InstallAsync(Cand(true), _ => { }, () => { }, () => { }, default);
        Assert.Equal(UpdateStatus.Applied, o.Status);
        Assert.True(o.UsedFullFallback);
        Assert.Equal(new[] { false, true }, cl.DownloadCalls);
        Assert.Contains("attempt=1", l.All);
        Assert.Contains("code=HashMismatchSignature", l.All);
        Assert.Contains("[fallback-full]", l.All);
        Assert.Contains("attempt=2 mode=full code=Ok", l.All);
    }

    [Fact]
    public async Task Full_fallback_that_also_fails_is_rejected_and_nothing_installed()
    {
        var (c, cl, _, b, _) = Make();
        cl.Downloads.Enqueue(_ => Bad);
        cl.Downloads.Enqueue(_ => Bad);
        bool saved = false;
        var o = await c.InstallAsync(Cand(true), _ => { }, () => saved = true, () => { }, default);
        Assert.Equal(UpdateStatus.Rejected, o.Status);
        Assert.Equal(VerifyCode.HashMismatchSignature, o.VerifyCode);
        Assert.False(cl.Applied);
        Assert.False(saved);
        Assert.Equal(0, b.Calls);
        Assert.False(File.Exists(Path.Combine(_dir.Path, "NoteManagerApp-1.1.2-full.nupkg")));
    }

    [Fact]
    public async Task Package_problem_retries_full_once_but_signature_problem_does_not()
    {
        var (c, cl, s, _, _) = Make();
        cl.Downloads.Enqueue(_ => Bad);
        cl.Downloads.Enqueue(_ => Bad);
        var o = await c.InstallAsync(Cand(false), _ => { }, () => { }, () => { }, default);
        // i bez delte se pun paket preuzima još samo jednom (problem je u paketu), pa se odbija
        Assert.Equal(UpdateStatus.Rejected, o.Status);
        Assert.Equal(new[] { false, true }, cl.DownloadCalls);

        var (c2, cl2, s2, _, _) = Make();
        var forged = SigFor(Good); forged.Signature = SigFor(Bad).Signature; // pogrešan potpis
        s2.Result = new(SignatureFetchStatus.Ok, forged, 200);
        cl2.Downloads.Enqueue(_ => Good);
        var o2 = await c2.InstallAsync(Cand(true), _ => { }, () => { }, () => { }, default);
        Assert.Equal(UpdateStatus.Rejected, o2.Status);
        Assert.Equal(VerifyCode.BadSignature, o2.VerifyCode);
        Assert.Single(cl2.DownloadCalls); // loš potpis nije problem paketa → bez ponovnog preuzimanja
        Assert.False(cl2.Applied);
    }

    [Fact]
    public async Task Missing_signature_rejects_before_download_network_error_is_not_rejection()
    {
        var (c, cl, s, _, _) = Make();
        s.Result = new(SignatureFetchStatus.NotFound, null, 404);
        var o = await c.InstallAsync(Cand(true), _ => { }, () => { }, () => { }, default);
        Assert.Equal(UpdateStatus.Rejected, o.Status);
        Assert.Empty(cl.DownloadCalls);

        var (c2, cl2, s2, _, _) = Make();
        s2.Result = new(SignatureFetchStatus.NetworkError, null, null);
        var o2 = await c2.InstallAsync(Cand(true), _ => { }, () => { }, () => { }, default);
        Assert.Equal(UpdateStatus.NetworkError, o2.Status);
        Assert.Empty(cl2.DownloadCalls);
    }

    [Fact]
    public async Task Internet_interruption_during_download_installs_nothing_and_cleans_partial()
    {
        var (c, cl, _, b, l) = Make();
        cl.Downloads.Enqueue(_ => null); // prekid veze
        bool saved = false;
        var o = await c.InstallAsync(Cand(true), _ => { }, () => saved = true, () => { }, default);
        Assert.Equal(UpdateStatus.NetworkError, o.Status);
        Assert.False(saved);
        Assert.Equal(0, b.Calls);
        Assert.False(cl.Applied);
        Assert.Empty(Directory.GetFiles(_dir.Path, "*.partial"));
        Assert.Contains("[download-failed] network", l.All);
    }

    [Fact]
    public async Task Interruption_during_full_fallback_installs_nothing()
    {
        var (c, cl, _, b, _) = Make();
        cl.Downloads.Enqueue(_ => Bad);
        cl.Downloads.Enqueue(_ => null);
        var o = await c.InstallAsync(Cand(true), _ => { }, () => { }, () => { }, default);
        Assert.Equal(UpdateStatus.NetworkError, o.Status);
        Assert.True(o.UsedFullFallback);
        Assert.False(cl.Applied);
        Assert.Equal(0, b.Calls);
    }

    [Fact]
    public async Task Failed_backup_aborts_update_and_restores_app()
    {
        var (c, cl, _, b, l) = Make();
        cl.Downloads.Enqueue(_ => Good);
        b.Result = new(false, "kopija nije potpuna", "pre-update-x");
        bool restored = false;
        var o = await c.InstallAsync(Cand(false), _ => { }, () => { }, () => restored = true, default);
        Assert.Equal(UpdateStatus.BackupFailed, o.Status);
        Assert.True(restored);
        Assert.False(cl.Applied);
        Assert.Contains("ok=False", l.All);
    }

    [Fact]
    public async Task Backup_exception_and_save_failure_abort_update()
    {
        var (c, cl, _, b, _) = Make();
        cl.Downloads.Enqueue(_ => Good);
        var o = await c.InstallAsync(Cand(false), _ => { }, () => throw new IOException("disk"), () => { }, default);
        Assert.Equal(UpdateStatus.SaveFailed, o.Status);
        Assert.Equal(0, b.Calls);
        Assert.False(cl.Applied);
    }

    [Fact]
    public async Task Failed_install_keeps_current_version_running()
    {
        var (c, cl, _, b, _) = Make();
        cl.Downloads.Enqueue(_ => Good);
        cl.ApplyThrows = true;
        bool restored = false;
        var o = await c.InstallAsync(Cand(false), _ => { }, () => { }, () => restored = true, default);
        Assert.Equal(UpdateStatus.ApplyFailed, o.Status);
        Assert.True(restored);
        Assert.Equal(1, b.Calls); // kopija je napravljena i ostaje
    }

    [Fact]
    public async Task Manifest_mismatch_is_rejected_even_with_valid_signature()
    {
        var (c, cl, _, _, _) = Make();
        cl.Downloads.Enqueue(_ => Good);
        cl.Downloads.Enqueue(_ => Good);
        var o = await c.InstallAsync(Cand(false, manifestSha: new string('0', 64)), _ => { }, () => { }, () => { }, default);
        Assert.Equal(UpdateStatus.Rejected, o.Status);
        Assert.Equal(VerifyCode.HashMismatchManifest, o.VerifyCode);
    }

    [Fact]
    public async Task Missing_public_key_never_installs()
    {
        var cl = new FakeClient { Dir = _dir.Path };
        var c = new UpdateCoordinator(cl, new FakeSig { Result = new(SignatureFetchStatus.Ok, SigFor(Good), 200) }, new FakeBackup(), new MemLog(), "");
        var o = await c.InstallAsync(Cand(false), _ => { }, () => { }, () => { }, default);
        Assert.Equal(UpdateStatus.Rejected, o.Status);
        Assert.Empty(cl.DownloadCalls);
    }

    [Fact]
    public async Task Log_contains_no_paths_or_user_profile()
    {
        var (c, cl, _, _, l) = Make();
        cl.Downloads.Enqueue(_ => Bad);
        cl.Downloads.Enqueue(_ => Good);
        await c.InstallAsync(Cand(true), _ => { }, () => { }, () => { }, default);
        Assert.DoesNotContain(_dir.Path, l.All);
        Assert.DoesNotContain(Environment.UserName, l.All, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(@"%USERPROFILE%\x", FileUpdateLog.Sanitize(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + @"\x"));
    }

    [Theory]
    [InlineData(true, "1.1.2", "1.1.2", false, true)]   // ručna provera prikazuje i preskočenu verziju
    [InlineData(false, "1.1.2", "1.1.2", false, false)] // automatska ne prikazuje preskočenu
    [InlineData(false, "1.1.3", "1.1.2", false, true)]  // novija od preskočene se prikazuje
    [InlineData(false, "1.1.3", null, true, false)]     // jednom po sesiji
    [InlineData(false, null, null, false, false)]
    public void Skip_version_policy(bool manual, string? available, string? skipped, bool already, bool expected) =>
        Assert.Equal(expected, UpdateNotificationPolicy.ShouldNotify(!manual, available, skipped, already));

    private sealed class StubHandler : HttpMessageHandler
    {
        public Func<HttpResponseMessage>? Respond;
        public Exception? Throw;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            if (Throw != null) throw Throw;
            return Task.FromResult(Respond!());
        }
    }

    [Fact]
    public async Task Signature_fetcher_distinguishes_missing_invalid_and_network()
    {
        async Task<SignatureFetchStatus> Run(StubHandler h) =>
            (await new HttpSignatureFetcher(new HttpClient(h), "https://example.invalid/repo").FetchAsync("NoteManagerApp", "1.1.2", default)).Status;

        var ok = System.Text.Json.JsonSerializer.Serialize(SigFor(Good), UpdateSignature.JsonOptions);
        Assert.Equal(SignatureFetchStatus.Ok, await Run(new() { Respond = () => new(HttpStatusCode.OK) { Content = new StringContent(ok) } }));
        Assert.Equal(SignatureFetchStatus.NotFound, await Run(new() { Respond = () => new(HttpStatusCode.NotFound) }));
        Assert.Equal(SignatureFetchStatus.Invalid, await Run(new() { Respond = () => new(HttpStatusCode.OK) { Content = new StringContent("<html>") } }));
        Assert.Equal(SignatureFetchStatus.Invalid, await Run(new() { Respond = () => new(HttpStatusCode.Forbidden) }));
        Assert.Equal(SignatureFetchStatus.NetworkError, await Run(new() { Respond = () => new(HttpStatusCode.ServiceUnavailable) }));
        Assert.Equal(SignatureFetchStatus.NetworkError, await Run(new() { Respond = () => new((HttpStatusCode)429) }));
        Assert.Equal(SignatureFetchStatus.NetworkError, await Run(new() { Throw = new HttpRequestException("offline") }));
        Assert.Equal(SignatureFetchStatus.NetworkError, await Run(new() { Throw = new TaskCanceledException("timeout") }));
    }

    [Fact]
    public void Verification_result_codes()
    {
        var p = Path.Combine(_dir.Path, "pkg.nupkg");
        File.WriteAllBytes(p, Good);
        Assert.Equal(VerifyCode.Ok, UpdateSignature.VerifyPackageDetailed(p, "NoteManagerApp", "1.1.2", Sha(Good), SigFor(Good), _pub).Code);
        Assert.Equal(VerifyCode.NoSignature, UpdateSignature.VerifyPackageDetailed(p, "NoteManagerApp", "1.1.2", null, null, _pub).Code);
        Assert.Equal(VerifyCode.WrongPackageOrVersion, UpdateSignature.VerifyPackageDetailed(p, "NoteManagerApp", "9.9.9", null, SigFor(Good), _pub).Code);
        Assert.Equal(VerifyCode.PackageMissing, UpdateSignature.VerifyPackageDetailed(p + "x", "NoteManagerApp", "1.1.2", null, SigFor(Good), _pub).Code);
        var r = UpdateSignature.VerifyPackageDetailed(p, "NoteManagerApp", "1.1.2", null, SigFor(Bad), _pub);
        Assert.Equal(VerifyCode.HashMismatchSignature, r.Code);
        Assert.True(r.IsPackageProblem);
        Assert.Equal(12, r.FileSha256!.Length);
        Assert.DoesNotContain(_dir.Path, r.ForLog());
    }
}

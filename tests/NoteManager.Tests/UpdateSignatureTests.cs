using NoteManager.Core.Updates;

namespace NoteManager.Tests;

public class UpdateSignatureTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private (string Pkg, SignatureDocument Doc, string Pub) SignedPackage(string content = "paket-sadrzaj")
    {
        var (priv, pub) = UpdateSignature.GenerateKeyPair();
        var pkg = Path.Combine(_dir.Path, "NoteManagerApp-1.2.0-full.nupkg");
        File.WriteAllText(pkg, content);
        var sha = UpdateSignature.FileSha256(pkg);
        var doc = new SignatureDocument
        {
            PackageId = "NoteManagerApp", Version = "1.2.0", Sha256 = sha,
            Signature = UpdateSignature.Sign(UpdateSignature.Payload("NoteManagerApp", "1.2.0", sha), priv),
        };
        return (pkg, doc, pub);
    }

    [Fact]
    public void Valid_signature_is_accepted()
    {
        var (pkg, doc, pub) = SignedPackage();
        Assert.Null(UpdateSignature.VerifyPackage(pkg, "NoteManagerApp", "1.2.0", doc.Sha256, doc, pub));
    }

    [Fact]
    public void Tampered_package_is_rejected()
    {
        var (pkg, doc, pub) = SignedPackage();
        File.AppendAllText(pkg, "x");
        Assert.NotNull(UpdateSignature.VerifyPackage(pkg, "NoteManagerApp", "1.2.0", null, doc, pub));
    }

    [Fact]
    public void Forged_hash_in_signature_file_is_rejected()
    {
        var (pkg, doc, pub) = SignedPackage();
        File.WriteAllText(pkg, "zlonameran paket");
        doc.Sha256 = UpdateSignature.FileSha256(pkg); // napadač promeni hash, ali ne može potpis
        Assert.Equal("Digitalni potpis paketa nije ispravan.", UpdateSignature.VerifyPackage(pkg, "NoteManagerApp", "1.2.0", null, doc, pub));
    }

    [Fact]
    public void Other_key_wrong_version_or_missing_signature_rejected()
    {
        var (pkg, doc, _) = SignedPackage();
        var (_, otherPub) = UpdateSignature.GenerateKeyPair();
        Assert.NotNull(UpdateSignature.VerifyPackage(pkg, "NoteManagerApp", "1.2.0", null, doc, otherPub));
        Assert.NotNull(UpdateSignature.VerifyPackage(pkg, "NoteManagerApp", "1.3.0", null, doc, otherPub));
        Assert.NotNull(UpdateSignature.VerifyPackage(pkg, "NoteManagerApp", "1.2.0", null, null, otherPub));
        Assert.NotNull(UpdateSignature.VerifyPackage(pkg, "NoteManagerApp", "1.2.0", null, doc, ""));
    }

    [Fact]
    public void Manifest_hash_mismatch_rejected()
    {
        var (pkg, doc, pub) = SignedPackage();
        Assert.NotNull(UpdateSignature.VerifyPackage(pkg, "NoteManagerApp", "1.2.0", new string('0', 64), doc, pub));
    }

    [Fact]
    public void Embedded_public_key_is_valid_p256()
    {
        Assert.True(UpdateSignature.IsConfigured);
        using var ec = System.Security.Cryptography.ECDsa.Create();
        ec.ImportSubjectPublicKeyInfo(Convert.FromBase64String(UpdateSigningKey.PublicKey), out _);
        Assert.Equal(256, ec.KeySize);
    }

    [Fact]
    public void Signature_document_roundtrip()
    {
        var (_, doc, _) = SignedPackage();
        var json = System.Text.Json.JsonSerializer.Serialize(doc, UpdateSignature.JsonOptions);
        var back = UpdateSignature.ParseDocument(json)!;
        Assert.Equal(doc.Signature, back.Signature);
        Assert.Null(UpdateSignature.ParseDocument("{ ne valja"));
    }
}

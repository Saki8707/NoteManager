using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NoteManager.Core.Updates;

/// <summary>
/// Potpis paketa za ažuriranje (ECDSA P-256 / SHA-256).
/// GitHub Actions potpisuje SHA256 punog paketa privatnim ključem iz tajne UPDATE_SIGNING_KEY;
/// aplikacija pre instalacije proverava potpis javnim ključem ugrađenim u kod
/// (<see cref="UpdateSigningKey.PublicKey"/>). Bez važećeg potpisa ažuriranje se ne instalira.
/// </summary>
public static class UpdateSignature
{
    public const string Domain = "NoteManager-update-v1";

    public static string SignatureAssetName(string packageId, string version) => $"{packageId}-{version}-signature.json";

    /// <summary>Tačno ono što se potpisuje: paket, verzija i SHA256 punog paketa.</summary>
    public static string Payload(string packageId, string version, string sha256) =>
        $"{Domain}|{packageId}|{version}|{sha256.Trim().ToUpperInvariant()}";

    public static string FileSha256(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs));
    }

    public static string Sign(string payload, string privateKeyPem)
    {
        using var ec = ECDsa.Create();
        ec.ImportFromPem(privateKeyPem);
        if (ec.KeySize != 256) throw new CryptographicException("Očekuje se ECDSA P-256 ključ.");
        return Convert.ToBase64String(ec.SignData(Encoding.UTF8.GetBytes(payload), HashAlgorithmName.SHA256));
    }

    public static bool Verify(string payload, string signatureBase64, string publicKeyBase64)
    {
        try
        {
            using var ec = ECDsa.Create();
            ec.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyBase64), out _);
            return ec.VerifyData(Encoding.UTF8.GetBytes(payload), Convert.FromBase64String(signatureBase64), HashAlgorithmName.SHA256);
        }
        catch (FormatException) { return false; }
        catch (CryptographicException) { return false; }
    }

    public static (string PrivatePem, string PublicBase64) GenerateKeyPair()
    {
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (ec.ExportPkcs8PrivateKeyPem(), Convert.ToBase64String(ec.ExportSubjectPublicKeyInfo()));
    }

    public static string PublicKeyFromPrivate(string privateKeyPem)
    {
        using var ec = ECDsa.Create();
        ec.ImportFromPem(privateKeyPem);
        return Convert.ToBase64String(ec.ExportSubjectPublicKeyInfo());
    }

    public static bool IsConfigured => !string.IsNullOrWhiteSpace(UpdateSigningKey.PublicKey);

    /// <summary>
    /// Proverava preuzeti paket: SHA256 fajla mora odgovarati vrednosti iz potpisa i manifesta,
    /// a potpis mora biti ispravan za ugrađeni javni ključ. Vraća null ako je sve u redu, inače opis greške.
    /// </summary>
    public static string? VerifyPackage(string packagePath, string packageId, string version, string? manifestSha256,
                                        SignatureDocument? doc, string publicKeyBase64)
        => VerifyPackageDetailed(packagePath, packageId, version, manifestSha256, doc, publicKeyBase64).Message;

    /// <summary>
    /// Isto kao <see cref="VerifyPackage"/>, ali vraća i kod razloga i skraćene kontrolne zbirove za dnevnik
    /// (bez putanja i bez ličnih podataka). Nikada ne propušta paket koji nije potpuno proveren.
    /// </summary>
    public static VerificationResult VerifyPackageDetailed(string packagePath, string packageId, string version, string? manifestSha256,
                                                           SignatureDocument? doc, string publicKeyBase64)
    {
        static string P(string? h) => string.IsNullOrEmpty(h) ? "-" : h.Length > 12 ? h[..12].ToUpperInvariant() : h.ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(publicKeyBase64)) return new(VerifyCode.NoPublicKey, "Aplikacija nema javni ključ za proveru potpisa.", null, null, null, null);
        if (doc == null) return new(VerifyCode.NoSignature, "Paket nema potpis.", null, null, P(manifestSha256), null);
        if (!string.Equals(doc.PackageId, packageId, StringComparison.Ordinal) || !string.Equals(doc.Version, version, StringComparison.Ordinal))
            return new(VerifyCode.WrongPackageOrVersion, "Potpis ne odgovara ovoj verziji.", null, P(doc.Sha256), P(manifestSha256), null);
        if (!File.Exists(packagePath)) return new(VerifyCode.PackageMissing, "Preuzeti paket nije pronađen.", null, P(doc.Sha256), P(manifestSha256), null);
        var size = new FileInfo(packagePath).Length;
        var actual = FileSha256(packagePath);
        if (!string.Equals(actual, doc.Sha256, StringComparison.OrdinalIgnoreCase))
            return new(VerifyCode.HashMismatchSignature, "Kontrolni zbir paketa se ne poklapa sa potpisom.", P(actual), P(doc.Sha256), P(manifestSha256), size);
        if (!string.IsNullOrEmpty(manifestSha256) && !string.Equals(actual, manifestSha256, StringComparison.OrdinalIgnoreCase))
            return new(VerifyCode.HashMismatchManifest, "Kontrolni zbir paketa se ne poklapa sa spiskom verzija.", P(actual), P(doc.Sha256), P(manifestSha256), size);
        if (!Verify(Payload(packageId, version, actual), doc.Signature, publicKeyBase64))
            return new(VerifyCode.BadSignature, "Digitalni potpis paketa nije ispravan.", P(actual), P(doc.Sha256), P(manifestSha256), size);
        return new(VerifyCode.Ok, null, P(actual), P(doc.Sha256), P(manifestSha256), size);
    }

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    public static SignatureDocument? ParseDocument(string json)
    {
        try { return JsonSerializer.Deserialize<SignatureDocument>(json, JsonOptions); }
        catch (JsonException) { return null; }
    }
}

public enum VerifyCode
{
    Ok, NoPublicKey, NoSignature, WrongPackageOrVersion, PackageMissing, HashMismatchSignature, HashMismatchManifest, BadSignature,
}

/// <summary>Rezultat provere paketa. Kontrolni zbirovi su skraćeni (12 znakova) — dovoljno za dijagnostiku.</summary>
public sealed record VerificationResult(VerifyCode Code, string? Message, string? FileSha256, string? SignatureSha256, string? ManifestSha256, long? Size)
{
    public bool Ok => Code == VerifyCode.Ok;

    /// <summary>Greška u samom paketu (a ne u fajlu potpisa) — tada ima smisla ponovo preuzeti pun paket.</summary>
    public bool IsPackageProblem => Code is VerifyCode.PackageMissing or VerifyCode.HashMismatchSignature or VerifyCode.HashMismatchManifest;

    public string ForLog() =>
        $"code={Code} size={(Size?.ToString() ?? "-")} file={FileSha256 ?? "-"} sig={SignatureSha256 ?? "-"} manifest={ManifestSha256 ?? "-"}";
}

public sealed class SignatureDocument
{
    public string PackageId { get; set; } = "";
    public string Version { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public string Algorithm { get; set; } = "ECDSA-P256-SHA256";
    public string Signature { get; set; } = "";
}

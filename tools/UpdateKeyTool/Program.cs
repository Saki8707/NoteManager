// Alat za ključ za potpisivanje ažuriranja.
//   generate <izlazni-privatni.pem> <putanja-do-UpdateSigningKey.cs>
//       pravi novi par ključeva; privatni ide u fajl (NIKADA u Git), javni se upisuje u izvorni kod
//   sign <paket.nupkg> <packageId> <version> <izlaz-signature.json>
//       potpisuje paket ključem iz promenljive okruženja UPDATE_SIGNING_KEY (PEM)
//   verify <paket.nupkg> <signature.json>
//       proverava potpis ugrađenim javnim ključem
using System.Text.Json;
using NoteManager.Core.Updates;

if (args.Length == 0) return Usage();
switch (args[0])
{
    case "generate" when args.Length == 3:
    {
        if (File.Exists(args[1])) { Console.Error.WriteLine("Privatni ključ već postoji: " + args[1]); return 2; }
        var (priv, pub) = UpdateSignature.GenerateKeyPair();
        File.WriteAllText(args[1], priv);
        File.WriteAllText(args[2], KeyFile(pub));
        Console.WriteLine("Privatni ključ: " + args[1]);
        Console.WriteLine("Javni ključ upisan u: " + args[2]);
        return 0;
    }
    case "sign" when args.Length == 5:
    {
        var pem = Environment.GetEnvironmentVariable("UPDATE_SIGNING_KEY");
        if (string.IsNullOrWhiteSpace(pem)) { Console.Error.WriteLine("Nedostaje tajna UPDATE_SIGNING_KEY."); return 3; }
        var expected = UpdateSigningKey.PublicKey;
        if (UpdateSignature.PublicKeyFromPrivate(pem) != expected)
        { Console.Error.WriteLine("UPDATE_SIGNING_KEY ne odgovara javnom ključu u aplikaciji (UpdateSigningKey.cs)."); return 4; }
        var sha = UpdateSignature.FileSha256(args[1]);
        var doc = new SignatureDocument
        {
            PackageId = args[2], Version = args[3], Sha256 = sha,
            Signature = UpdateSignature.Sign(UpdateSignature.Payload(args[2], args[3], sha), pem),
        };
        File.WriteAllText(args[4], JsonSerializer.Serialize(doc, UpdateSignature.JsonOptions));
        var err = UpdateSignature.VerifyPackage(args[1], args[2], args[3], sha, doc, expected);
        if (err != null) { Console.Error.WriteLine("Provera potpisa nije uspela: " + err); return 5; }
        Console.WriteLine($"Potpisano: {Path.GetFileName(args[1])} (SHA256 {sha})");
        return 0;
    }
    case "verify" when args.Length == 3:
    {
        var doc = UpdateSignature.ParseDocument(File.ReadAllText(args[2]));
        if (doc == null) { Console.Error.WriteLine("Neispravan fajl potpisa."); return 6; }
        var err = UpdateSignature.VerifyPackage(args[1], doc.PackageId, doc.Version, null, doc, UpdateSigningKey.PublicKey);
        Console.WriteLine(err ?? "Potpis je ispravan.");
        return err == null ? 0 : 7;
    }
    default: return Usage();
}

static int Usage()
{
    Console.Error.WriteLine("Upotreba: generate <privatni.pem> <UpdateSigningKey.cs> | sign <paket> <packageId> <verzija> <izlaz.json> | verify <paket> <potpis.json>");
    return 1;
}

static string KeyFile(string pub) => $$"""
namespace NoteManager.Core.Updates;

/// <summary>
/// Javni ključ za proveru potpisa ažuriranja (ECDSA P-256, SubjectPublicKeyInfo, Base64).
/// Generisan alatom tools/UpdateKeyTool. Privatni par se čuva SAMO kao GitHub tajna UPDATE_SIGNING_KEY
/// i u rezervnoj kopiji vlasnika — nikada u repozitorijumu.
/// </summary>
public static class UpdateSigningKey
{
    public const string PublicKey = "{{pub}}";
}

""";

namespace NoteManager.Core.Updates;

/// <summary>
/// Javni ključ za proveru potpisa ažuriranja (ECDSA P-256, SubjectPublicKeyInfo, Base64).
/// Generisan alatom tools/UpdateKeyTool. Privatni par se čuva SAMO kao GitHub tajna UPDATE_SIGNING_KEY
/// i u rezervnoj kopiji vlasnika — nikada u repozitorijumu.
/// </summary>
public static class UpdateSigningKey
{
    public const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAESkoMWZX49bspg0fDkzdVeMNP6zG/LeD7srO+4jcpbDv6yH7VRIzZzEB6tRlVdUFAivJxtw7P+tyBQ/oaNVLElw==";
}

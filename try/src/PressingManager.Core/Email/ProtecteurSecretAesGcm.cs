using System.Security.Cryptography;
using System.Text;

namespace PressingManager.Core.Email;

/// <summary>
/// Chiffre le mot de passe SMTP stocké en base (CDC §4.14.2) avec AES-256-GCM.
/// Format : « v1: » + base64(nonce 12 octets | étiquette 16 octets | texte chiffré).
/// La clé (32 octets) n'est jamais en base : variable d'environnement PRESSING_CLE_SECRETS, en base64.
/// </summary>
public sealed class ProtecteurSecretAesGcm : ISecretProtector
{
    private const string Prefixe = "v1:";
    private readonly byte[] _cle;

    public ProtecteurSecretAesGcm(byte[] cle)
    {
        if (cle is null || cle.Length != 32)
            throw new ArgumentException("La clé de chiffrement doit faire exactement 32 octets.", nameof(cle));
        _cle = (byte[])cle.Clone();
    }

    public static ProtecteurSecretAesGcm DepuisBase64(string cleBase64)
    {
        try { return new ProtecteurSecretAesGcm(Convert.FromBase64String(cleBase64.Trim())); }
        catch (FormatException) { throw new ArgumentException("La clé n’est pas du base64 valide."); }
    }

    public static string GenererCleBase64() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    public string Proteger(string clair)
    {
        var donnees = Encoding.UTF8.GetBytes(clair);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var etiquette = new byte[16];
        var chiffre = new byte[donnees.Length];
        using var aes = new AesGcm(_cle, 16);
        aes.Encrypt(nonce, donnees, chiffre, etiquette);
        return Prefixe + Convert.ToBase64String(nonce.Concat(etiquette).Concat(chiffre).ToArray());
    }

    public string Reveler(string protege)
    {
        if (protege is null || !protege.StartsWith(Prefixe, StringComparison.Ordinal))
            throw new InvalidOperationException("Format de secret chiffré non reconnu.");
        byte[] brut;
        try { brut = Convert.FromBase64String(protege[Prefixe.Length..]); }
        catch (FormatException) { throw new InvalidOperationException("Secret chiffré corrompu."); }
        if (brut.Length < 28) throw new InvalidOperationException("Secret chiffré corrompu.");

        var nonce = brut[..12];
        var etiquette = brut[12..28];
        var chiffre = brut[28..];
        var clair = new byte[chiffre.Length];
        try
        {
            using var aes = new AesGcm(_cle, 16);
            aes.Decrypt(nonce, chiffre, etiquette, clair);
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException("Impossible de déchiffrer le secret : clé incorrecte ou données modifiées.");
        }
        return Encoding.UTF8.GetString(clair);
    }
}

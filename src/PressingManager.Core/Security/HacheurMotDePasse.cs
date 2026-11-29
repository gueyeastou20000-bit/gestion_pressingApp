using System.Buffers.Binary;
using System.Security.Cryptography;

namespace PressingManager.Core.Security;

/// <summary>
/// Hachage des mots de passe : PBKDF2-HMAC-SHA512, 100 000 itérations, sel de 16 octets (CDC §4.1, EF-21).
/// Le format est celui du PasswordHasher d'ASP.NET Core Identity (version 3) : l'API prévue au CDC pourra donc
/// relire ces hashs sans migration. Le mot de passe n'est jamais stocké ni journalisé en clair.
/// </summary>
public static class HacheurMotDePasse
{
    private const byte Marqueur = 0x01;
    private const int EnteteOctets = 13;          // marqueur + prf + itérations + taille du sel
    private const int Iterations = 100_000;
    private const int TailleSel = 16;
    private const int TailleCle = 32;
    private const uint PrfSha1 = 0, PrfSha256 = 1, PrfSha512 = 2;
    private const int IterationsMax = 10_000_000; // garde-fou contre un hash falsifié très coûteux à vérifier

    public static string Hacher(string motDePasse)
    {
        ArgumentNullException.ThrowIfNull(motDePasse);

        var sel = RandomNumberGenerator.GetBytes(TailleSel);
        var cle = Rfc2898DeriveBytes.Pbkdf2(motDePasse, sel, Iterations, HashAlgorithmName.SHA512, TailleCle);

        var sortie = new byte[EnteteOctets + sel.Length + cle.Length];
        sortie[0] = Marqueur;
        BinaryPrimitives.WriteUInt32BigEndian(sortie.AsSpan(1), PrfSha512);
        BinaryPrimitives.WriteUInt32BigEndian(sortie.AsSpan(5), Iterations);
        BinaryPrimitives.WriteUInt32BigEndian(sortie.AsSpan(9), TailleSel);
        sel.CopyTo(sortie, EnteteOctets);
        cle.CopyTo(sortie, EnteteOctets + sel.Length);
        return Convert.ToBase64String(sortie);
    }

    /// <summary>Renvoie false pour un mauvais mot de passe ET pour un hash absent ou illisible (jamais d'exception).</summary>
    public static bool Verifier(string? motDePasse, string? hashStocke)
    {
        if (motDePasse is null || string.IsNullOrEmpty(hashStocke)) return false;

        byte[] donnees;
        try { donnees = Convert.FromBase64String(hashStocke); }
        catch (FormatException) { return false; }

        if (donnees.Length < EnteteOctets || donnees[0] != Marqueur) return false;

        var prf = BinaryPrimitives.ReadUInt32BigEndian(donnees.AsSpan(1));
        var iterations = BinaryPrimitives.ReadUInt32BigEndian(donnees.AsSpan(5));
        var tailleSel = BinaryPrimitives.ReadUInt32BigEndian(donnees.AsSpan(9));

        HashAlgorithmName algorithme;
        switch (prf)
        {
            case PrfSha1: algorithme = HashAlgorithmName.SHA1; break;
            case PrfSha256: algorithme = HashAlgorithmName.SHA256; break;
            case PrfSha512: algorithme = HashAlgorithmName.SHA512; break;
            default: return false;
        }

        if (iterations == 0 || iterations > IterationsMax || tailleSel < 8) return false;
        var tailleCle = donnees.Length - EnteteOctets - (long)tailleSel;
        if (tailleCle < 16) return false;

        var sel = donnees.AsSpan(EnteteOctets, (int)tailleSel);
        var attendue = donnees.AsSpan(EnteteOctets + (int)tailleSel);
        var calculee = Rfc2898DeriveBytes.Pbkdf2(motDePasse, sel, (int)iterations, algorithme, (int)tailleCle);
        return CryptographicOperations.FixedTimeEquals(calculee, attendue);
    }
}

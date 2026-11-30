using System.Security.Cryptography;

namespace PressingManager.Core.Securite;

/// <summary>
/// Hachage des mots de passe : PBKDF2-HMAC-SHA256, sel aléatoire de 16 octets, 210 000 itérations
/// (CDC EF-21 : « hachage salé et lent, PBKDF2 ou Argon2id »). Aucun paquet supplémentaire.
/// Format stocké dans utilisateur.mot_de_passe_hash : PBKDF2-SHA256$210000$sel(Base64)$empreinte(Base64)
/// Le module de connexion DOIT utiliser cette même classe pour vérifier les mots de passe.
/// </summary>
public static class HacheurMotDePasse
{
    public const int LongueurMinimale = 8;
    private const string Prefixe = "PBKDF2-SHA256";
    private const int Iterations = 210_000;
    private const int TailleSel = 16;
    private const int TailleEmpreinte = 32;

    /// <summary>Calcule l'empreinte à enregistrer en base.</summary>
    public static string Hacher(string motDePasse)
    {
        VerifierRegles(motDePasse);
        var sel = RandomNumberGenerator.GetBytes(TailleSel);
        var empreinte = Rfc2898DeriveBytes.Pbkdf2(motDePasse, sel, Iterations, HashAlgorithmName.SHA256, TailleEmpreinte);
        return $"{Prefixe}${Iterations}${Convert.ToBase64String(sel)}${Convert.ToBase64String(empreinte)}";
    }

    /// <summary>Vérifie un mot de passe saisi contre l'empreinte enregistrée (comparaison à temps constant).</summary>
    public static bool Verifier(string motDePasse, string? empreinteEnregistree)
    {
        if (string.IsNullOrEmpty(motDePasse) || string.IsNullOrEmpty(empreinteEnregistree)) return false;
        var parties = empreinteEnregistree.Split('$');
        if (parties.Length != 4 || parties[0] != Prefixe || !int.TryParse(parties[1], out var iterations) || iterations < 10_000)
            return false;
        byte[] sel, attendue;
        try
        {
            sel = Convert.FromBase64String(parties[2]);
            attendue = Convert.FromBase64String(parties[3]);
        }
        catch (FormatException)
        {
            return false;
        }
        var calculee = Rfc2898DeriveBytes.Pbkdf2(motDePasse, sel, iterations, HashAlgorithmName.SHA256, attendue.Length);
        return CryptographicOperations.FixedTimeEquals(calculee, attendue);
    }

    /// <summary>Vrai si l'empreinte a été calculée avec moins d'itérations qu'aujourd'hui (à recalculer à la connexion).</summary>
    public static bool DoitEtreRecalcule(string empreinteEnregistree)
    {
        var parties = empreinteEnregistree.Split('$');
        return parties.Length != 4 || !int.TryParse(parties[1], out var it) || it < Iterations;
    }

    /// <summary>Génère un mot de passe provisoire lisible (sans 0/O ni 1/l), à communiquer à l'employé.</summary>
    public static string GenererProvisoire(int longueur = 10)
    {
        const string alphabet = "ABCDEFGHJKMNPQRSTUVWXYZabcdefghjkmnpqrstuvwxyz23456789";
        return RandomNumberGenerator.GetString(alphabet, Math.Max(longueur, LongueurMinimale));
    }

    /// <summary>Règles minimales du CDC (EF-21).</summary>
    public static void VerifierRegles(string motDePasse)
    {
        if (string.IsNullOrEmpty(motDePasse) || motDePasse.Length < LongueurMinimale)
            throw new ArgumentException($"Le mot de passe doit contenir au moins {LongueurMinimale} caractères.");
    }
}

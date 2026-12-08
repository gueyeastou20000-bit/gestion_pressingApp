namespace PressingManager.Core.Email;

/// <summary>
/// Contenu du QR code de livraison : « PMLIV|numéro de livraison|code à 6 chiffres ».
/// Le même format sert à l'e-mail du client (génération) et à la fenêtre de confirmation du livreur (lecture du scan).
/// </summary>
public static class LivraisonQr
{
    public const string Prefixe = "PMLIV";

    public static string Construire(long livraisonId, string code)
    {
        if (livraisonId <= 0) throw new ArgumentOutOfRangeException(nameof(livraisonId));
        if (!CodeValide(code)) throw new ArgumentException("Le code de confirmation doit contenir 6 chiffres.", nameof(code));
        return $"{Prefixe}|{livraisonId}|{code}";
    }

    public static bool TryAnalyser(string? contenu, out long livraisonId, out string code)
    {
        livraisonId = 0;
        code = string.Empty;
        if (string.IsNullOrWhiteSpace(contenu)) return false;

        var parties = contenu.Trim().Split('|');
        if (parties.Length != 3 || parties[0] != Prefixe) return false;
        if (!long.TryParse(parties[1], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var id) || id <= 0) return false;
        if (!CodeValide(parties[2])) return false;

        livraisonId = id;
        code = parties[2];
        return true;
    }

    public static bool CodeValide(string? code)
    {
        if (code is null || code.Length != 6) return false;
        foreach (var c in code)
            if (c < '0' || c > '9') return false;
        return true;
    }
}

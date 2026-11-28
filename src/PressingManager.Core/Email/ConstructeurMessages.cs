using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace PressingManager.Core.Email;

/// <summary>
/// Transforme une ligne de la file (type + données JSON) en message prêt à envoyer.
/// Toutes les valeurs venant de la base sont encodées en HTML. Une donnée facultative absente est simplement omise ;
/// une donnée indispensable absente lève InvalidOperationException (l'e-mail passera en échec avec ce motif).
/// </summary>
public sealed class ConstructeurMessages
{
    public const string ContentIdQr = "qr-livraison@pressing.local";
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    private readonly IGenerateurQr _qr;

    public ConstructeurMessages(IGenerateurQr generateurQr) => _qr = generateurQr;

    public MessageEmail Construire(EmailSortant email)
    {
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(email.DonneesJson) ? "{}" : email.DonneesJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("Les données de l’e-mail ne sont pas un objet JSON.");

        var d = new Donnees(doc.RootElement);
        var corps = new Corps(email.DestinataireNom);
        var images = new List<ImageInline>();
        string objet;

        switch (email.TypeEmail)
        {
            case TypesEmail.CommandePrete:
                objet = $"Votre commande {Requis(d, "numero")} est prête";
                CommandePrete(corps, d);
                break;
            case TypesEmail.DernierAvertissement:
                objet = $"Dernier avertissement : commande {Requis(d, "numero")} non récupérée";
                DernierAvertissement(corps, d);
                break;
            case TypesEmail.LivraisonQrClient:
                objet = $"Livraison de votre commande {Requis(d, "numero")} : votre code de confirmation";
                LivraisonQrClient(corps, d, images);
                break;
            case TypesEmail.LivraisonAffectationLivreur:
                objet = $"Livraison à effectuer : commande {Requis(d, "numero")}";
                AffectationLivreur(corps, d);
                break;
            case TypesEmail.RecompenseFidelite:
                objet = "Une récompense de fidélité vous attend";
                RecompenseFidelite(corps, d);
                break;
            default:
                throw new InvalidOperationException($"Type d’e-mail inconnu : {email.TypeEmail}");
        }

        corps.Signature(d.Texte("agence"));
        return new MessageEmail(email.DestinataireEmail, email.DestinataireNom, objet, corps.Html(), corps.Texte(), images);
    }

    private static void CommandePrete(Corps c, Donnees d)
    {
        var agence = d.Texte("agence");
        c.Paragraphe($"Votre commande {Requis(d, "numero")} est prête à être récupérée" +
                     (agence is null ? "." : $" à l’agence {agence}."));
        if (d.Nombre("total") is { } total)
            c.Paragraphe($"Montant de la commande : {total.ToString("N0", Fr)} {d.Texte("devise")}".TrimEnd() + ".");
        if (d.Texte("agence_telephone") is { } tel)
            c.Paragraphe($"Une question ? Appelez-nous au {tel}.");
        var whatsapp = Chiffres(d.Texte("whatsapp"));
        if (whatsapp.Length is >= 8 and <= 15)
            c.ParagrapheAvecLien("Vous préférez être livré ? Contactez-nous sur WhatsApp :", $"https://wa.me/{whatsapp}");
    }

    private static void DernierAvertissement(Corps c, Donnees d)
    {
        var jours = d.Nombre("jours");
        c.Paragraphe($"Votre commande {Requis(d, "numero")} est prête mais n’a toujours pas été récupérée" +
                     (jours is null ? "." : $" (délai de {jours.Value.ToString("0", Fr)} jours dépassé)."));
        c.Paragraphe("Merci de venir la chercher dans les meilleurs délais ou de nous contacter.");
        if (d.Texte("agence_telephone") is { } tel)
            c.Paragraphe($"Contact : {tel}.");
    }

    private void LivraisonQrClient(Corps c, Donnees d, List<ImageInline> images)
    {
        var code = d.Texte("code");
        var qr = d.Texte("qr");
        if (code is null && qr is null)
            throw new InvalidOperationException("Ni code ni QR dans les données de la livraison.");

        var intro = $"Votre commande {Requis(d, "numero")} va vous être livrée";
        if (d.Texte("adresse") is { } adresse) intro += $" à l’adresse suivante : {adresse}";
        intro += ".";
        if (d.Texte("livreur") is { } livreur) intro += $" Votre livreur : {livreur}.";
        c.Paragraphe(intro);

        if (qr is not null)
        {
            if (!LivraisonQr.TryAnalyser(qr, out _, out _))
                throw new InvalidOperationException("Le contenu du QR de livraison est invalide.");
            images.Add(new ImageInline(ContentIdQr, "image/png", _qr.GenererPng(qr.Trim())));
            c.Paragraphe("À la remise de vos vêtements, présentez ce QR code au livreur :");
            c.Image(ContentIdQr, "QR code de confirmation de livraison");
        }
        if (code is not null)
            c.Paragraphe($"Vous pouvez aussi lui donner votre code de confirmation : {code}");
        c.Paragraphe("Ne communiquez ce code qu’au moment de la remise de vos vêtements.");
    }

    private static void AffectationLivreur(Corps c, Donnees d)
    {
        c.Paragraphe("Une livraison vous est affectée.");
        c.Paragraphe($"Commande : {Requis(d, "numero")}");
        if (d.Texte("client") is { } client) c.Paragraphe($"Client : {client}");
        if (d.Texte("adresse") is { } adresse) c.Paragraphe($"Adresse : {adresse}");
        c.Paragraphe("Chez le client, scannez son QR code dans la fenêtre « Confirmation de livraison » de l’application, " +
                     "ou saisissez son code à 6 chiffres.");
    }

    private static void RecompenseFidelite(Corps c, Donnees d)
    {
        var valeur = d.Nombre("valeur");
        var libelle = (d.Texte("type"), valeur) switch
        {
            ("REMISE_POURCENT", { } v) => $"{v.ToString("0.##", Fr)} % de remise sur une prochaine commande",
            ("REMISE_MONTANT", { } v) => $"{v.ToString("N0", Fr)} {d.Texte("devise")} de remise sur une prochaine commande".Replace("  ", " "),
            _ => "une récompense à utiliser sur une prochaine commande",
        };
        c.Paragraphe($"Merci pour votre fidélité ! Vous avez obtenu : {libelle}.");
        if (d.Texte("expire") is { } e && DateTimeOffset.TryParse(e, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            c.Paragraphe($"Elle est valable jusqu’au {date.ToString("d MMMM yyyy", Fr)}.");
        c.Paragraphe("Elle est utilisable dans toutes nos agences.");
    }

    private static string Requis(Donnees d, string cle) =>
        d.Texte(cle) ?? throw new InvalidOperationException($"Donnée « {cle} » manquante dans l’e-mail.");

    private static string Chiffres(string? s) => s is null ? "" : new string(s.Where(char.IsDigit).ToArray());

    // ---- lecture tolérante du JSON -------------------------------------------------------------
    private readonly struct Donnees
    {
        private readonly JsonElement _racine;
        public Donnees(JsonElement racine) => _racine = racine;

        public string? Texte(string cle)
        {
            if (!_racine.TryGetProperty(cle, out var v)) return null;
            var s = v.ValueKind switch
            {
                JsonValueKind.String => v.GetString(),
                JsonValueKind.Number => v.GetRawText(),
                _ => null,
            };
            return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        }

        public decimal? Nombre(string cle) =>
            decimal.TryParse(Texte(cle), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    // ---- assemblage HTML + texte ---------------------------------------------------------------
    private sealed class Corps
    {
        private readonly StringBuilder _html = new();
        private readonly StringBuilder _texte = new();

        public Corps(string? nom) =>
            Paragraphe(string.IsNullOrWhiteSpace(nom) ? "Bonjour," : $"Bonjour {nom.Trim()},");

        public void Paragraphe(string texte)
        {
            _html.Append("<p>").Append(WebUtility.HtmlEncode(texte)).Append("</p>\n");
            _texte.Append(texte).Append("\n\n");
        }

        public void ParagrapheAvecLien(string avant, string url)
        {
            var u = WebUtility.HtmlEncode(url);
            _html.Append("<p>").Append(WebUtility.HtmlEncode(avant)).Append(" <a href=\"").Append(u).Append("\">").Append(u).Append("</a></p>\n");
            _texte.Append(avant).Append(' ').Append(url).Append("\n\n");
        }

        public void Image(string contentId, string texteAlternatif) =>
            _html.Append("<p><img src=\"cid:").Append(contentId).Append("\" alt=\"")
                 .Append(WebUtility.HtmlEncode(texteAlternatif)).Append("\" width=\"220\" height=\"220\"></p>\n");

        public void Signature(string? agence)
        {
            Paragraphe("Cordialement,");
            Paragraphe(string.IsNullOrWhiteSpace(agence) ? "Votre pressing" : agence);
        }

        public string Html() =>
            "<html><body style=\"font-family:Arial,Helvetica,sans-serif;font-size:14px;color:#222\">\n" + _html + "</body></html>";

        public string Texte() => _texte.ToString().TrimEnd() + "\n";
    }
}

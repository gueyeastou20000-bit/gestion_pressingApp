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
        c.Titre("Votre commande est prête");
        c.Paragraphe($"Bonne nouvelle, la commande {Requis(d, "numero")} peut maintenant être retirée" +
                     (agence is null ? "." : $" à l’agence {agence}."));
        if (Date(d, "date_prete") is { } datePrete)
            c.Detail("Disponible depuis", datePrete.ToLocalTime().ToString("dd/MM/yyyy à HH:mm", Fr));
        if (d.Nombre("total") is { } total)
            c.Detail("Montant total", FormaterMontant(total, d.Texte("devise")));
        if (d.Nombre("total_paye") is { } paye)
            c.Detail("Déjà réglé", FormaterMontant(paye, d.Texte("devise")));
        if (d.Nombre("solde_restant") is { } reste)
        {
            c.Detail("Reste à régler au retrait", FormaterMontant(reste, d.Texte("devise")), reste > 0);
            c.Encadre(reste > 0
                ? "Votre commande reste à payer en partie. Le solde sera à régler lors du retrait."
                : "Votre commande est entièrement réglée. Vous pouvez venir la retirer.", reste > 0);
        }
        else
            c.Encadre("Présentez-vous à l’accueil avec votre numéro de commande pour récupérer vos articles.");
        if (d.Texte("motif") is { } motif)
            c.Paragraphe($"Information : {motif}");
        if (d.Texte("agence_telephone") is { } tel)
            c.Paragraphe($"Une question sur votre retrait ? Appelez-nous au {tel}.");
        var whatsapp = Chiffres(d.Texte("whatsapp"));
        if (whatsapp.Length is >= 8 and <= 15)
            c.ParagrapheAvecLien("Vous préférez être livré ? Contactez-nous sur WhatsApp :", $"https://wa.me/{whatsapp}");
    }

    private static void DernierAvertissement(Corps c, Donnees d)
    {
        var jours = d.Nombre("jours");
        c.Titre("Votre commande attend toujours son retrait");
        c.Paragraphe($"Nous vous informons que la commande {Requis(d, "numero")} est prête et n’a pas encore été récupérée.");
        if (d.Texte("date_retrait_prevue") is { } retrait)
            c.Detail("Date de retrait prévue", retrait);
        if (jours is not null)
            c.Detail("Délai dépassé", $"{jours.Value.ToString("0", Fr)} jours");
        c.Encadre("Merci de passer à l’agence pour retirer vos articles ou de nous contacter si vous avez besoin d’un délai supplémentaire.", true);
        if (d.Texte("agence_telephone") is { } tel)
            c.Paragraphe($"Contact : {tel}.");
    }

    private void LivraisonQrClient(Corps c, Donnees d, List<ImageInline> images)
    {
        var code = d.Texte("code");
        var qr = d.Texte("qr");
        if (code is null && qr is null)
            throw new InvalidOperationException("Ni code ni QR dans les données de la livraison.");

        c.Titre("Votre livraison est en préparation");
        var intro = $"La commande {Requis(d, "numero")} va vous être livrée";
        if (d.Texte("adresse") is { } adresse) intro += $" à l’adresse suivante : {adresse}";
        intro += ".";
        if (d.Texte("livreur") is { } livreur) intro += $" Votre livreur : {livreur}.";
        c.Paragraphe(intro);
        if (d.Texte("date_souhaitee") is { } date) c.Detail("Date prévue", date);
        if (d.Texte("creneau") is { } creneau) c.Detail("Créneau", creneau);
        if (d.Texte("telephone_contact") is { } telephone) c.Detail("Téléphone de contact", telephone);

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
        c.Encadre("Gardez ce code confidentiel. Communiquez-le au livreur uniquement au moment de la remise.", true);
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

    private static DateTimeOffset? Date(Donnees d, string cle) =>
        DateTimeOffset.TryParse(d.Texte(cle), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date) ? date : null;

    private static string FormaterMontant(decimal montant, string? devise) =>
        $"{montant.ToString("N0", Fr)}{(string.IsNullOrWhiteSpace(devise) ? "" : " " + devise)}";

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
        private readonly StringBuilder _details = new();
        private readonly StringBuilder _texte = new();

        public Corps(string? nom) =>
            Paragraphe(string.IsNullOrWhiteSpace(nom) ? "Bonjour," : $"Bonjour {nom.Trim()},");

        public void Titre(string texte) => _html.Append("<h1 style=\"margin:0 0 18px;color:#0F2A43;font-size:22px;line-height:1.3\">")
            .Append(WebUtility.HtmlEncode(texte)).Append("</h1>\n");

        public void Detail(string titre, string valeur, bool important = false)
        {
            var couleur = important ? "#B45309" : "#0F2A43";
            _details.Append("<tr><td style=\"padding:10px 12px;border-bottom:1px solid #E3E9F0;color:#6B7C8F\">")
                .Append(WebUtility.HtmlEncode(titre)).Append("</td><td style=\"padding:10px 12px;border-bottom:1px solid #E3E9F0;text-align:right;color:")
                .Append(couleur).Append(";font-weight:700\">").Append(WebUtility.HtmlEncode(valeur)).Append("</td></tr>\n");
            _texte.Append(titre).Append(" : ").Append(valeur).Append("\n");
        }

        public void Encadre(string texte, bool important = false)
        {
            var fond = important ? "#FFFBEB" : "#E8F6F6";
            var bord = important ? "#FDE68A" : "#1FA2A6";
            _html.Append("<div style=\"margin:18px 0;padding:14px 16px;background:").Append(fond)
                .Append(";border-left:4px solid ").Append(bord).Append(";border-radius:8px;color:#0F2A43;line-height:1.6\">")
                .Append(WebUtility.HtmlEncode(texte)).Append("</div>\n");
            _texte.Append(texte).Append("\n\n");
        }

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

        public string Html() => "<!doctype html><html><body style=\"margin:0;padding:24px 10px;background:#F4F7FA;font-family:Arial,Helvetica,sans-serif;color:#0F2A43\">" +
            "<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"0\"><tr><td align=\"center\">" +
            "<table role=\"presentation\" width=\"600\" cellspacing=\"0\" cellpadding=\"0\" style=\"max-width:600px;width:100%;background:#fff;border:1px solid #E3E9F0;border-radius:16px;overflow:hidden\">" +
            "<tr><td style=\"padding:22px 30px;background:#0F2A3F;color:#fff;font-size:18px;font-weight:700\"><span style=\"color:#7DE0DA\">Pressing</span> Manager</td></tr>" +
            "<tr><td style=\"height:4px;background:#1FA2A6;font-size:0\">&nbsp;</td></tr>" +
            "<tr><td style=\"padding:30px;line-height:1.65;font-size:15px\">" + _html +
            "<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" style=\"border-collapse:collapse;margin:12px 0 20px\">" + _details + "</table>" +
            "</td></tr><tr><td style=\"padding:16px 30px;background:#F4F7FA;color:#64748B;font-size:12px\">Message automatique · Merci de votre confiance.</td></tr>" +
            "</table></td></tr></table></body></html>";

        public string Texte() => _texte.ToString().TrimEnd() + "\n";
    }
}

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
    private readonly IGenerateurDocumentEmail? _documents;

    public ConstructeurMessages(IGenerateurQr generateurQr, IGenerateurDocumentEmail? documents = null)
    {
        _qr = generateurQr;
        _documents = documents;
    }

    public MessageEmail Construire(EmailSortant email, byte[]? logo = null, string? logoMime = null)
    {
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(email.DonneesJson) ? "{}" : email.DonneesJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("Les données de l’e-mail ne sont pas un objet JSON.");

        var d = new Donnees(doc.RootElement);
        var corps = new EmailTemplateBuilder(email.DestinataireNom);
        var images = new List<ImageInline>();
        if (logo is { Length: > 0 } && logoMime is "image/png" or "image/jpeg")
        {
            corps.LogoEntreprise = true;
            images.Add(new ImageInline("logo-entreprise@pressing.local", logoMime, logo));
        }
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
            case TypesEmail.LivraisonConfirmee:
                objet = $"Commande n° {Requis(d, "numero")} livrée";
                corps.Titre("Votre livraison est confirmée");
                corps.Paragraphe($"La commande {Requis(d, "numero")} vous a été remise. Merci de votre confiance.");
                if (d.Texte("date_livraison") is { } dateLivraison) corps.Detail("Livrée le", dateLivraison);
                if (d.Texte("livreur") is { } nomLivreur) corps.Detail("Livreur", nomLivreur);
                if (d.Texte("receptionnaire") is { } receptionnaire) corps.Detail("Réceptionnaire", receptionnaire);
                corps.Paragraphe("Vous trouverez le reçu final en PDF ci-joint.");
                AjouterDetailsCommande(corps, d);
                break;
            case TypesEmail.RecompenseFidelite:
                objet = "Une récompense de fidélité vous attend";
                RecompenseFidelite(corps, d);
                break;
            case TypesEmail.CommandeEnregistree:
                objet = $"Commande n° {Requis(d, "numero")} enregistrée";
                corps.Titre("Votre commande est enregistrée");
                corps.Paragraphe($"Nous avons bien enregistré votre commande {Requis(d, "numero")}.");
                AjouterDetailsCommande(corps, d);
                corps.Paragraphe("Vous trouverez la note complète de votre commande en PDF ci-jointe.");
                break;
            case TypesEmail.DemandePaiement:
                objet = $"Demande de paiement — n° {Requis(d, "numero")}";
                corps.Titre("Informations de paiement");
                corps.Paragraphe($"Voici les informations pour régler la commande {Requis(d, "numero")}.");
                if (d.Nombre("solde_restant") is { } du) corps.Detail("Montant dû", FormaterMontant(du, d.Texte("devise")), true);
                if (d.Texte("echeance") is { } echeance) corps.Detail("Échéance", echeance);
                corps.Paragraphe("Vous trouverez la facture avec les informations de paiement en pièce jointe.");
                AjouterDetailsCommande(corps, d);
                break;
            case TypesEmail.PaiementRecu:
                objet = $"Reçu de paiement n° {Requis(d, "numero_recu")}";
                corps.Titre("Votre paiement est confirmé");
                corps.Paragraphe($"Le paiement de la commande {Requis(d, "numero")} a bien été enregistré.");
                if (d.Nombre("montant_paiement") is { } montant) corps.Detail("Montant reçu", FormaterMontant(montant, d.Texte("devise")), true);
                if (d.Texte("moyen") is { } moyen) corps.Detail("Mode de paiement", moyen);
                if (d.Texte("reference") is { } reference) corps.Detail("Référence", reference);
                if (d.Nombre("solde_restant") is { } reste) corps.Detail("Reste à payer", FormaterMontant(reste, d.Texte("devise")));
                corps.Paragraphe("Vous trouverez votre reçu en PDF ci-joint.");
                break;
            case TypesEmail.Remboursement:
                objet = $"Remboursement — commande n° {Requis(d, "numero")}";
                corps.Titre("Votre remboursement est enregistré");
                corps.Paragraphe($"Le remboursement de la commande {Requis(d, "numero")} a été enregistré.");
                if (d.Nombre("montant_paiement") is { } montantRemboursement) corps.Detail("Montant remboursé", FormaterMontant(montantRemboursement, d.Texte("devise")), true);
                if (d.Texte("motif") is { } motifRemboursement) corps.Detail("Motif", motifRemboursement);
                if (d.Texte("moyen") is { } moyenRemboursement) corps.Detail("Mode", moyenRemboursement);
                corps.Paragraphe("Vous trouverez le reçu de remboursement en PDF ci-joint.");
                break;
            case TypesEmail.RapportCommande:
                objet = $"Récapitulatif de commande — n° {Requis(d, "numero")}";
                corps.Titre("Récapitulatif de votre commande");
                corps.Paragraphe($"Voici le détail de la commande {Requis(d, "numero")}, avec les montants enregistrés à ce jour.");
                AjouterDetailsCommande(corps, d);
                corps.Paragraphe("Le récapitulatif complet est joint en PDF.");
                break;
            case TypesEmail.MessagePromotion:
                objet = Requis(d, "objet");
                corps.Titre(objet);
                corps.Paragraphe(Requis(d, "message"));
                break;
            case TypesEmail.MessageAssistant:
            case TypesEmail.RelanceProgrammee:
                objet = Requis(d, "objet");
                corps.Titre(objet);
                corps.Paragraphe(Requis(d, "message"));
                if (d.Texte("numero") is { } numCmd) corps.Detail("Commande associée", numCmd);
                break;
            default:
                throw new InvalidOperationException($"Type d’e-mail inconnu : {email.TypeEmail}");
        }

        corps.Signature(d.Texte("agence"), d);
        var sujet = d.Texte("agence") is { Length: > 0 } nomAgence ? $"[{nomAgence}] {objet}" : objet;
        var joindreDocument = email.TypeEmail is TypesEmail.CommandeEnregistree or TypesEmail.DemandePaiement or TypesEmail.RapportCommande or
            TypesEmail.PaiementRecu or TypesEmail.Remboursement or TypesEmail.LivraisonConfirmee or TypesEmail.LivraisonQrClient;
        var pieces = _documents is null || !joindreDocument ? Array.Empty<PieceJointeEmail>() : new[] { _documents.Generer(email, logo, logoMime) };
        return new MessageEmail(email.DestinataireEmail, email.DestinataireNom, sujet, corps.Html(), corps.Texte(), images, pieces);
    }

    private static void AjouterDetailsCommande(EmailTemplateBuilder corps, Donnees d)
    {
        corps.LignesCommande(d.Lignes());
        if (d.Texte("date_depot") is { } depot) corps.Detail("Date de dépôt", depot);
        if (d.Texte("date_retrait_prevue") is { } retrait) corps.Detail("Retrait prévu", retrait);
        if (d.Nombre("sous_total") is { } sousTotal) corps.Detail("Sous-total", FormaterMontant(sousTotal, d.Texte("devise")));
        if (d.Nombre("remise") is { } remise) corps.Detail("Remise", FormaterMontant(remise, d.Texte("devise")));
        if (d.Nombre("frais_livraison") is { } frais) corps.Detail("Livraison", FormaterMontant(frais, d.Texte("devise")));
        if (d.Nombre("total") is { } total) corps.Detail("Total", FormaterMontant(total, d.Texte("devise")), true);
        if (d.Nombre("solde_restant") is { } solde) corps.Detail("Reste à payer", FormaterMontant(solde, d.Texte("devise")));
    }

    private static void CommandePrete(EmailTemplateBuilder c, Donnees d)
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

    private static void DernierAvertissement(EmailTemplateBuilder c, Donnees d)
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

    private void LivraisonQrClient(EmailTemplateBuilder c, Donnees d, List<ImageInline> images)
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
        if (d.Texte("zone") is { } zone) c.Detail("Zone", zone);
        if (d.Nombre("frais_livraison") is { } frais) c.Detail("Frais de livraison", FormaterMontant(frais, d.Texte("devise")));
        if (d.Texte("date_souhaitee") is { } date) c.Detail("Date prévue", date);
        if (d.Texte("creneau") is { } creneau) c.Detail("Créneau", creneau);
        if (d.Texte("telephone_contact") is { } telephone) c.Detail("Téléphone de contact", telephone);
        if (d.Nombre("total") is { } total) c.Detail("Total actualisé", FormaterMontant(total, d.Texte("devise")), true);
        if (d.Nombre("solde_restant") is { } solde) c.Detail("Reste à payer", FormaterMontant(solde, d.Texte("devise")));

        if (qr is not null)
        {
            if (!LivraisonQr.TryAnalyser(qr, out var livraisonId, out _))
                throw new InvalidOperationException("Le contenu du QR de livraison est invalide.");
            c.Detail("Identifiant de livraison", livraisonId.ToString(Fr));
            images.Add(new ImageInline(ContentIdQr, "image/png", _qr.GenererPng(qr.Trim())));
            c.Paragraphe("À la remise de vos vêtements, présentez ce QR code au livreur :");
            c.Image(ContentIdQr, "QR code de confirmation de livraison");
        }
        if (code is not null)
            c.Paragraphe($"Vous pouvez aussi lui donner votre code de confirmation : {code}");
        c.Encadre("Gardez ce code confidentiel. Communiquez-le au livreur uniquement au moment de la remise.", true);
        if (d.Lignes().Any())
        {
            c.LignesCommande(d.Lignes());
            c.Paragraphe("Vous trouverez la facture actualisée en PDF ci-jointe.");
        }
    }

    private static void AffectationLivreur(EmailTemplateBuilder c, Donnees d)
    {
        c.Paragraphe("Une livraison vous est affectée.");
        c.Paragraphe($"Commande : {Requis(d, "numero")}");
        if (d.Texte("client") is { } client) c.Paragraphe($"Client : {client}");
        if (d.Texte("adresse") is { } adresse) c.Paragraphe($"Adresse : {adresse}");
        if (d.Texte("zone") is { } zone) c.Detail("Zone", zone);
        if (d.Nombre("frais_livraison") is { } frais) c.Detail("Frais", FormaterMontant(frais, d.Texte("devise")));
        if (d.Texte("date_souhaitee") is { } date) c.Detail("Date souhaitée", date);
        if (d.Texte("creneau") is { } creneau) c.Detail("Créneau", creneau);
        c.Paragraphe("Chez le client, scannez son QR code dans la fenêtre « Confirmation de livraison » de l’application, " +
                     "ou saisissez son code à 6 chiffres.");
    }

    private static void RecompenseFidelite(EmailTemplateBuilder c, Donnees d)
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

        public IEnumerable<JsonElement> Lignes()
        {
            if (_racine.TryGetProperty("lignes", out var lignes) && lignes.ValueKind == JsonValueKind.Array)
                foreach (var ligne in lignes.EnumerateArray()) yield return ligne;
        }
    }

    private static string? TexteLigne(JsonElement ligne, string cle) =>
        ligne.ValueKind == JsonValueKind.Object && ligne.TryGetProperty(cle, out var valeur)
            ? valeur.ValueKind == JsonValueKind.String ? valeur.GetString() : valeur.ToString()
            : null;

    private static string MontantLigne(JsonElement ligne, string cle)
    {
        if (!ligne.TryGetProperty(cle, out var valeur) ||
            !decimal.TryParse(valeur.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var montant)) return "—";
        return montant.ToString("N0", Fr);
    }

    // ---- assemblage HTML + texte ---------------------------------------------------------------
    private sealed class EmailTemplateBuilder
    {
        private readonly StringBuilder _html = new();
        private readonly StringBuilder _details = new();
        private readonly StringBuilder _lignesHtml = new();
        private readonly StringBuilder _texte = new();
        private string _preheader = "Suivi de votre commande auprès de votre pressing.";
        private string? _agence;
        private string? _actionHtml;
        public bool LogoEntreprise { get; set; }
        private string? _adresseAgence;
        private string? _telephoneAgence;
        private string? _emailAgence;
        private string? _horairesAgence;

        public EmailTemplateBuilder(string? nom) =>
            Paragraphe(string.IsNullOrWhiteSpace(nom) ? "Bonjour," : $"Bonjour {nom.Trim()},");

        public void Titre(string texte)
        {
            _preheader = texte;
            _html.Append("<h1 style=\"margin:0 0 18px;color:#0B1B3A;font-size:22px;line-height:1.3\">")
                .Append(WebUtility.HtmlEncode(texte)).Append("</h1>\n");
        }

        public void Detail(string titre, string valeur, bool important = false)
        {
            var couleur = important ? "#C2570C" : "#12264F";
            _details.Append("<tr><td style=\"padding:10px 12px;border-bottom:1px solid #E3E9F0;color:#6B7C8F\">")
                .Append(WebUtility.HtmlEncode(titre)).Append("</td><td style=\"padding:10px 12px;border-bottom:1px solid #E3E9F0;text-align:right;color:")
                .Append(couleur).Append(";font-weight:700\">").Append(WebUtility.HtmlEncode(valeur)).Append("</td></tr>\n");
            _texte.Append(titre).Append(" : ").Append(valeur).Append("\n");
        }

        public void LignesCommande(IEnumerable<JsonElement> lignes)
        {
            foreach (var ligne in lignes)
            {
                var designation = TexteLigne(ligne, "designation") ?? "Article";
                var quantite = TexteLigne(ligne, "quantite") ?? "1";
                var prix = MontantLigne(ligne, "prix_unitaire");
                var remise = MontantLigne(ligne, "remise");
                var total = MontantLigne(ligne, "total");
                _lignesHtml.Append("<tr><td style=\"padding:9px 8px;border-bottom:1px solid #E3E9F0\">")
                    .Append(WebUtility.HtmlEncode(designation)).Append("</td><td style=\"padding:9px 8px;text-align:center;border-bottom:1px solid #E3E9F0\">")
                    .Append(WebUtility.HtmlEncode(quantite)).Append("</td><td style=\"padding:9px 8px;text-align:right;border-bottom:1px solid #E3E9F0\">")
                    .Append(WebUtility.HtmlEncode(prix)).Append("</td><td style=\"padding:9px 8px;text-align:right;border-bottom:1px solid #E3E9F0\">")
                    .Append(WebUtility.HtmlEncode(remise)).Append("</td><td style=\"padding:9px 8px;text-align:right;font-weight:700;border-bottom:1px solid #E3E9F0\">")
                    .Append(WebUtility.HtmlEncode(total)).Append("</td></tr>");
                _texte.Append($"{designation} · {quantite} × {prix} · remise {remise} · total {total}\n");
            }
        }

        public void Encadre(string texte, bool important = false)
        {
            var fond = important ? "#FFF7ED" : "#F4F6FA";
            var bord = important ? "#F97316" : "#1C3566";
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
            _html.Append("<p>").Append(WebUtility.HtmlEncode(avant)).Append("</p>\n");
            _actionHtml = "<table role=\"presentation\" cellspacing=\"0\" cellpadding=\"0\" style=\"margin:20px auto\"><tr><td bgcolor=\"#F97316\" style=\"border-radius:10px;text-align:center\"><a href=\"" + u + "\" style=\"display:inline-block;padding:13px 22px;color:#0B1B3A;text-decoration:none;font-weight:700;border-radius:10px\">Contacter l’agence</a></td></tr></table>";
            _texte.Append(avant).Append(' ').Append(url).Append("\n\n");
        }

        public void Image(string contentId, string texteAlternatif) =>
            _html.Append("<p><img src=\"cid:").Append(contentId).Append("\" alt=\"")
                 .Append(WebUtility.HtmlEncode(texteAlternatif)).Append("\" width=\"220\" height=\"220\"></p>\n");

        public void Signature(string? agence, Donnees donnees)
        {
            _agence = agence;
            _adresseAgence = donnees.Texte("agence_adresse");
            _telephoneAgence = donnees.Texte("agence_telephone");
            _emailAgence = donnees.Texte("agence_email");
            _horairesAgence = donnees.Texte("agence_horaires");
            Paragraphe("Cordialement,");
            Paragraphe(string.IsNullOrWhiteSpace(agence) ? "Votre pressing" : agence);
        }

        public string Html() => "<!doctype html><html><body style=\"margin:0;padding:24px 10px;background:#F4F6FA;font-family:Arial,Helvetica,sans-serif;color:#0F172A\">" +
            "<div style=\"display:none;max-height:0;overflow:hidden;opacity:0;color:transparent\">" + WebUtility.HtmlEncode(_preheader) + "</div>" +
            "<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"0\"><tr><td align=\"center\">" +
            "<table role=\"presentation\" width=\"600\" cellspacing=\"0\" cellpadding=\"0\" style=\"max-width:600px;width:100%;background:#fff;border:1px solid #E3E9F0;border-radius:16px;overflow:hidden\">" +
            "<tr><td style=\"padding:22px 30px;background:#0B1B3A;color:#fff;font-size:18px;font-weight:700\">" +
            (LogoEntreprise ? "<img src=\"cid:logo-entreprise@pressing.local\" alt=\"Logo\" style=\"display:block;max-width:180px;max-height:64px;margin-bottom:10px\">" : "Pressing Manager") +
            (string.IsNullOrWhiteSpace(_agence) ? "" : "<div style=\"margin-top:5px;color:#FFFFFF;font-size:13px;font-weight:400\">" + WebUtility.HtmlEncode(_agence) + "</div>") + "</td></tr>" +
            "<tr><td style=\"height:3px;background:#F97316;font-size:0\">&nbsp;</td></tr>" +
            "<tr><td style=\"padding:30px;line-height:1.65;font-size:15px\">" + _html +
            (_lignesHtml.Length == 0 ? "" : "<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" style=\"border-collapse:collapse;margin:12px 0 20px;font-size:13px\"><tr style=\"background:#F4F6FA;color:#12264F;font-weight:700\"><td style=\"padding:9px 8px\">Désignation</td><td style=\"padding:9px 8px;text-align:center\">Qté</td><td style=\"padding:9px 8px;text-align:right\">Prix</td><td style=\"padding:9px 8px;text-align:right\">Remise</td><td style=\"padding:9px 8px;text-align:right\">Total</td></tr>" + _lignesHtml + "</table>") +
            "<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" style=\"border-collapse:collapse;margin:12px 0 20px\">" + _details + "</table>" + (_actionHtml ?? "") +
            "</td></tr><tr><td style=\"padding:16px 30px;background:#F4F6FA;color:#5B6478;font-size:12px;line-height:1.6\">" +
            WebUtility.HtmlEncode(string.Join(" · ", new[] { _agence, _adresseAgence, _telephoneAgence, _emailAgence, _horairesAgence }.Where(s => !string.IsNullOrWhiteSpace(s)))) +
            "<br>Message automatique. Les messages de service concernent votre commande. Les offres sont envoyées uniquement avec votre accord. Pour modifier vos préférences e-mail, contactez votre agence.</td></tr>" +
            "</table></td></tr></table></body></html>";

        public string Texte() => _texte.ToString().TrimEnd() + "\n";
    }
}

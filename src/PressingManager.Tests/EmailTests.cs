using PressingManager.Core.Email;
using PressingManager.Infrastructure.Email;
using Xunit;

namespace PressingManager.Tests;

// ---------------------------------------------------------------------------------------------
// Doublures de test
// ---------------------------------------------------------------------------------------------
internal sealed class FauxQr : IGenerateurQr
{
    public List<string> Contenus { get; } = new();
    public byte[] GenererPng(string contenu) { Contenus.Add(contenu); return new byte[] { 1, 2, 3 }; }
}

internal sealed class FauxExpediteur : IExpediteurEmail
{
    public List<MessageEmail> Envoyes { get; } = new();
    public List<ConfigurationSmtp> Configs { get; } = new();
    public Exception? ALever { get; set; }
    public Task EnvoyerAsync(ConfigurationSmtp configuration, MessageEmail message, CancellationToken ct = default)
    {
        if (ALever is not null) throw ALever;
        Configs.Add(configuration);
        Envoyes.Add(message);
        return Task.CompletedTask;
    }
}

internal sealed class FauxConfigurations : IConfigurationSmtpRepository
{
    public ConfigurationSmtp? Configuration { get; set; } =
        new("smtp.test", 587, SecuriteSmtp.StartTls, "id", "secret", "pressing@test.cm", "Pressing", null, 100);
    public int DejaEnvoyes { get; set; }
    public Task<ConfigurationSmtp?> ObtenirAsync(long entrepriseId, CancellationToken ct = default) => Task.FromResult(Configuration);
    public Task<int> CompterEnvoyesDerniereHeureAsync(long entrepriseId, CancellationToken ct = default) => Task.FromResult(DejaEnvoyes);
}

internal sealed class FausseReservation : IReservationEmail
{
    public FausseReservation(EmailSortant email) => Email = email;
    public EmailSortant Email { get; }
    public string Issue { get; private set; } = "aucune";
    public string? Detail { get; private set; }
    public TimeSpan? Delai { get; private set; }
    public Task MarquerEnvoyeAsync(CancellationToken ct = default) { Issue = "envoye"; return Task.CompletedTask; }
    public Task MarquerEchecAsync(string erreur, CancellationToken ct = default) { Issue = "echec"; Detail = erreur; return Task.CompletedTask; }
    public Task ReporterAsync(TimeSpan delai, string raison, CancellationToken ct = default) { Issue = "reporte"; Detail = raison; Delai = delai; return Task.CompletedTask; }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class FausseFile : IFileEmailRepository
{
    private readonly Queue<FausseReservation> _restantes;
    public List<FausseReservation> Toutes { get; }
    public FausseFile(params EmailSortant[] emails)
    {
        Toutes = emails.Select(e => new FausseReservation(e)).ToList();
        _restantes = new Queue<FausseReservation>(Toutes);
    }
    public Task<IReservationEmail?> ReserverProchainAsync(CancellationToken ct = default) =>
        Task.FromResult<IReservationEmail?>(_restantes.Count > 0 ? _restantes.Dequeue() : null);
}

internal static class Fabrique
{
    public static EmailSortant Email(string type, string json, string? nom = "Mme Aïcha", long id = 1) =>
        new(id, 1, type, "client@test.cm", nom, json, 0);

    public static ServiceEnvoiEmails Service(FausseFile file, FauxConfigurations c, FauxExpediteur x, FauxQr? qr = null) =>
        new(file, c, x, qr ?? new FauxQr());
}

// ---------------------------------------------------------------------------------------------
// Format du QR
// ---------------------------------------------------------------------------------------------
public class LivraisonQrTests
{
    [Fact]
    public void Construire_puis_analyser_redonne_les_memes_valeurs()
    {
        var contenu = LivraisonQr.Construire(42, "012345");
        Assert.Equal("PMLIV|42|012345", contenu);
        Assert.True(LivraisonQr.TryAnalyser(contenu, out var id, out var code));
        Assert.Equal(42L, id);
        Assert.Equal("012345", code);
    }

    [Fact]
    public void Analyser_refuse_les_contenus_invalides()
    {
        foreach (var mauvais in new[] { null, "", "XX|1|123456", "PMLIV|0|123456", "PMLIV|1|12345", "PMLIV|1|12345a", "PMLIV|-1|123456", "PMLIV|1|123456|9", "PMLIV|1" })
            Assert.False(LivraisonQr.TryAnalyser(mauvais, out _, out _));
    }
}

// ---------------------------------------------------------------------------------------------
// Contenu des messages
// ---------------------------------------------------------------------------------------------
public class ConstructeurMessagesTests
{
    private static MessageEmail Construire(string type, string json, string? nom = "Mme Aïcha", FauxQr? qr = null) =>
        new ConstructeurMessages(qr ?? new FauxQr()).Construire(Fabrique.Email(type, json, nom));

    [Fact]
    public void CommandePrete_contient_numero_agence_et_lien_whatsapp()
    {
        var m = Construire(TypesEmail.CommandePrete,
            """{"numero":"CLEAN-2026-000003","agence":"Cleanexpress","agence_telephone":"+237 6 99 00 11 22","whatsapp":"237699001122","total":6000,"devise":"XAF"}""");
        Assert.Equal("[Cleanexpress] Votre commande CLEAN-2026-000003 est prête", m.Objet);
        Assert.Contains("Bonjour Mme Aïcha,", m.CorpsTexte);
        Assert.Contains("Cleanexpress", m.CorpsHtml);
        Assert.Contains("https://wa.me/237699001122", m.CorpsHtml);
        Assert.Contains("https://wa.me/237699001122", m.CorpsTexte);
        Assert.Empty(m.Images);
    }

    [Fact]
    public void CommandePrete_sans_whatsapp_ni_telephone_reste_valide()
    {
        var m = Construire(TypesEmail.CommandePrete, """{"numero":"N1","whatsapp":""}""", nom: null);
        Assert.Contains("Bonjour,", m.CorpsTexte);
        Assert.DoesNotContain("wa.me", m.CorpsHtml);
    }

    [Fact]
    public void Les_valeurs_venant_de_la_base_sont_encodees_en_html()
    {
        var m = Construire(TypesEmail.CommandePrete, """{"numero":"N1","agence":"<script>alert(1)</script>"}""");
        Assert.DoesNotContain("<script>", m.CorpsHtml);
        Assert.Contains("&lt;script&gt;", m.CorpsHtml);
    }

    [Fact]
    public void QrClient_integre_l_image_et_le_code_et_demande_le_bon_contenu_au_generateur()
    {
        var qr = new FauxQr();
        var m = Construire(TypesEmail.LivraisonQrClient,
            """{"numero":"N1","code":"123274","qr":"PMLIV|1|123274","livreur":"Moussa","adresse":"Akwa, rue des Palmiers"}""", qr: qr);
        Assert.Equal("PMLIV|1|123274", qr.Contenus.Single());
        var image = Assert.Single(m.Images);
        Assert.Equal(ConstructeurMessages.ContentIdQr, image.ContentId);
        Assert.Equal("image/png", image.TypeMime);
        Assert.Contains("cid:" + ConstructeurMessages.ContentIdQr, m.CorpsHtml);
        Assert.Contains("123274", m.CorpsTexte);
        Assert.Contains("Moussa", m.CorpsTexte);
    }

    [Fact]
    public void QrClient_avec_un_qr_invalide_est_refuse()
    {
        Assert.Throws<InvalidOperationException>(() =>
            Construire(TypesEmail.LivraisonQrClient, """{"numero":"N1","qr":"n'importe quoi"}"""));
    }

    [Fact]
    public void QrClient_sans_code_ni_qr_est_refuse()
    {
        Assert.Throws<InvalidOperationException>(() => Construire(TypesEmail.LivraisonQrClient, """{"numero":"N1"}"""));
    }

    [Fact]
    public void DernierAvertissement_mentionne_la_commande_et_le_delai()
    {
        var m = Construire(TypesEmail.DernierAvertissement, """{"numero":"N9","jours":15}""");
        Assert.Contains("Dernier avertissement", m.Objet);
        Assert.Contains("N9", m.Objet);
        Assert.Contains("15 jours", m.CorpsTexte);
    }

    [Fact]
    public void Recompense_pourcentage_affiche_le_taux_et_la_date_d_expiration()
    {
        var m = Construire(TypesEmail.RecompenseFidelite,
            """{"type":"REMISE_POURCENT","valeur":10.00,"seuil":2,"expire":"2027-02-26T12:41:22.995124+01:00"}""");
        Assert.Contains("10 % de remise", m.CorpsTexte);
        Assert.Contains("26 février 2027", m.CorpsTexte);
    }

    [Fact]
    public void Affectation_livreur_explique_le_scan()
    {
        var m = Construire(TypesEmail.LivraisonAffectationLivreur, """{"numero":"N1","adresse":"Akwa","client":"Mme Aïcha"}""", nom: "Moussa");
        Assert.Contains("Adresse : Akwa", m.CorpsTexte);
        Assert.Contains("scannez", m.CorpsTexte);
    }

    [Fact]
    public void Type_inconnu_ou_numero_manquant_sont_refuses()
    {
        Assert.Throws<InvalidOperationException>(() => Construire("AUTRE", "{}"));
        Assert.Throws<InvalidOperationException>(() => Construire(TypesEmail.CommandePrete, "{}"));
    }
}

public class GenerateurDocumentEmailTests
{
    [Fact]
    public void Genere_une_facture_pdf_avec_un_nom_et_un_format_corrects()
    {
        var email = new EmailSortant(42, 1, TypesEmail.PaiementRecu, "client@test.cm", "Client Test",
            """{"numero":"AG01-2026-000042","numero_recu":"RC-42","agence":"Akwa","client":"Client Test","devise":"XAF","total":12000,"deja_paye":5000,"solde_restant":7000,"montant_paiement":5000,"moyen":"Mobile Money","reference":"TX-123","lignes":[{"designation":"Chemise — Lavage","quantite":2,"prix_unitaire":6000,"total":12000}]}""", 0);

        var piece = new GenerateurDocumentEmail().Generer(email);

        Assert.Equal("Recu_RC-42.pdf", piece.NomFichier);
        Assert.Equal("application/pdf", piece.TypeMime);
        Assert.True(piece.Contenu.Length > 1000);
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(piece.Contenu, 0, 5));
    }

    [Fact]
    public void Genere_un_document_separe_pour_un_remboursement()
    {
        var email = new EmailSortant(43, 1, TypesEmail.Remboursement, "client@test.cm", "Client Test",
            """{"numero":"AG01-2026-000043","numero_recu":"RC-43","devise":"XAF","montant_paiement":2000,"motif":"Article abîmé"}""", 0);

        var piece = new GenerateurDocumentEmail().Generer(email);

        Assert.Equal("Remboursement_RC-43.pdf", piece.NomFichier);
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(piece.Contenu, 0, 5));
    }
}

// ---------------------------------------------------------------------------------------------
// Cycle d'envoi
// ---------------------------------------------------------------------------------------------
public class ServiceEnvoiEmailsTests
{
    private const string JsonPrete = """{"numero":"N1"}""";

    [Fact]
    public async Task Un_envoi_reussi_marque_l_email_envoye_avec_la_config_de_son_entreprise()
    {
        var file = new FausseFile(Fabrique.Email(TypesEmail.CommandePrete, JsonPrete));
        var x = new FauxExpediteur();
        var r = await Fabrique.Service(file, new FauxConfigurations(), x).ExecuterCycleAsync();

        Assert.Equal(new ResumeCycle(1, 0, 0), r);
        Assert.Equal("envoye", file.Toutes[0].Issue);
        Assert.Equal("pressing@test.cm", Assert.Single(x.Configs).AdresseExpediteur);
    }

    [Fact]
    public async Task Sans_configuration_smtp_l_email_est_reporte_sans_compter_de_tentative()
    {
        var file = new FausseFile(Fabrique.Email(TypesEmail.CommandePrete, JsonPrete));
        var x = new FauxExpediteur();
        var r = await Fabrique.Service(file, new FauxConfigurations { Configuration = null }, x).ExecuterCycleAsync();

        Assert.Equal(new ResumeCycle(0, 0, 1), r);
        Assert.Equal("reporte", file.Toutes[0].Issue);
        Assert.Equal(ServiceEnvoiEmails.DelaiConfiguration, file.Toutes[0].Delai);
        Assert.Empty(x.Envoyes);
    }

    [Fact]
    public async Task La_limite_horaire_reporte_l_email()
    {
        var file = new FausseFile(Fabrique.Email(TypesEmail.CommandePrete, JsonPrete));
        var x = new FauxExpediteur();
        var r = await Fabrique.Service(file, new FauxConfigurations { DejaEnvoyes = 100 }, x).ExecuterCycleAsync();

        Assert.Equal(1, r.Reportes);
        Assert.Contains("Limite horaire", file.Toutes[0].Detail!);
        Assert.Empty(x.Envoyes);
    }

    [Fact]
    public async Task Une_coupure_reseau_reporte_et_arrete_le_cycle_sans_toucher_aux_autres()
    {
        var file = new FausseFile(
            Fabrique.Email(TypesEmail.CommandePrete, JsonPrete, id: 1),
            Fabrique.Email(TypesEmail.CommandePrete, JsonPrete, id: 2));
        var x = new FauxExpediteur { ALever = new ReseauIndisponibleException("DNS") };
        var r = await Fabrique.Service(file, new FauxConfigurations(), x).ExecuterCycleAsync();

        Assert.Equal(new ResumeCycle(0, 0, 1), r);
        Assert.Equal("reporte", file.Toutes[0].Issue);
        Assert.Equal(ServiceEnvoiEmails.DelaiReseau, file.Toutes[0].Delai);
        Assert.Equal("aucune", file.Toutes[1].Issue);
    }

    [Fact]
    public async Task Un_refus_du_serveur_smtp_passe_par_marquer_echec()
    {
        var file = new FausseFile(Fabrique.Email(TypesEmail.CommandePrete, JsonPrete));
        var x = new FauxExpediteur { ALever = new InvalidOperationException("535 Authentification refusée") };
        var r = await Fabrique.Service(file, new FauxConfigurations(), x).ExecuterCycleAsync();

        Assert.Equal(new ResumeCycle(0, 1, 0), r);
        Assert.Equal("echec", file.Toutes[0].Issue);
        Assert.Contains("535", file.Toutes[0].Detail!);
    }

    [Fact]
    public async Task Un_message_impossible_a_construire_est_en_echec_sans_envoi()
    {
        var file = new FausseFile(Fabrique.Email(TypesEmail.CommandePrete, "{}"));
        var x = new FauxExpediteur();
        var r = await Fabrique.Service(file, new FauxConfigurations(), x).ExecuterCycleAsync();

        Assert.Equal(1, r.Echecs);
        Assert.Contains("impossible à construire", file.Toutes[0].Detail!);
        Assert.Empty(x.Envoyes);
    }

    [Fact]
    public async Task Le_mot_de_passe_smtp_n_apparait_jamais_dans_le_journal_ni_dans_le_motif_d_echec()
    {
        var journal = new List<string>();
        var file = new FausseFile(Fabrique.Email(TypesEmail.CommandePrete, JsonPrete));
        var x = new FauxExpediteur { ALever = new InvalidOperationException("échec technique") };
        var service = new ServiceEnvoiEmails(file, new FauxConfigurations(), x, new FauxQr(), journal.Add);
        await service.ExecuterCycleAsync();

        Assert.DoesNotContain(journal, l => l.Contains("secret"));
        Assert.DoesNotContain("secret", file.Toutes[0].Detail!);
    }

    [Fact]
    public async Task La_file_vide_ne_fait_rien()
    {
        var r = await Fabrique.Service(new FausseFile(), new FauxConfigurations(), new FauxExpediteur()).ExecuterCycleAsync();
        Assert.Equal(new ResumeCycle(0, 0, 0), r);
    }

    [Fact]
    public async Task Le_test_d_envoi_exige_une_configuration()
    {
        var service = Fabrique.Service(new FausseFile(), new FauxConfigurations { Configuration = null }, new FauxExpediteur());
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.EnvoyerTestAsync(1, "moi@test.cm"));
    }
}

// ---------------------------------------------------------------------------------------------
// Chiffrement du mot de passe SMTP
// ---------------------------------------------------------------------------------------------
public class ProtecteurSecretTests
{
    [Fact]
    public void Aller_retour_et_chiffrements_differents_a_chaque_appel()
    {
        var p = ProtecteurSecretAesGcm.DepuisBase64(ProtecteurSecretAesGcm.GenererCleBase64());
        var a = p.Proteger("mot de passe d'application é€");
        var b = p.Proteger("mot de passe d'application é€");
        Assert.True(a != b);
        Assert.DoesNotContain("mot de passe", a);
        Assert.Equal("mot de passe d'application é€", p.Reveler(a));
    }

    [Fact]
    public void Une_mauvaise_cle_ou_un_secret_modifie_sont_refuses()
    {
        var p1 = ProtecteurSecretAesGcm.DepuisBase64(ProtecteurSecretAesGcm.GenererCleBase64());
        var p2 = ProtecteurSecretAesGcm.DepuisBase64(ProtecteurSecretAesGcm.GenererCleBase64());
        var secret = p1.Proteger("abc");
        Assert.Throws<InvalidOperationException>(() => p2.Reveler(secret));

        var octets = Convert.FromBase64String(secret[3..]);
        octets[^1] ^= 0x01;
        Assert.Throws<InvalidOperationException>(() => p1.Reveler("v1:" + Convert.ToBase64String(octets)));
        Assert.Throws<InvalidOperationException>(() => p1.Reveler("pas du tout un secret"));
    }

    [Fact]
    public void Une_cle_de_mauvaise_taille_est_refusee()
    {
        Assert.Throws<ArgumentException>(() => new ProtecteurSecretAesGcm(new byte[16]));
    }
}

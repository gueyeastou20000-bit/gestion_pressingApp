using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using PressingManager.Core.Email;
using PressingManager.Core.IA;
using PressingManager.Core.Licences;
using PressingManager.Infrastructure.IA;
using Xunit;

namespace PressingManager.Tests;

internal sealed class HandlerHttpCapture : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, string?, HttpResponseMessage> _handler;
    public List<(Uri? Uri, string? Corps, HttpRequestMessage Requete)> Appels { get; } = new();

    public HandlerHttpCapture(Func<HttpRequestMessage, string?, HttpResponseMessage> handler)
    {
        _handler = handler;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var corps = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Appels.Add((request.RequestUri, corps, request));
        return _handler(request, corps);
    }
}

public class ConfigurationEtClientsIaTests
{
    [Fact]
    public void ConfigurationIa_borne_contexte_entre_25k_et_40k_et_desactive_thinking_par_defaut()
    {
        var defaut = new ConfigurationIa();
        Assert.False(defaut.ThinkingActif);
        Assert.Equal(25000, defaut.ContexteBorne);
        Assert.Equal("qwen3.5:2b-q4_K_M", defaut.ModeleLocal);

        Assert.Equal(25000, new ConfigurationIa(LimiteContexte: 8000).ContexteBorne);
        Assert.Equal(32000, new ConfigurationIa(LimiteContexte: 32000).ContexteBorne);
        Assert.Equal(40000, new ConfigurationIa(LimiteContexte: 128000).ContexteBorne);
    }

    [Fact]
    public async Task ClientOllamaQwen_envoie_think_false_et_num_ctx_borne_et_nettoie_balises_think()
    {
        var handler = new HandlerHttpCapture((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """{"message":{"role":"assistant","content":"<think>reflexion interne</think>Bonjour, voici l'analyse."},"prompt_eval_count":120,"eval_count":18}""",
                Encoding.UTF8, "application/json")
        });
        var client = new ClientOllamaQwen(new HttpClient(handler));
        var cfg = new ConfigurationIa(Mode: ModeFournisseurIa.Local, ThinkingActif: false, LimiteContexte: 60000);

        var rep = await client.GenererAsync(new RequeteIa(
            "Système", Array.Empty<MessageIa>(), "Résume le mois", cfg));

        Assert.Equal("Bonjour, voici l'analyse.", rep.Texte);
        Assert.Equal(FournisseurIaActif.LocalQwen, rep.Fournisseur);
        Assert.Equal(120, rep.TokensEntreeEstimes);
        Assert.Equal(18, rep.TokensSortieEstimes);

        var appel = Assert.Single(handler.Appels);
        using var doc = JsonDocument.Parse(appel.Corps!);
        Assert.False(doc.RootElement.GetProperty("think").GetBoolean());
        Assert.Equal(40000, doc.RootElement.GetProperty("options").GetProperty("num_ctx").GetInt32());
        Assert.Equal("qwen3.5:2b-q4_K_M", doc.RootElement.GetProperty("model").GetString());
    }

    [Fact]
    public async Task ClientGemini_envoie_thinkingBudget_zero_et_parse_reponse()
    {
        var handler = new HandlerHttpCapture((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """{"candidates":[{"content":{"parts":[{"text":"Réponse Gemini directe."}]}}],"usageMetadata":{"promptTokenCount":95,"candidatesTokenCount":12}}""",
                Encoding.UTF8, "application/json")
        });
        var client = new ClientGemini(new HttpClient(handler));
        var cfg = new ConfigurationIa(Mode: ModeFournisseurIa.Gemini, CleApiGemini: "secret-key", ThinkingActif: false);

        var rep = await client.GenererAsync(new RequeteIa(
            "Système", Array.Empty<MessageIa>(), "Question", cfg));

        Assert.Equal("Réponse Gemini directe.", rep.Texte);
        Assert.Equal(FournisseurIaActif.Gemini, rep.Fournisseur);
        Assert.Equal(95, rep.TokensEntreeEstimes);
        Assert.Equal(12, rep.TokensSortieEstimes);

        var appel = Assert.Single(handler.Appels);
        Assert.Equal("secret-key", appel.Requete.Headers.GetValues("x-goog-api-key").Single());
        using var doc = JsonDocument.Parse(appel.Corps!);
        Assert.Equal(0, doc.RootElement.GetProperty("generationConfig").GetProperty("thinkingConfig").GetProperty("thinkingBudget").GetInt32());
    }
}

public class RagEtCompactionTests
{
    [Fact]
    public void ServiceRag_selectionne_documents_pertinents_application_et_metier_dans_le_budget()
    {
        var rag = new ServiceRag();
        var docsMetier = new[]
        {
            new DocumentRag("metier-ca", "Finances", "Chiffre d'affaires 30j", "CA encaissé 450 000 XAF sur 32 commandes.", new[] { "ca", "finances", "encaisse" }),
            new DocumentRag("metier-clients", "Clients", "Clients fidèles", "Mme Aïcha : 12 commandes.", new[] { "client", "fidelite" })
        };

        var resQr = rag.RechercherContexte("Comment confirmer une livraison avec le QR code ?", docsMetier, topK: 4, budgetTokens: 1500);
        Assert.Contains(resQr.ExtraitsSelectionnes, d => d.Id == "app-livraisons-qr");
        Assert.True(resQr.TokensEstimes <= 1500);

        var resCa = rag.RechercherContexte("Quel est le chiffre d'affaires encaissé ?", docsMetier, topK: 4, budgetTokens: 1500);
        Assert.Contains(resCa.ExtraitsSelectionnes, d => d.Id == "metier-ca");
    }

    [Fact]
    public async Task StockageCompresse_roundtrip_gzip_et_compaction_progressive()
    {
        var fil = new FilConversationCompacte();
        for (var i = 0; i < 12; i++)
        {
            var role = i % 2 == 0 ? RoleMessageIa.Utilisateur : RoleMessageIa.Assistant;
            var texte = $"<think>bruit</think> Tour {i} : commande CMD-0000{i:D2} pour Mme Aïcha, total {1500 + i * 100} XAF.";
            fil.Messages.Add(StockageConversationCompressee.VersEssentiel(new MessageIa(role, texte, DateTimeOffset.UtcNow)));
        }

        Assert.DoesNotContain(fil.Messages, m => m.ContenuEssentiel.Contains("<think>"));

        var compresse = StockageConversationCompressee.Compresser(fil);
        var jsonBrut = JsonSerializer.SerializeToUtf8Bytes(fil);
        Assert.True(compresse.Length < jsonBrut.Length);

        var relu = StockageConversationCompressee.Decompresser(compresse);
        Assert.Equal(12, relu.Messages.Count);

        var compaction = new ServiceCompactionConversation();
        var aCompacte = await compaction.CompacterSiNecessaireAsync(relu, 25000);
        Assert.True(aCompacte);
        Assert.NotNull(relu.Resume);
        Assert.Equal(8, relu.Resume!.NbMessagesCompactes);
        Assert.Equal(4, relu.Messages.Count);
        Assert.Contains(relu.Resume.Entites, e => e.StartsWith("CMD-0000", StringComparison.OrdinalIgnoreCase));

        var fenetre = ServiceCompactionConversation.ConstruireFenetrePrompt(relu, maxTokensHistorique: 2000);
        Assert.Equal(RoleMessageIa.Systeme, fenetre[0].Role);
        Assert.Equal(5, fenetre.Count);
    }
}

public class ReglesLicenceTests
{
    private static StatutLicence Licence(
        string type,
        int? maxUsers,
        long usersActifs,
        int? maxMsgs,
        long msgsMois,
        int soldeSup,
        int ctxMax,
        bool enLigne,
        bool fiches,
        bool emails,
        bool payants) => new(
        1, 1, type, "VALIDE", DateOnly.FromDateTime(DateTime.Today), null,
        3, 1, maxUsers, usersActifs, maxMsgs, msgsMois, soldeSup, ctxMax,
        true, enLigne, fiches, emails, payants, 25m);

    [Fact]
    public void Free_limite_strictement_employes_et_options_ia()
    {
        var freePlein = Licence("FREE", 3, 3, 15, 15, 0, 25000, false, false, false, false);
        Assert.False(ReglesLicence.VerifierCreationEmploye(freePlein).Autorise);
        Assert.False(ReglesLicence.VerifierFournisseurIa(freePlein, enLigneGemini: true).Autorise);
        Assert.True(ReglesLicence.VerifierFournisseurIa(freePlein, enLigneGemini: false).Autorise);
        Assert.False(ReglesLicence.VerifierMessageIa(freePlein, enLigneGemini: false).Autorise);
        Assert.False(ReglesLicence.VerifierFiches(freePlein).Autorise);
        Assert.False(ReglesLicence.VerifierEmailsProgrammes(freePlein).Autorise);
        Assert.Equal(25000, ReglesLicence.ClamperContexte(40000, freePlein));

        var freeDispo = freePlein with { NbUtilisateursActifs = 2, MessagesUtilisesMois = 4 };
        Assert.True(ReglesLicence.VerifierCreationEmploye(freeDispo).Autorise);
        Assert.True(ReglesLicence.VerifierMessageIa(freeDispo, enLigneGemini: false).Autorise);
    }

    [Fact]
    public void Max_restreint_employes_contexte_et_utilise_credits_payants_au_compte()
    {
        var maxSansCredit = Licence("MAX", 15, 10, 200, 200, 0, 32000, true, true, true, true);
        Assert.True(ReglesLicence.VerifierCreationEmploye(maxSansCredit).Autorise);
        Assert.False(ReglesLicence.VerifierCreationEmploye(maxSansCredit with { NbUtilisateursActifs = 15 }).Autorise);
        Assert.False(ReglesLicence.VerifierMessageIa(maxSansCredit, enLigneGemini: true).Autorise);
        Assert.Equal(32000, ReglesLicence.ClamperContexte(40000, maxSansCredit));

        var maxAvecCredit = maxSansCredit with { SoldeMessagesSup = 50 };
        var verif = ReglesLicence.VerifierMessageIa(maxAvecCredit, enLigneGemini: true);
        Assert.True(verif.Autorise);
        Assert.True(verif.UtiliseCreditPayant);
        Assert.True(ReglesLicence.VerifierFiches(maxAvecCredit).Autorise);
        Assert.True(ReglesLicence.VerifierEmailsProgrammes(maxAvecCredit).Autorise);
    }

    [Fact]
    public void Premium_autorise_tout_sans_restriction()
    {
        var premium = Licence("PREMIUM", null, 80, null, 5000, 0, 40000, true, true, true, false);
        Assert.True(ReglesLicence.VerifierCreationEmploye(premium).Autorise);
        Assert.True(ReglesLicence.VerifierMessageIa(premium, enLigneGemini: true).Autorise);
        Assert.True(ReglesLicence.VerifierMessageIa(premium, enLigneGemini: false).Autorise);
        Assert.True(ReglesLicence.VerifierFiches(premium).Autorise);
        Assert.True(ReglesLicence.VerifierEmailsProgrammes(premium).Autorise);
        Assert.Equal(40000, ReglesLicence.ClamperContexte(40000, premium));
    }

    [Fact]
    public void ConstructeurMessages_supporte_emails_programmes_assistant()
    {
        var constructeur = new ConstructeurMessages(new FauxQr());
        var msg = constructeur.Construire(new EmailSortant(
            10, 1, TypesEmail.MessageAssistant, "client@test.cm", "Mme Aïcha",
            """{"agence":"Cleanexpress","objet":"Rappel retrait","message":"Votre costume est prêt."}""", 0));

        Assert.Equal("[Cleanexpress] Rappel retrait", msg.Objet);
        Assert.Contains("Votre costume est prêt.", msg.CorpsTexte);
        Assert.Contains("Cleanexpress", msg.CorpsHtml);
    }
}

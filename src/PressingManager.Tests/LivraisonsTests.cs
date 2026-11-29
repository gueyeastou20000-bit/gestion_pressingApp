using PressingManager.Core.Livraisons;
using Xunit;

namespace PressingManager.Tests;

internal sealed class FauxDepotLivraison : ILivraisonRepository
{
    public string ResultatConfirmer { get; set; } = "OK";
    public string? CodeAssigner { get; set; }
    public List<(long id, string? code, string nom, bool auto, string? motif)> Confirmations { get; } = new();
    public List<(long commande, long zone, string adresse)> Demandes { get; } = new();

    public Task<IReadOnlyList<LivraisonLigne>> ListerAsync(long e, string? s, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<LivraisonLigne>>(Array.Empty<LivraisonLigne>());
    public Task<IReadOnlyList<CommandeLivrable>> CommandesLivrablesAsync(long e, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<CommandeLivrable>>(Array.Empty<CommandeLivrable>());
    public Task<IReadOnlyList<ZoneChoix>> ZonesAsync(long e, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ZoneChoix>>(Array.Empty<ZoneChoix>());
    public Task<IReadOnlyList<LivreurChoix>> LivreursAsync(long e, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<LivreurChoix>>(Array.Empty<LivreurChoix>());
    public Task<long> DemanderAsync(long c, long z, string a, CancellationToken ct = default) { Demandes.Add((c, z, a)); return Task.FromResult(7L); }
    public Task<string?> AssignerAsync(long l, long v, CancellationToken ct = default) => Task.FromResult(CodeAssigner);
    public Task<string> ConfirmerAsync(long id, string? code, byte[]? signature, string nom, bool auto, string? motif, CancellationToken ct = default)
    {
        Confirmations.Add((id, code, nom, auto, motif));
        return Task.FromResult(ResultatConfirmer);
    }
    public Task AnnulerAsync(long id, string motif, CancellationToken ct = default) => Task.CompletedTask;
}

public class ServiceLivraisonsTests
{
    private static ServiceLivraisons Service(FauxDepotLivraison depot, DroitsLivraison? droits = null) =>
        new(depot, droits ?? DroitsLivraison.Tous);

    [Fact]
    public async Task Une_confirmation_valide_est_transmise_a_la_base_sans_espaces()
    {
        var depot = new FauxDepotLivraison();
        var r = await Service(depot).ConfirmerAsync(1, " 123274 ", "  Mme Aïcha ", false, null);
        Assert.True(r.Succes);
        var c = Assert.Single(depot.Confirmations);
        Assert.Equal("123274", c.code);
        Assert.Equal("Mme Aïcha", c.nom);
        Assert.False(c.auto);
    }

    [Fact]
    public async Task Les_saisies_invalides_sont_refusees_avant_la_base()
    {
        var depot = new FauxDepotLivraison();
        var s = Service(depot);
        Assert.Equal("RECEPTIONNAIRE_REQUIS", (await s.ConfirmerAsync(1, "123456", "  ", false, null)).Code);
        Assert.Equal("CODE_FORMAT", (await s.ConfirmerAsync(1, "12345", "Mme A", false, null)).Code);
        Assert.Equal("CODE_FORMAT", (await s.ConfirmerAsync(1, null, "Mme A", false, null)).Code);
        Assert.Empty(depot.Confirmations);
    }

    [Fact]
    public async Task La_remise_avec_solde_exige_le_droit_et_un_motif()
    {
        var depot = new FauxDepotLivraison();
        var sansDroit = Service(depot, new DroitsLivraison(true, true, true, false));
        Assert.Equal("DROIT_MANQUANT", (await sansDroit.ConfirmerAsync(1, "123456", "Mme A", true, "ok")).Code);

        var s = Service(depot);
        Assert.Equal("MOTIF_REQUIS", (await s.ConfirmerAsync(1, "123456", "Mme A", true, "  ")).Code);
        Assert.Empty(depot.Confirmations);

        var r = await s.ConfirmerAsync(1, "123456", "Mme A", true, " Client de confiance ");
        Assert.True(r.Succes);
        Assert.Equal("Client de confiance", Assert.Single(depot.Confirmations).motif);
    }

    [Fact]
    public async Task Le_motif_n_est_pas_envoye_quand_la_remise_avec_solde_n_est_pas_demandee()
    {
        var depot = new FauxDepotLivraison();
        await Service(depot).ConfirmerAsync(1, "123456", "Mme A", false, "ignoré");
        Assert.Null(Assert.Single(depot.Confirmations).motif);
    }

    [Fact]
    public async Task Un_solde_impaye_propose_l_autorisation_seulement_a_qui_en_a_le_droit()
    {
        var depot = new FauxDepotLivraison { ResultatConfirmer = "SOLDE_NON_REGLE" };
        var avec = await Service(depot).ConfirmerAsync(1, "123456", "Mme A", false, null);
        Assert.False(avec.Succes);
        Assert.True(avec.SoldeAutorisable);
        Assert.Contains("solde", avec.Message);

        var sans = await Service(depot, new DroitsLivraison(true, true, true, false)).ConfirmerAsync(1, "123456", "Mme A", false, null);
        Assert.False(sans.SoldeAutorisable);
    }

    [Fact]
    public async Task Sans_le_droit_de_confirmer_rien_n_est_envoye()
    {
        var depot = new FauxDepotLivraison();
        var r = await Service(depot, DroitsLivraison.Aucun).ConfirmerAsync(1, "123456", "Mme A", false, null);
        Assert.Equal("DROIT_MANQUANT", r.Code);
        Assert.Empty(depot.Confirmations);
    }

    [Fact]
    public void Tous_les_resultats_de_la_base_ont_un_message_en_francais()
    {
        foreach (var code in new[] { "OK", "INTROUVABLE", "DEJA_LIVREE", "NON_CONFIRMABLE", "EXPIREE", "BLOQUEE", "CODE_INCORRECT",
                                     "RECEPTIONNAIRE_REQUIS", "PREUVE_REQUISE", "COMMANDE_NON_PRETE", "SOLDE_NON_REGLE" })
            Assert.False(ServiceLivraisons.Message(code).StartsWith("Résultat inattendu"));
        Assert.Contains("inattendu", ServiceLivraisons.Message("AUTRE"));
    }

    [Fact]
    public void Le_scan_est_lu_et_les_contenus_etrangers_sont_refuses()
    {
        var ok = ServiceLivraisons.AnalyserScan("PMLIV|12|123274\r\n");
        Assert.True(ok.HasValue);
        Assert.Equal(12L, ok!.Value.LivraisonId);
        Assert.Equal("123274", ok.Value.Code);
        Assert.False(ServiceLivraisons.AnalyserScan("https://exemple.com").HasValue);
        Assert.False(ServiceLivraisons.AnalyserScan("").HasValue);
    }

    [Fact]
    public async Task L_assignation_renvoie_le_code_seulement_quand_l_agence_doit_le_donner()
    {
        var depot = new FauxDepotLivraison { CodeAssigner = null };
        var parMail = await Service(depot).AssignerAsync(1, 1);
        Assert.Null(parMail.CodeAAgence);

        depot.CodeAssigner = "654321";
        var parTel = await Service(depot).AssignerAsync(1, 1);
        Assert.Equal("654321", parTel.CodeAAgence);
        Assert.Contains("654321", parTel.Message);
    }

    [Fact]
    public async Task La_demande_exige_le_droit_et_une_adresse()
    {
        var depot = new FauxDepotLivraison();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Service(depot, DroitsLivraison.Aucun).DemanderAsync(1, 1, "Akwa"));
        await Assert.ThrowsAsync<ArgumentException>(() => Service(depot).DemanderAsync(1, 1, "   "));
        var id = await Service(depot).DemanderAsync(5, 2, "  Akwa, rue des Palmiers ");
        Assert.Equal(7L, id);
        Assert.Equal("Akwa, rue des Palmiers", Assert.Single(depot.Demandes).adresse);
    }

    [Fact]
    public void Les_statuts_ont_un_libelle_lisible()
    {
        Assert.Equal("À assigner", StatutsLivraison.Libelle(StatutsLivraison.Demandee));
        Assert.Equal("En cours", StatutsLivraison.Libelle(StatutsLivraison.Assignee));
        Assert.Equal("Livrée", StatutsLivraison.Libelle(StatutsLivraison.Livree));
        Assert.Equal("INCONNU", StatutsLivraison.Libelle("INCONNU"));
    }
}

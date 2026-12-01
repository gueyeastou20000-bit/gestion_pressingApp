using System.Text.Json;
using System.Text.Json.Serialization;
using Npgsql;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Data;

namespace PressingManager.Infrastructure.Commandes;

/// <summary>
/// Une ligne saisie au comptoir. Aucun prix : la base lit le tarif en vigueur (EF-45, §4.6.2).
/// Quantité entière pour les pièces, décimale pour les articles au m² ou au kg.
/// </summary>
public sealed record LigneSaisie(
    [property: JsonPropertyName("article_id")] long ArticleId,
    [property: JsonPropertyName("prestation_id")] long PrestationId,
    [property: JsonPropertyName("quantite")] decimal Quantite,
    [property: JsonPropertyName("instructions")] string? Instructions = null,
    [property: JsonPropertyName("supplements")] IReadOnlyList<long>? Supplements = null);

public sealed record CommandeResume(long Id, string Numero, string Agence, long ClientId, string Client, string Telephone,
    string Statut, DateTimeOffset DateDepot, DateTimeOffset? DateRetraitPrevue, decimal MontantTotal, decimal NetPaye,
    decimal SoldeRestant, string Devise, bool EnRetard)
{
    /// <summary>Libellé du statut pour l'écran (§4.6.3).</summary>
    public string StatutLibelle => CommandeDepot.LibelleStatut(Statut);
    public string LibellePaiement => $"{Numero} · {Client} · reste {SoldeRestant:N0} {Devise}";
}

public sealed record CommandeDetail(long Id, string Numero, long AgenceId, long ClientId, string Statut, string ModeRemise,
    DateTimeOffset DateDepot, DateTimeOffset? DateRetraitPrevue, decimal SousTotal, decimal RemiseExceptionnelle,
    decimal RemiseFidelite, decimal MontantRemise, decimal MontantTaxe, decimal MontantTotal, decimal NetPaye,
    decimal SoldeRestant, string Devise, string? RemiseMotif, string? Observations);

public sealed record LigneCommande(long Id, string Etiquette, string Article, string Prestation, decimal Quantite,
    decimal PrixUnitaire, decimal MontantSupplements, decimal TotalLigne, string? Supplements, string? Instructions);

public sealed record ChangementStatut(DateTimeOffset DateHeure, string? Ancien, string Nouveau, string? Utilisateur, string? Commentaire);

/// <summary>
/// Commandes (CDC §4.6). La base calcule les montants, numérote, contrôle les droits et les transitions de statut.
/// Une remise refusée faute de paiement complet lève OperationRefuseeException avec EstSoldeNonRegle = vrai.
/// </summary>
public sealed class CommandeDepot : DepotBase
{
    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public CommandeDepot(NpgsqlDataSource source, Func<ContexteSession?> contexte) : base(source, contexte) { }

    public static string LibelleStatut(string statut) => statut switch
    {
        "EN_ATTENTE" => "En attente",
        "EN_TRAITEMENT" => "En traitement",
        "TERMINEE" => "Prête à être récupérée",
        "LIVREE" => "Livrée au client",
        "ANNULEE" => "Annulée",
        "ABANDONNEE" => "Non réclamée",
        _ => statut
    };

    // ------------------------------------------------------------------ Création et modification

    /// <summary>
    /// Crée la commande dans l'agence de travail. dateRetrait nulle = proposée par la base
    /// d'après le plus long délai des prestations (EF-51). Renvoie l'identifiant.
    /// </summary>
    public async Task<long> CreerAsync(long clientId, IReadOnlyList<LigneSaisie> lignes, DateTimeOffset? dateRetrait = null,
        bool livraison = false, string? observations = null, CancellationToken ct = default) =>
        await ValeurAsync<long>(
            "SELECT commande_creer(@c::bigint, @l::jsonb, @r::timestamptz, @m::text, @o::text)", ct,
            ("c", clientId), ("l", JsonSerializer.Serialize(lignes, Json)), ("r", dateRetrait),
            ("m", livraison ? "LIVRAISON" : "AGENCE"), ("o", observations));

    /// <summary>Remplace toutes les lignes : seulement « en attente » et avant tout paiement (EF-53).</summary>
    public Task RemplacerLignesAsync(long commandeId, IReadOnlyList<LigneSaisie> lignes, CancellationToken ct = default) =>
        ExecuterAsync("SELECT commande_remplacer_lignes(@c::bigint, @l::jsonb)", ct,
            ("c", commandeId), ("l", JsonSerializer.Serialize(lignes, Json)));

    /// <summary>Remise exceptionnelle (permission REMISE_EXCEPTIONNELLE, motif obligatoire). pourcentage = faux : montant.</summary>
    public Task AppliquerRemiseAsync(long commandeId, decimal valeur, bool pourcentage, string motif, CancellationToken ct = default) =>
        ExecuterAsync("SELECT commande_appliquer_remise(@c::bigint, @t::text, @v::numeric, @m::text)", ct,
            ("c", commandeId), ("t", pourcentage ? "POURCENT" : "MONTANT"), ("v", valeur), ("m", motif));

    public Task RetirerRemiseAsync(long commandeId, CancellationToken ct = default) =>
        ExecuterAsync("SELECT commande_appliquer_remise(@c::bigint, NULL::text, NULL::numeric, NULL::text)", ct, ("c", commandeId));

    /// <summary>Utilise une récompense de fidélité du client. Renvoie le montant de la réduction.</summary>
    public async Task<decimal> AppliquerRecompenseAsync(long commandeId, long recompenseId, CancellationToken ct = default) =>
        await ValeurAsync<decimal>("SELECT commande_appliquer_recompense(@c::bigint, @r::bigint)", ct,
            ("c", commandeId), ("r", recompenseId));

    // ------------------------------------------------------------------ Statuts

    /// <summary>Atelier : passe en traitement, puis terminée (permission PRODUCTION_METTRE_A_JOUR).</summary>
    public Task MettreEnTraitementAsync(long commandeId, string? commentaire = null, CancellationToken ct = default) =>
        ExecuterAsync("SELECT commande_avancer(@c::bigint, 'EN_TRAITEMENT', @m::text)", ct, ("c", commandeId), ("m", commentaire));

    public Task MarquerPreteAsync(long commandeId, string? commentaire = null, CancellationToken ct = default) =>
        ExecuterAsync("SELECT commande_avancer(@c::bigint, 'TERMINEE', @m::text)", ct, ("c", commandeId), ("m", commentaire));

    /// <summary>
    /// Remise au client en agence (EF-57). Si la commande n'est pas soldée : refus, sauf autoriserSolde
    /// avec la permission COMMANDE_REMETTRE_AVEC_SOLDE et un motif.
    /// </summary>
    public Task RemettreAsync(long commandeId, bool autoriserSolde = false, string? motif = null, CancellationToken ct = default) =>
        ExecuterAsync("SELECT commande_remettre(@c::bigint, @a::boolean, @m::text)", ct,
            ("c", commandeId), ("a", autoriserSolde), ("m", motif));

    /// <summary>Annulation avec motif (EF-55). Si des paiements existent, il faut d'abord rembourser.</summary>
    public Task AnnulerAsync(long commandeId, string motif, CancellationToken ct = default) =>
        ExecuterAsync("SELECT commande_annuler(@c::bigint, @m::text)", ct, ("c", commandeId), ("m", motif));

    // ------------------------------------------------------------------ Consultation

    /// <summary>Recherche par numéro de commande, client ou téléphone, dans l'agence de travail.</summary>
    public Task<List<CommandeResume>> RechercherAsync(string? texte = null, string? statut = null, int limite = 50,
        CancellationToken ct = default) =>
        ListeAsync<CommandeResume>("SELECT * FROM commandes_rechercher(@t::text, @s::text, @l::integer)", r => new CommandeResume(
                r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetString(4), r.GetString(5), r.GetString(6),
                r.GetFieldValue<DateTimeOffset>(7), Date(r, "date_retrait_prevue"), r.GetDecimal(9), r.GetDecimal(10),
                r.GetDecimal(11), r.GetString(12), r.GetBoolean(13)),
            ct, ("t", texte), ("s", statut), ("l", limite));

    public async Task<CommandeDetail?> ObtenirAsync(long commandeId, CancellationToken ct = default)
    {
        var liste = await ListeAsync<CommandeDetail>(
            "SELECT k.id, k.numero, k.agence_id, k.client_id, k.statut, k.mode_remise, k.date_depot, k.date_retrait_prevue, " +
            "k.sous_total, k.remise_exceptionnelle, k.remise_fidelite, k.montant_remise, k.montant_taxe, k.montant_total, " +
            "s.net_paye, s.solde_restant, k.devise_code, k.remise_motif, k.observations " +
            "FROM commande k JOIN v_commande_solde s ON s.commande_id = k.id WHERE k.id = @c::bigint " +
            "AND (app_agence() IS NULL OR k.agence_id = app_agence())",
            r => new CommandeDetail(r.GetInt64(0), r.GetString(1), r.GetInt64(2), r.GetInt64(3), r.GetString(4), r.GetString(5),
                r.GetFieldValue<DateTimeOffset>(6), Date(r, "date_retrait_prevue"), r.GetDecimal(8), r.GetDecimal(9),
                r.GetDecimal(10), r.GetDecimal(11), r.GetDecimal(12), r.GetDecimal(13), r.GetDecimal(14), r.GetDecimal(15),
                r.GetString(16), Texte(r, "remise_motif"), Texte(r, "observations")),
            ct, ("c", commandeId));
        return liste.FirstOrDefault();
    }

    public Task<List<LigneCommande>> LignesAsync(long commandeId, CancellationToken ct = default) =>
        ListeAsync<LigneCommande>("SELECT * FROM commande_lignes(@c::bigint)", r => new LigneCommande(
                r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetDecimal(4), r.GetDecimal(5), r.GetDecimal(6),
                r.GetDecimal(7), Texte(r, "supplements"), Texte(r, "instructions")),
            ct, ("c", commandeId));

    public Task<List<ChangementStatut>> HistoriqueStatutsAsync(long commandeId, CancellationToken ct = default) =>
        ListeAsync<ChangementStatut>("SELECT * FROM commande_historique_statuts(@c::bigint)", r => new ChangementStatut(
                r.GetFieldValue<DateTimeOffset>(0), Texte(r, "ancien_statut"), r.GetString(2), Texte(r, "utilisateur"), Texte(r, "commentaire")),
            ct, ("c", commandeId));
}

using Npgsql;
using PressingManager.Core.Livraisons;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Data;

namespace PressingManager.Infrastructure.Livraisons;

public sealed class PostgresLivraisonRepository : DepotBase, ILivraisonRepository
{
    public PostgresLivraisonRepository(NpgsqlDataSource source, Func<ContexteSession?> contexte)
        : base(source, contexte) { }

    public async Task<IReadOnlyList<LivraisonLigne>> ListerAsync(string? statut, CancellationToken ct = default) =>
        await ListeAsync(@"
            SELECT l.id, c.numero, trim(concat_ws(' ', cl.prenom, cl.nom)) AS client_nom, z.nom AS zone_nom,
                   l.adresse, lv.nom AS livreur_nom, l.statut, l.prix, l.devise_code, l.tentatives,
                   COALESCE(l.livree_le, l.assignee_le, l.cree_le) AS date_reference,
                   l.nom_receptionnaire, l.mode_confirmation, l.motif_remise_solde,
                   COALESCE(v.solde_restant, 0) AS solde_restant
              FROM livraison l
              JOIN commande c ON c.id = l.commande_id
              LEFT JOIN client cl ON cl.id = c.client_id
              JOIN zone_livraison z ON z.id = l.zone_id
              LEFT JOIN livreur lv ON lv.id = l.livreur_id
              LEFT JOIN v_commande_solde v ON v.numero = c.numero
             WHERE (@statut::text IS NULL OR l.statut = @statut)
               AND (app_agence() IS NULL OR l.agence_id = app_agence())
             ORDER BY l.id DESC LIMIT 500",
            LireLivraison, ct, ("statut", statut));

    public async Task<IReadOnlyList<CommandeLivrable>> CommandesLivrablesAsync(CancellationToken ct = default) =>
        await ListeAsync(@"
            SELECT c.id, c.numero, trim(concat_ws(' ', cl.prenom, cl.nom)) AS client_nom, c.statut, c.devise_code,
                   COALESCE(v.solde_restant, 0), cl.adresse
              FROM commande c
              LEFT JOIN client cl ON cl.id = c.client_id
              LEFT JOIN v_commande_solde v ON v.numero = c.numero
             WHERE (app_agence() IS NULL OR c.agence_id = app_agence())
               AND c.statut = 'TERMINEE'
               AND NOT EXISTS (SELECT 1 FROM livraison l
                                 WHERE l.commande_id = c.id AND l.statut IN ('DEMANDEE', 'ASSIGNEE', 'LIVREE'))
             ORDER BY c.id DESC LIMIT 200",
            r => new CommandeLivrable(r.GetInt64(0), r.GetString(1), Texte(r, "client_nom") ?? "",
                r.GetString(3), r.GetString(4), Convert.ToDecimal(r.GetValue(5)), Texte(r, "adresse")), ct);

    public async Task<IReadOnlyList<ZoneChoix>> ZonesAsync(CancellationToken ct = default) =>
        await ListeAsync(@"
            SELECT z.id, z.nom, t.prix, t.devise_code
              FROM zone_livraison z
              LEFT JOIN LATERAL tarif_livraison_courant(z.id, current_date) t ON true
             WHERE z.actif
             ORDER BY z.nom",
            r => new ZoneChoix(r.GetInt64(0), r.GetString(1),
                r.IsDBNull(2) ? null : r.GetDecimal(2), Texte(r, "devise_code")), ct);

    public async Task<IReadOnlyList<LivreurChoix>> LivreursAsync(CancellationToken ct = default) =>
        await ListeAsync("SELECT lv.id, lv.nom, lv.email FROM livreur lv WHERE lv.actif " +
            "AND (app_agence() IS NULL OR EXISTS (SELECT 1 FROM livreur_agence la WHERE la.livreur_id=lv.id AND la.agence_id=app_agence())) " +
            "ORDER BY lv.nom",
            r => new LivreurChoix(r.GetInt64(0), r.GetString(1), r.GetString(2)), ct);

    public async Task<IReadOnlyList<LivraisonTournee>> TourneeDuJourAsync(CancellationToken ct = default) =>
        await ListeAsync(
            "SELECT livraison_id, numero_commande, client, adresse, quartier, point_repere, " +
            "telephone_contact, indications, creneau, statut_cdc, solde_restant " +
            "FROM livraisons_du_jour_livreur(app_utilisateur(), current_date)",
            r => new LivraisonTournee(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3),
                Texte(r, "quartier"), Texte(r, "point_repere"), Texte(r, "telephone_contact"),
                Texte(r, "indications"), Texte(r, "creneau"), r.GetString(9), Convert.ToDecimal(r.GetValue(10))), ct);

    public async Task<IReadOnlyList<LivraisonHistorique>> HistoriqueLivreurAsync(CancellationToken ct = default) =>
        await ListeAsync(@"
            SELECT h.livraison_id, c.numero, trim(concat_ws(' ', cl.prenom, cl.nom)) AS client_nom, h.evenement,
                   h.statut_ancien, h.statut_nouveau, h.commentaire, h.cree_le
              FROM livraison_historique h
              JOIN livraison l ON l.id = h.livraison_id
              JOIN livreur lv ON lv.id = l.livreur_id AND lv.utilisateur_id = app_utilisateur()
              JOIN commande c ON c.id = l.commande_id
              LEFT JOIN client cl ON cl.id = c.client_id
             WHERE (app_agence() IS NULL OR l.agence_id = app_agence())
             ORDER BY h.cree_le DESC, h.id DESC LIMIT 500",
            r => new LivraisonHistorique(r.GetInt64(0), r.GetString(1), Texte(r, "client_nom") ?? "",
                r.GetString(3), Texte(r, "statut_ancien"), r.GetString(5), Texte(r, "commentaire"),
                r.GetFieldValue<DateTimeOffset>(7)), ct);

    // ValeurAsync<long> retourne Task<long> (pas Task<long?>) : pas de ?? ici.
    public Task<long> DemanderAsync(long commandeId, long zoneId, string adresse, CancellationToken ct = default) =>
        ValeurAsync<long>("SELECT demander_livraison(@commande::bigint, @zone::bigint, @adresse::text)", ct,
            ("commande", commandeId), ("zone", zoneId), ("adresse", adresse));

    public Task<string?> AssignerAsync(long livraisonId, long livreurId, CancellationToken ct = default) =>
        ValeurAsync<string>("SELECT assigner_livreur(@livraison::bigint, @livreur::bigint)", ct,
            ("livraison", livraisonId), ("livreur", livreurId));

    public async Task<string> ConfirmerAsync(long livraisonId, string? code, byte[]? signature, string receptionnaire,
        bool autoriserSolde, string? motif, CancellationToken ct = default) =>
        await ValeurAsync<string>(
            "SELECT confirmer_livraison(@livraison::bigint, @code::text, @receptionnaire::text, @signature::bytea, @autoriser::boolean, @motif::text)",
            ct,
            ("livraison", livraisonId), ("code", code), ("receptionnaire", receptionnaire),
            ("signature", signature), ("autoriser", autoriserSolde), ("motif", motif)) ?? "";

    public async Task AnnulerAsync(long livraisonId, string motif, CancellationToken ct = default) =>
        _ = await ExecuterAsync("SELECT annuler_livraison(@livraison::bigint, @motif::text)", ct,
            ("livraison", livraisonId), ("motif", motif));

    private static LivraisonLigne LireLivraison(NpgsqlDataReader r) => new(
        r.GetInt64(r.GetOrdinal("id")), r.GetString(r.GetOrdinal("numero")), Texte(r, "client_nom") ?? "",
        r.GetString(r.GetOrdinal("zone_nom")), r.GetString(r.GetOrdinal("adresse")), Texte(r, "livreur_nom"),
        r.GetString(r.GetOrdinal("statut")), r.GetDecimal(r.GetOrdinal("prix")), r.GetString(r.GetOrdinal("devise_code")),
        Convert.ToInt32(r.GetValue(r.GetOrdinal("tentatives"))), r.GetFieldValue<DateTimeOffset>(r.GetOrdinal("date_reference")),
        Texte(r, "nom_receptionnaire"), Texte(r, "mode_confirmation"), Texte(r, "motif_remise_solde"),
        Convert.ToDecimal(r.GetValue(r.GetOrdinal("solde_restant"))));
}

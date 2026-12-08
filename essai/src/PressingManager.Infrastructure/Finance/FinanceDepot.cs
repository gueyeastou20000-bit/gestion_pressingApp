using Npgsql;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Data;

namespace PressingManager.Infrastructure.Finance;

public sealed record MoyenPaiement(long Id, string Libelle, bool Especes);
public sealed record SessionCaisseInfo(long Id, decimal FondInitial, DateTimeOffset OuverteLe, decimal SoldeTheorique);
public sealed record SessionCaisseResume(long Id, string Statut, string Devise, decimal FondInitial,
    DateTimeOffset OuverteLe, DateTimeOffset? ClotureeLe, decimal SoldeTheorique, decimal? MontantCompte, decimal? Ecart);
public sealed record PaiementResume(long Id, long CommandeId, string NumeroCommande, string Client, string Type,
    decimal Montant, string Devise, string Moyen, DateTimeOffset DatePaiement, string NumeroRecu, string? Reference)
{
    public string TypeLibelle => Type == "REMBOURSEMENT" ? "Remboursement" : "Encaissement";
    public string ModeCaisseLibelle => Moyen == "Espèces" ? "Caisse (espèces)" : Moyen;
}
public sealed record EmailRecuPaiement(long Id, string Statut);

/// <summary>Encaissements, remboursements et mouvements de caisse sur le schéma partagé.</summary>
public sealed class FinanceDepot : DepotBase
{
    public FinanceDepot(NpgsqlDataSource source, Func<ContexteSession?> contexte) : base(source, contexte) { }

    public Task<List<MoyenPaiement>> MoyensPaiementAsync(CancellationToken ct = default) =>
        ListeAsync("SELECT id, libelle, est_especes FROM moyen_paiement WHERE actif ORDER BY ordre, libelle",
            r => new MoyenPaiement(r.GetInt64(0), r.GetString(1), r.GetBoolean(2)), ct);

    public Task<SessionCaisseInfo?> SessionOuverteAsync(CancellationToken ct = default) =>
        FirstAsync("SELECT id, fond_initial, ouverte_le, calculer_solde_theorique(id) AS solde " +
                   "FROM session_caisse WHERE statut = 'OUVERTE' AND agence_id = app_agence() " +
                   "ORDER BY ouverte_le DESC LIMIT 1",
            r => new SessionCaisseInfo(r.GetInt64(0), r.GetDecimal(1), r.GetFieldValue<DateTimeOffset>(2), r.GetDecimal(3)), ct);

    public Task<List<SessionCaisseResume>> HistoriqueCaissesAsync(CancellationToken ct = default) =>
        ListeAsync("SELECT session_id, statut, devise_code, fond_initial, ouverte_le, cloturee_le, solde_theorique, montant_compte, ecart " +
            "FROM v_session_caisse_resume WHERE agence_id = app_agence() ORDER BY ouverte_le DESC LIMIT 50",
            r => new SessionCaisseResume(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetDecimal(3),
                r.GetFieldValue<DateTimeOffset>(4), Date(r, "cloturee_le"), r.GetDecimal(6),
                r.IsDBNull(7) ? null : r.GetDecimal(7), r.IsDBNull(8) ? null : r.GetDecimal(8)), ct);

    public async Task<long> OuvrirCaisseAsync(decimal fondInitial, CancellationToken ct = default)
    {
        var session = Session ?? throw new InvalidOperationException("Aucune session utilisateur active.");
        return await ValeurAsync<long>("INSERT INTO session_caisse (entreprise_id, agence_id, utilisateur_id, devise_code, fond_initial) " +
            "SELECT app_entreprise(), a.id, @u, COALESCE(NULLIF(a.devise_code, ''), e.devise_code, 'XAF'), @f " +
            "FROM agence a JOIN entreprise e ON e.id = a.entreprise_id WHERE a.id = app_agence() RETURNING id", ct,
            ("u", session.UtilisateurId), ("f", fondInitial));
    }

    public Task EnregistrerMouvementAsync(long sessionId, bool entree, decimal montant, string motif, CancellationToken ct = default) =>
        entree
            ? ExecuterAsync("INSERT INTO mouvement_caisse (entreprise_id, agence_id, session_caisse_id, type_mouvement, montant, devise_code, motif, utilisateur_id) " +
                "SELECT app_entreprise(), a.id, @s, 'ENTREE', @m, COALESCE(NULLIF(a.devise_code, ''), e.devise_code, 'XAF'), @r, @u " +
                "FROM agence a JOIN entreprise e ON e.id = a.entreprise_id WHERE a.id = app_agence()", ct,
                ("s", sessionId), ("m", montant), ("r", motif), ("u", Session?.UtilisateurId))
            : ExecuterAsync("INSERT INTO depense (entreprise_id, agence_id, session_caisse_id, motif, montant, devise_code, utilisateur_id) " +
                "SELECT app_entreprise(), a.id, @s, @r, @m, COALESCE(NULLIF(a.devise_code, ''), e.devise_code, 'XAF'), @u " +
                "FROM agence a JOIN entreprise e ON e.id = a.entreprise_id WHERE a.id = app_agence()", ct,
                ("s", sessionId), ("r", motif), ("m", montant), ("u", Session?.UtilisateurId));

    public async Task<decimal> CloturerCaisseAsync(long sessionId, decimal montantCompte, string? observations, CancellationToken ct = default) =>
        await ValeurAsync<decimal>("SELECT cloturer_session_caisse(@s, @m, @u, @o)", ct,
            ("s", sessionId), ("m", montantCompte), ("u", Session?.UtilisateurId), ("o", observations));

    public async Task<long> EnregistrerPaiementAsync(long commandeId, decimal montant, long moyenId,
        long? sessionCaisseId, string? reference, string? emailFacture = null, CancellationToken ct = default) =>
        await ValeurAsync<long>("INSERT INTO paiement (entreprise_id, agence_id, commande_id, type_operation, montant, devise_code, " +
            "moyen_paiement_id, reference_externe, utilisateur_id, session_caisse_id, email_facture) " +
            "SELECT app_entreprise(), c.agence_id, c.id, 'PAIEMENT', @m, c.devise_code, @mp, @r, app_utilisateur(), @s, @email " +
            "FROM commande c WHERE c.id = @c RETURNING id", ct,
            ("c", commandeId), ("m", montant), ("mp", moyenId), ("r", reference), ("s", sessionCaisseId),
            ("email", string.IsNullOrWhiteSpace(emailFacture) ? null : emailFacture.Trim()));

    /// <summary>Retrouve l’e-mail PDF créé par le déclencheur SQL pour cette transaction.</summary>
    public async Task<EmailRecuPaiement?> EmailRecuPaiementAsync(long paiementId, CancellationToken ct = default)
    {
        var emails = await ListeAsync(
            "SELECT e.id, e.statut FROM paiement p " +
            "JOIN email_sortant e ON e.commande_id = p.commande_id " +
            "AND e.type_email = CASE WHEN p.type_operation = 'REMBOURSEMENT' THEN 'REMBOURSEMENT' ELSE 'PAIEMENT_RECU' END " +
            "AND e.donnees->>'numero_recu' = p.numero_recu " +
            "WHERE p.id = @p ORDER BY e.id DESC LIMIT 1",
            r => new EmailRecuPaiement(r.GetInt64(0), r.GetString(1)), ct, ("p", paiementId));
        return emails.FirstOrDefault();
    }

    public async Task<long> RembourserAsync(long paiementOrigineId, decimal montant, string motif, long? sessionCaisseId, CancellationToken ct = default) =>
        await ValeurAsync<long>("INSERT INTO paiement (entreprise_id, agence_id, commande_id, type_operation, montant, devise_code, " +
            "moyen_paiement_id, numero_recu, utilisateur_id, session_caisse_id, paiement_origine_id, motif) " +
            "SELECT p.entreprise_id, p.agence_id, p.commande_id, 'REMBOURSEMENT', @m, p.devise_code, p.moyen_paiement_id, " +
            "NULL, app_utilisateur(), CASE WHEN mp.est_especes THEN @s ELSE NULL END, p.id, @r " +
            "FROM paiement p JOIN moyen_paiement mp ON mp.id=p.moyen_paiement_id WHERE p.id = @p RETURNING id", ct,
            ("p", paiementOrigineId), ("m", montant), ("r", motif), ("s", sessionCaisseId));

    public Task<List<PaiementResume>> PaiementsRecentsAsync(CancellationToken ct = default) =>
        ListeAsync("SELECT p.id, p.commande_id, c.numero, concat_ws(' ', cl.prenom, cl.nom), p.type_operation, " +
            "p.montant, p.devise_code, mp.libelle, p.date_paiement, p.numero_recu, p.reference_externe " +
            "FROM paiement p JOIN commande c ON c.id=p.commande_id JOIN client cl ON cl.id=c.client_id " +
            "JOIN moyen_paiement mp ON mp.id=p.moyen_paiement_id " +
            "WHERE (app_agence() IS NULL OR p.agence_id = app_agence()) ORDER BY p.date_paiement DESC LIMIT 500",
            r => new PaiementResume(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4),
                r.GetDecimal(5), r.GetString(6), r.GetString(7), r.GetFieldValue<DateTimeOffset>(8), r.GetString(9), Texte(r, "reference_externe")), ct);

    private async Task<T?> FirstAsync<T>(string sql, Func<NpgsqlDataReader, T> lire, CancellationToken ct)
    {
        var resultats = await ListeAsync(sql, lire, ct);
        return resultats.FirstOrDefault();
    }
}

using Npgsql;
using PressingManager.Core.IA;
using PressingManager.Core.Licences;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Data;

namespace PressingManager.Infrastructure.Licences;

public sealed record ConsommationIaResultat(
    bool Autorise,
    bool EstMessageSup,
    decimal CoutApplique,
    int? MessagesRestantsInclus,
    int SoldeMessagesSup);

public sealed record RechargeCreditsIa(
    long Id,
    int QuantiteMessages,
    decimal MontantPaye,
    string DeviseCode,
    string? Reference,
    DateTimeOffset CreeLe);

/// <summary>
/// Gestion des licences d'abonnement (FREE, MAX, PREMIUM), des quotas IA et des crédits
/// supplémentaires payés au compte (plan MAX).
/// </summary>
public sealed class LicenceDepot : DepotBase
{
    public LicenceDepot(NpgsqlDataSource source, Func<ContexteSession?> contexte) : base(source, contexte) { }

    public async Task<StatutLicence> LireStatutCourantAsync(CancellationToken ct = default)
    {
        var entrepriseId = Session?.EntrepriseId ?? 0;
        if (entrepriseId == 0)
            return StatutLicence.DefautEssai(0);

        try
        {
            var liste = await ListeAsync(
                "SELECT * FROM licence_statut_courant()",
                r => new StatutLicence(
                    r.IsDBNull(r.GetOrdinal("licence_id")) ? null : r.GetInt64(r.GetOrdinal("licence_id")),
                    r.GetInt64(r.GetOrdinal("entreprise_id")),
                    Texte(r, "type_licence") ?? "ESSAI",
                    Texte(r, "etat") ?? "VALIDE",
                    r.IsDBNull(r.GetOrdinal("date_debut")) ? null : r.GetFieldValue<DateOnly>(r.GetOrdinal("date_debut")),
                    r.IsDBNull(r.GetOrdinal("date_fin")) ? null : r.GetFieldValue<DateOnly>(r.GetOrdinal("date_fin")),
                    EntierInt(r, "nb_agences_max"),
                    Entier(r, "nb_agences_actives") ?? 0,
                    EntierInt(r, "nb_utilisateurs_max"),
                    Entier(r, "nb_utilisateurs_actifs") ?? 0,
                    EntierInt(r, "nb_messages_ia_max"),
                    Entier(r, "messages_utilises_mois") ?? 0,
                    EntierInt(r, "solde_messages_sup") ?? 0,
                    EntierInt(r, "contexte_ia_max") ?? 40000,
                    Booleen(r, "ia_locale_autorisee"),
                    Booleen(r, "ia_en_ligne_autorisee"),
                    Booleen(r, "ia_fiches_autorisees"),
                    Booleen(r, "ia_emails_programmes_autorises"),
                    Booleen(r, "messages_payants_autorises"),
                    r.IsDBNull(r.GetOrdinal("prix_message_sup")) ? 0m : r.GetDecimal(r.GetOrdinal("prix_message_sup"))),
                ct);
            return liste.FirstOrDefault() ?? StatutLicence.DefautEssai(entrepriseId);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedFunction)
        {
            // Compatibilité pré-migration 021 : lecture via v_licence_entreprise + comptes actifs.
            var liste = await ListeAsync(
                """
                SELECT v.licence_id, v.entreprise_id, v.type_licence, v.etat, v.date_debut, v.date_fin,
                       v.nb_agences_max,
                       (SELECT count(*) FROM agence a WHERE a.entreprise_id = v.entreprise_id AND a.actif) AS nb_agences_actives,
                       v.nb_utilisateurs_max,
                       (SELECT count(*) FROM utilisateur u WHERE u.entreprise_id = v.entreprise_id AND u.actif) AS nb_utilisateurs_actifs
                  FROM v_licence_entreprise v
                 WHERE v.entreprise_id = @e::bigint
                """,
                r => new StatutLicence(
                    r.IsDBNull(0) ? null : r.GetInt64(0),
                    r.GetInt64(1),
                    Texte(r, "type_licence") ?? "ESSAI",
                    Texte(r, "etat") ?? "VALIDE",
                    r.IsDBNull(4) ? null : r.GetFieldValue<DateOnly>(4),
                    r.IsDBNull(5) ? null : r.GetFieldValue<DateOnly>(5),
                    EntierInt(r, "nb_agences_max"),
                    Entier(r, "nb_agences_actives") ?? 0,
                    EntierInt(r, "nb_utilisateurs_max"),
                    Entier(r, "nb_utilisateurs_actifs") ?? 0,
                    null, 0, 0, 40000,
                    true, true, true, true, false, 0m),
                ct, ("e", entrepriseId));
            return liste.FirstOrDefault() ?? StatutLicence.DefautEssai(entrepriseId);
        }
    }

    public async Task<long> ChangerPlanAsync(PlanAbonnement plan, long? entrepriseId = null, int dureeJours = 365, CancellationToken ct = default)
    {
        var code = plan switch
        {
            PlanAbonnement.Free => "FREE",
            PlanAbonnement.Max => "MAX",
            PlanAbonnement.Premium => "PREMIUM",
            _ => throw new InvalidOperationException("Seuls les plans FREE, MAX et PREMIUM sont sélectionnables.")
        };

        return await ValeurAsync<long>(
            "SELECT licence_changer_plan(@t::text, @e::bigint, @d::integer)",
            ct, ("t", code), ("e", entrepriseId), ("d", dureeJours));
    }

    public Task<int> CrediterMessagesAsync(int quantite, decimal montant = 0, string? reference = null, CancellationToken ct = default) =>
        ValeurAsync<int>(
            "SELECT licence_crediter_messages(@q::integer, @m::numeric, @r::text)",
            ct, ("q", quantite), ("m", montant), ("r", reference));

    public async Task<ConsommationIaResultat> ConsommerMessageIaAsync(FournisseurIaActif fournisseur, int tokensEstimes, CancellationToken ct = default)
    {
        var code = fournisseur == FournisseurIaActif.Gemini ? "GEMINI" : "LOCAL_QWEN";
        try
        {
            var lignes = await ListeAsync(
                "SELECT * FROM ia_consommer_message(@f::text, @t::integer)",
                r => new ConsommationIaResultat(
                    Booleen(r, "autorise"),
                    Booleen(r, "est_message_sup"),
                    r.GetDecimal(r.GetOrdinal("cout_applique")),
                    EntierInt(r, "messages_restants_inclus"),
                    EntierInt(r, "solde_messages_sup") ?? 0),
                ct, ("f", code), ("t", tokensEstimes));
            return lignes.FirstOrDefault() ?? new ConsommationIaResultat(true, false, 0m, null, 0);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedFunction)
        {
            return new ConsommationIaResultat(true, false, 0m, null, 0);
        }
    }

    public async Task<List<RechargeCreditsIa>> ListerRechargesAsync(int limite = 25, CancellationToken ct = default)
    {
        try
        {
            return await ListeAsync(
                "SELECT id, quantite_messages, montant_paye, devise_code, reference, cree_le " +
                "FROM ia_credit_compte ORDER BY cree_le DESC LIMIT @l::integer",
                r => new RechargeCreditsIa(
                    r.GetInt64(0),
                    r.GetInt32(1),
                    r.GetDecimal(2),
                    r.GetString(3),
                    Texte(r, "reference"),
                    r.GetFieldValue<DateTimeOffset>(5)),
                ct, ("l", limite));
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            return new List<RechargeCreditsIa>();
        }
    }

    public async Task<long> ActiverCleLicenceAsync(string cle, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(cle))
            throw new InvalidOperationException("Saisissez une clé de licence.");

        return await ValeurAsync<long>(
            "SELECT licence_activer_cle(@c::text)", ct, ("c", cle.Trim()));
    }

    private static int? EntierInt(NpgsqlDataReader r, string col)
    {
        var i = r.GetOrdinal(col);
        return r.IsDBNull(i) ? null : Convert.ToInt32(r.GetValue(i));
    }
}

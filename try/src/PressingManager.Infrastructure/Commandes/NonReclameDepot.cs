using Npgsql;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Data;

namespace PressingManager.Infrastructure.Commandes;

/// <summary>Étapes du traitement des articles non réclamés.</summary>
public enum EtapeNonReclame
{
    /// <summary>Prête depuis plus de 15 jours après la date de retrait, client pas encore averti.</summary>
    AAvertir,
    /// <summary>Client averti : il a encore 30 jours pour venir.</summary>
    EnDelai,
    /// <summary>Délai écoulé : le gérant décide (vente, don ou destruction).</summary>
    ADecider
}

public enum ModeAvertissement { Email, Telephone, Sms, Courrier, EnPersonne }

public enum DecisionNonReclame { Vente, Don, Destruction }

public sealed record CommandeNonReclamee(long CommandeId, string Numero, string Agence, long ClientId, string Client,
    string Telephone, bool EmailPossible, DateTimeOffset DateRetraitPrevue, int JoursDepuisRetrait, decimal MontantTotal,
    decimal SoldeRestant, string Devise, EtapeNonReclame Etape, DateTimeOffset? AvertiLe, string? ModeAvertissement,
    DateOnly? DecisionPossibleLe);

public sealed record DecisionEnregistree(long CommandeId, string Numero, string Agence, string Client, string Decision,
    DateTimeOffset DecideLe, string? DecidePar, string Motif, decimal? MontantVente, string? Devise, string? Beneficiaire,
    decimal SoldeImpaye);

/// <summary>
/// Articles non réclamés : repérage, dernier avertissement, puis décision du gérant.
/// Délais réglables par entreprise ou agence dans la table parametre :
/// delai_dernier_avertissement_jours (15 par défaut) et non_reclame.delai_decision_jours (30 par défaut).
/// </summary>
public sealed class NonReclameDepot : DepotBase
{
    public NonReclameDepot(NpgsqlDataSource source, Func<ContexteSession?> contexte) : base(source, contexte) { }

    public Task<List<CommandeNonReclamee>> ListerAsync(EtapeNonReclame? etape = null, CancellationToken ct = default) =>
        ListeAsync<CommandeNonReclamee>("SELECT * FROM non_reclames_lister(@e::text)", r => new CommandeNonReclamee(
                r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetString(4), r.GetString(5), r.GetBoolean(6),
                r.GetFieldValue<DateTimeOffset>(7), r.GetInt32(8), r.GetDecimal(9), r.GetDecimal(10), r.GetString(11),
                VersEtape(r.GetString(12)), Date(r, "avertie_le"), Texte(r, "mode_avertissement"),
                r.IsDBNull(15) ? null : r.GetFieldValue<DateOnly>(15)),
            ct, ("e", etape is null ? null : VersCode(etape.Value)));

    /// <summary>
    /// Enregistre le dernier avertissement. Par e-mail : envoyé par la base si le client a une adresse et a consenti.
    /// Autres modes : le compte rendu (ce qui a été dit) est obligatoire.
    /// </summary>
    public Task AvertirAsync(long commandeId, ModeAvertissement mode, string? compteRendu = null, CancellationToken ct = default) =>
        ExecuterAsync("SELECT non_reclame_avertir(@c::bigint, @m::text, @o::text)", ct,
            ("c", commandeId), ("m", mode == ModeAvertissement.EnPersonne ? "EN_PERSONNE" : mode.ToString().ToUpperInvariant()),
            ("o", compteRendu));

    /// <summary>Décision du gérant (permission ARTICLE_NON_RECLAME_DECIDER). La commande devient « Non réclamée ».</summary>
    public Task DeciderAsync(long commandeId, DecisionNonReclame decision, string motif, decimal? montantVente = null,
        string? beneficiaire = null, CancellationToken ct = default) =>
        ExecuterAsync("SELECT non_reclame_decider(@c::bigint, @d::text, @m::text, @v::numeric, @b::text)", ct,
            ("c", commandeId), ("d", decision.ToString().ToUpperInvariant()), ("m", motif), ("v", montantVente), ("b", beneficiaire));

    /// <summary>Registre des ventes, dons et destructions sur une période (fin exclue).</summary>
    public Task<List<DecisionEnregistree>> DecisionsAsync(DateTimeOffset debut, DateTimeOffset fin, CancellationToken ct = default) =>
        ListeAsync<DecisionEnregistree>("SELECT * FROM non_reclames_decisions(@d::timestamptz, @f::timestamptz)",
            r => new DecisionEnregistree(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
                r.GetFieldValue<DateTimeOffset>(5), Texte(r, "decide_par"), r.GetString(7),
                r.IsDBNull(8) ? null : r.GetDecimal(8), Texte(r, "devise_code"), Texte(r, "beneficiaire"), r.GetDecimal(11)),
            ct, ("d", debut), ("f", fin));

    private static EtapeNonReclame VersEtape(string code) => code switch
    {
        "A_AVERTIR" => EtapeNonReclame.AAvertir,
        "EN_DELAI" => EtapeNonReclame.EnDelai,
        _ => EtapeNonReclame.ADecider
    };

    private static string VersCode(EtapeNonReclame etape) => etape switch
    {
        EtapeNonReclame.AAvertir => "A_AVERTIR",
        EtapeNonReclame.EnDelai => "EN_DELAI",
        _ => "A_DECIDER"
    };
}

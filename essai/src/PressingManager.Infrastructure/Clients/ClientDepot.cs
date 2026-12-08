using Npgsql;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Data;

namespace PressingManager.Infrastructure.Clients;

/// <summary>Résultat de recherche (EF-31).</summary>
public sealed record ClientTrouve(long Id, string Numero, string Nom, string? Prenom, string Telephone, string? Email,
    bool ConsentementEmail, long NbCommandes, DateTimeOffset? DerniereCommande, decimal SoldeDu, bool EstRegulier)
{
    public string NomComplet => string.IsNullOrWhiteSpace(Prenom) ? Nom : $"{Prenom} {Nom}";
}

/// <summary>Fiche complète pour l'écran de modification.</summary>
public sealed record FicheClient(long Id, string Numero, string Nom, string? Prenom, string Telephone, string? Adresse,
    string? Email, bool ConsentementEmail, string? Observations, bool RegulierManuel, bool EstRegulier, bool Actif,
    DateTimeOffset CreeLe, string? AgenceCreation);

/// <summary>Doublon possible : TELEPHONE bloque la création, NOM_PROCHE est une simple alerte (EF-32).</summary>
public sealed record DoublonClient(long Id, string Numero, string NomComplet, string Telephone, string Type, float Similarite)
{
    public bool EstBloquant => Type == "TELEPHONE";
}

/// <summary>Ligne de l'historique du client, toutes agences (EF-34).</summary>
public sealed record CommandeDuClient(long CommandeId, string Numero, string Agence, DateTimeOffset DateDepot,
    DateTimeOffset? DateRetraitPrevue, string Statut, decimal MontantTotal, decimal NetPaye, decimal SoldeRestant, string Devise);

/// <summary>
/// Clients (CDC §4.4). Les doublons, les droits et la numérotation CL-000001 sont gérés par la base.
/// Une création refusée pour doublon lève une OperationRefuseeException dont ClientDoublonId
/// donne la fiche existante (à proposer d'ouvrir).
/// </summary>
public sealed class ClientDepot : DepotBase
{
    public ClientDepot(NpgsqlDataSource source, Func<ContexteSession?> contexte) : base(source, contexte) { }

    /// <summary>Recherche par nom, prénom, téléphone ou numéro client ; vide sous 3 caractères.</summary>
    public Task<List<ClientTrouve>> RechercherAsync(string texte, int limite = 20, CancellationToken ct = default) =>
        ListeAsync<ClientTrouve>("SELECT * FROM client_rechercher(@t::text, @l::integer)", LireClientTrouve,
            ct, ("t", texte), ("l", limite));

    /// <summary>Tous les clients actifs par ordre alphabétique, page par page (migration 010).</summary>
    public Task<List<ClientTrouve>> ListerAsync(int limite = 200, int decalage = 0, CancellationToken ct = default) =>
        ListeAsync<ClientTrouve>("SELECT * FROM client_lister(@l::integer, @d::integer)", LireClientTrouve,
            ct, ("l", limite), ("d", decalage));

    private static ClientTrouve LireClientTrouve(NpgsqlDataReader r) => new(
        r.GetInt64(r.GetOrdinal("client_id")), r.GetString(r.GetOrdinal("numero")), r.GetString(r.GetOrdinal("nom")),
        Texte(r, "prenom"), r.GetString(r.GetOrdinal("telephone")), Texte(r, "email"), Booleen(r, "consentement_email"),
        Entier(r, "nb_commandes") ?? 0, Date(r, "derniere_commande"),
        r.GetDecimal(r.GetOrdinal("solde_du")), Booleen(r, "est_regulier"));

    /// <summary>À appeler pendant la saisie d'une nouvelle fiche pour avertir avant l'enregistrement.</summary>
    public Task<List<DoublonClient>> VerifierDoublonsAsync(string telephone, string nom, string? prenom, long? exclureId = null,
        CancellationToken ct = default) =>
        ListeAsync<DoublonClient>("SELECT * FROM client_verifier_doublons(@tel::text, @nom::text, @prenom::text, @ex::bigint)",
            r => new DoublonClient(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetFloat(5)),
            ct, ("tel", telephone), ("nom", nom), ("prenom", prenom), ("ex", exclureId));

    public async Task<FicheClient?> ObtenirAsync(long id, CancellationToken ct = default)
    {
        var liste = await ListeAsync<FicheClient>(
            "SELECT c.id, c.numero, c.nom, c.prenom, c.telephone, c.adresse, c.email, c.consentement_email, c.observations, " +
            "c.est_regulier_manuel, client_est_regulier(c.id) AS est_regulier, c.actif, c.cree_le, a.code AS agence " +
            "FROM client c LEFT JOIN agence a ON a.id = c.agence_creation_id WHERE c.id = @id::bigint",
            r => new FicheClient(r.GetInt64(0), r.GetString(1), r.GetString(2), Texte(r, "prenom"), r.GetString(4),
                Texte(r, "adresse"), Texte(r, "email"), r.GetBoolean(7), Texte(r, "observations"), r.GetBoolean(9),
                r.GetBoolean(10), r.GetBoolean(11), r.GetFieldValue<DateTimeOffset>(12), Texte(r, "agence")),
            ct, ("id", id));
        return liste.FirstOrDefault();
    }

    /// <summary>Crée (id nul) ou modifie une fiche. Renvoie l'identifiant du client.</summary>
    public async Task<long> EnregistrerAsync(long? id, string nom, string? prenom, string telephone, string? adresse,
        string? email, bool consentementEmail, string? observations, bool regulierManuel = false, CancellationToken ct = default) =>
        await ValeurAsync<long>(
            "SELECT client_enregistrer(@id::bigint, @nom::text, @prenom::text, @tel::text, @adresse::text, @email::text, " +
            "@consent::boolean, @obs::text, @reg::boolean)",
            ct, ("id", id), ("nom", nom), ("prenom", prenom), ("tel", telephone), ("adresse", adresse), ("email", email),
            ("consent", consentementEmail), ("obs", observations), ("reg", regulierManuel));

    /// <summary>Fusionne la fiche « absorbée » dans la fiche « conservée » (permission CLIENT_FUSIONNER).</summary>
    public Task FusionnerAsync(long conserveId, long absorbeId, string motif, CancellationToken ct = default) =>
        ExecuterAsync("SELECT client_fusionner(@g::bigint, @a::bigint, @m::text)", ct, ("g", conserveId), ("a", absorbeId), ("m", motif));

    public Task<List<CommandeDuClient>> HistoriqueAsync(long clientId, CancellationToken ct = default) =>
        ListeAsync<CommandeDuClient>("SELECT * FROM client_historique(@c::bigint)", r => new CommandeDuClient(
                r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetFieldValue<DateTimeOffset>(3), Date(r, "date_retrait_prevue"),
                r.GetString(5), r.GetDecimal(6), r.GetDecimal(7), r.GetDecimal(8), r.GetString(9)),
            ct, ("c", clientId));
}

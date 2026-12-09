using Npgsql;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Data;

namespace PressingManager.Infrastructure.Organisation;

public sealed record EntrepriseCliente(long Id, string Nom, bool Actif, string? TypeLicence, string? EtatLicence,
    DateOnly? FinLicence, long NbAgences, long NbUtilisateurs);

public sealed record EntrepriseCreee(long EntrepriseId, string IdentifiantProprietaire, string MotDePasseProvisoire);

public sealed record Sauvegarde(long Id, DateTimeOffset Debut, DateTimeOffset Fin, string Statut, string Type,
    string? Fichier, long? TailleOctets, bool CopieExterne, string? Message);

/// <summary>
/// Écrans de l'administrateur plateforme (RG-02) : entreprises clientes et licences.
/// Aucune donnée métier des entreprises n'est accessible par ces fonctions.
/// </summary>
public sealed class PlateformeDepot : DepotBase
{
    public PlateformeDepot(NpgsqlDataSource source, Func<ContexteSession?> contexte) : base(source, contexte) { }

    public Task<List<EntrepriseCliente>> ListerEntreprisesAsync(CancellationToken ct = default) =>
        ListeAsync<EntrepriseCliente>("SELECT * FROM plateforme_lister_entreprises()", r => new EntrepriseCliente(
                r.GetInt64(r.GetOrdinal("entreprise_id")), r.GetString(r.GetOrdinal("nom")), Booleen(r, "actif"),
                Texte(r, "type_licence"), Texte(r, "etat_licence"),
                r.IsDBNull(r.GetOrdinal("date_fin")) ? null : r.GetFieldValue<DateOnly>(r.GetOrdinal("date_fin")),
                Entier(r, "nb_agences") ?? 0, Entier(r, "nb_utilisateurs") ?? 0),
            ct);

    /// <summary>Crée l'entreprise, ses données de départ, une licence d'essai de 30 jours et le compte du propriétaire.</summary>
    public async Task<EntrepriseCreee> CreerEntrepriseAsync(string nom, string deviseCode, string? telephone, string? email,
        string identifiantProprietaire, string nomProprietaire, string? prenomProprietaire, CancellationToken ct = default)
    {
        var provisoire = HacheurMotDePasse.GenererProvisoire();
        var id = await ValeurAsync<long>(
            "SELECT plateforme_creer_entreprise(@nom::text, @devise::text, @tel::text, @email::text, @login::text, " +
            "@hash::text, @nomp::text, @prenomp::text)",
            ct, ("nom", nom), ("devise", deviseCode), ("tel", telephone), ("email", email), ("login", identifiantProprietaire),
            ("hash", HacheurMotDePasse.Hacher(provisoire)), ("nomp", nomProprietaire), ("prenomp", prenomProprietaire));
        return new EntrepriseCreee(id, identifiantProprietaire.Trim().ToLowerInvariant(), provisoire);
    }

    public Task ActiverEntrepriseAsync(long entrepriseId, bool actif, CancellationToken ct = default) =>
        ExecuterAsync("SELECT plateforme_activer_entreprise(@e::bigint, @a::boolean)", ct, ("e", entrepriseId), ("a", actif));

    public Task<string> GenererCleLicenceAsync(string type, int dureeJours, DateTimeOffset? expireLe, CancellationToken ct = default) =>
        ValeurAsync<string>(
            "SELECT plateforme_generer_cle_licence(@t::text, @j::integer, @x::timestamptz)",
            ct, ("t", type), ("j", dureeJours), ("x", expireLe));

    /// <summary>Nouvelle licence (ESSAI, STANDARD ou PREMIUM). Limites nulles = illimité.</summary>
    public async Task<long> DefinirLicenceAsync(long entrepriseId, string type, DateOnly debut, DateOnly? fin,
        int? nbAgencesMax, int? nbUtilisateursMax, CancellationToken ct = default) =>
        await ValeurAsync<long>(
            "SELECT plateforme_definir_licence(@e::bigint, @t::text, @d::date, @f::date, @na::integer, @nu::integer)",
            ct, ("e", entrepriseId), ("t", type), ("d", debut), ("f", fin), ("na", nbAgencesMax), ("nu", nbUtilisateursMax));
}

/// <summary>
/// Écran « Sauvegardes » (permission SAUVEGARDE_GERER) : historique et demande de sauvegarde immédiate.
/// La sauvegarde est exécutée sur le serveur par la tâche planifiée (database/sauvegarde).
/// </summary>
public sealed class SauvegardeDepot : DepotBase
{
    public SauvegardeDepot(NpgsqlDataSource source, Func<ContexteSession?> contexte) : base(source, contexte) { }

    public Task<List<Sauvegarde>> HistoriqueAsync(int limite = 30, CancellationToken ct = default) =>
        ListeAsync<Sauvegarde>("SELECT * FROM sauvegardes_lister(@l::integer)", r => new Sauvegarde(
                r.GetInt64(r.GetOrdinal("id")), r.GetFieldValue<DateTimeOffset>(r.GetOrdinal("debut_le")),
                r.GetFieldValue<DateTimeOffset>(r.GetOrdinal("fin_le")), r.GetString(r.GetOrdinal("statut")),
                r.GetString(r.GetOrdinal("type")), Texte(r, "fichier"), Entier(r, "taille_octets"),
                Booleen(r, "copie_externe"), Texte(r, "message")),
            ct, ("l", limite));

    /// <summary>La sauvegarde démarre dans les 15 minutes ; le résultat apparaît dans l'historique.</summary>
    public Task DemanderAsync(CancellationToken ct = default) =>
        ExecuterAsync("SELECT sauvegarde_demander()", ct);
}

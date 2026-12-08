using Npgsql;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Data;

namespace PressingManager.Infrastructure.Organisation;

public sealed record Agence(long Id, string Code, string Nom, string? Adresse, string? Telephone, string? Email,
    string? DeviseCode, bool Actif)
{
    public string Libelle => $"{Code} — {Nom}";
}

public sealed record Role(long Id, string Code, string Libelle, bool EstSysteme);

public sealed record RoleEmploye(long RoleId, string Code, string Libelle, long? AgenceId, string? AgenceCode)
{
    public string Portee => AgenceCode ?? "Entreprise";
}

public sealed record Employe(long UtilisateurId, string Identifiant, string Nom, string? Prenom, string? Email,
    string? Telephone, bool Actif, DateTimeOffset? DerniereConnexion, string? Matricule, string? Poste, string? Roles)
{
    public string NomComplet => string.IsNullOrWhiteSpace(Prenom) ? Nom : $"{Prenom} {Nom}";
}

/// <summary>Résultat de la création d'un employé : le mot de passe provisoire est à remettre à l'employé.</summary>
public sealed record EmployeCree(long UtilisateurId, string MotDePasseProvisoire);

/// <summary>
/// Agences, employés et rôles (CDC §4.1 et §4.2). Toutes les règles (droits, EF-11, licence, codes)
/// sont contrôlées par les fonctions de la base : ce dépôt ne fait que les appeler.
/// </summary>
public sealed class OrganisationDepot : DepotBase
{
    public OrganisationDepot(NpgsqlDataSource source, Func<ContexteSession?> contexte) : base(source, contexte) { }

    // ------------------------------------------------------------------ Agences

    /// <summary>Agences de l'entreprise (toutes pour le propriétaire, ses agences pour les autres).</summary>
    public Task<List<Agence>> ListerAgencesAsync(bool inclureInactives = false, CancellationToken ct = default) =>
        ListeAsync<Agence>(
            "SELECT a.id, a.code, a.nom, a.adresse, a.telephone, a.email, a.devise_code, a.actif FROM agence a " +
            "WHERE (@inactives::boolean OR a.actif) ORDER BY a.nom",
            LireAgence, ct, ("inactives", inclureInactives));

    /// <summary>Agences où l'utilisateur connecté peut travailler (choix de l'agence de travail, EF-13).</summary>
    public Task<List<Agence>> AgencesDeTravailAsync(CancellationToken ct = default) =>
        ListeAsync<Agence>(
            "SELECT a.id, a.code, a.nom, a.adresse, a.telephone, a.email, a.devise_code, a.actif " +
            "FROM auth_agences_utilisateur(@u::bigint) g JOIN agence a ON a.id = g.agence_id ORDER BY a.nom",
            LireAgence, ct, ("u", Session?.UtilisateurId));

    /// <summary>Crée (id nul) ou modifie une agence. Permission AGENCE_GERER.</summary>
    public async Task<long> EnregistrerAgenceAsync(long? id, string code, string nom, string? adresse, string? telephone,
        string? email, string? deviseCode, CancellationToken ct = default) =>
        await ValeurAsync<long>(
            "SELECT agence_enregistrer(@id::bigint, @code::text, @nom::text, @adresse::text, @tel::text, @email::text, @devise::text)",
            ct, ("id", id), ("code", code), ("nom", nom), ("adresse", adresse), ("tel", telephone), ("email", email),
            ("devise", deviseCode));

    public Task ActiverAgenceAsync(long id, bool actif, CancellationToken ct = default) =>
        ExecuterAsync("SELECT agence_activer(@id::bigint, @actif::boolean)", ct, ("id", id), ("actif", actif));

    // ------------------------------------------------------------------ Rôles

    /// <summary>Rôles attribuables : rôles système (sauf plateforme) et rôles propres à l'entreprise.</summary>
    public Task<List<Role>> ListerRolesAsync(CancellationToken ct = default) =>
        ListeAsync(
            "SELECT id, code, libelle, est_systeme FROM role WHERE code <> 'ADMIN_PLATEFORME' " +
            "ORDER BY est_systeme DESC, libelle",
            r => new Role(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetBoolean(3)), ct);

    /// <summary>Rôles que la session peut réellement attribuer dans l'agence, selon les droits applicables en base.</summary>
    public Task<List<Role>> ListerRolesAttribuablesAsync(long agenceId, CancellationToken ct = default) =>
        ListeAsync("SELECT role_id, code, libelle FROM roles_attribuables(@a::bigint) ORDER BY libelle",
            r => new Role(r.GetInt64(0), r.GetString(1), r.GetString(2), true), ct, ("a", agenceId));

    /// <summary>Compatibilité temporaire pour les bases pré-017 : les comptes restent consultables, l'administration des gérants est désactivée.</summary>
    public async Task<List<Role>> ListerRolesAttribuablesCompatAsync(long agenceId, CancellationToken ct = default)
    {
        try { return await ListerRolesAttribuablesAsync(agenceId, ct); }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedFunction)
        {
            var roles = await ListerRolesAsync(ct);
            return roles.Where(r => r.Code is not "ADMIN_PLATEFORME" and not "PROPRIETAIRE" and not "GERANT").ToList();
        }
    }

    public Task<List<RoleEmploye>> ListerRolesEmployeAsync(long utilisateurId, long? agenceId, CancellationToken ct = default) =>
        ListeAsync("SELECT role_id, code, libelle, agence_id, agence_code FROM employe_roles_lister(@u::bigint, @a::bigint)",
            r => new RoleEmploye(r.GetInt64(0), r.GetString(1), r.GetString(2),
                r.IsDBNull(3) ? null : r.GetInt64(3), Texte(r, "agence_code")),
            ct, ("u", utilisateurId), ("a", agenceId));

    public async Task<List<RoleEmploye>> ListerRolesEmployeCompatAsync(long utilisateurId, long? agenceId, CancellationToken ct = default)
    {
        try { return await ListerRolesEmployeAsync(utilisateurId, agenceId, ct); }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedFunction)
        {
            var employe = (await ListerEmployesAsync(agenceId, ct)).FirstOrDefault(e => e.UtilisateurId == utilisateurId);
            return (employe?.Roles ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(libelle => new RoleEmploye(0, "", libelle, agenceId, null)).ToList();
        }
    }

    /// <summary>Codes des permissions de l'utilisateur connecté dans son agence de travail (pour adapter les écrans).</summary>
    public async Task<HashSet<string>> MesPermissionsAsync(CancellationToken ct = default)
    {
        var codes = await ListeAsync(
            "SELECT code FROM auth_permissions_agence(@u::bigint, @a::bigint)",
            r => r.GetString(0), ct, ("u", Session?.UtilisateurId), ("a", Session?.AgenceId));
        return new HashSet<string>(codes, StringComparer.Ordinal);
    }

    // ------------------------------------------------------------------ Employés

    /// <summary>Employés d'une agence, ou de toute l'entreprise (agence nulle, propriétaire).</summary>
    public Task<List<Employe>> ListerEmployesAsync(long? agenceId, CancellationToken ct = default) =>
        ListeAsync("SELECT * FROM employes_lister(@a::bigint)", r => new Employe(
                r.GetInt64(r.GetOrdinal("utilisateur_id")), r.GetString(r.GetOrdinal("nom_utilisateur")),
                r.GetString(r.GetOrdinal("nom")), Texte(r, "prenom"), Texte(r, "email"), Texte(r, "telephone"),
                Booleen(r, "actif"), Date(r, "derniere_connexion"), Texte(r, "matricule"), Texte(r, "poste"), Texte(r, "roles")),
            ct, ("a", agenceId));

    /// <summary>
    /// Crée un employé avec un mot de passe provisoire généré, qu'il devra changer à sa première connexion.
    /// Le gérant ne peut créer que dans ses agences et avec des droits qu'il possède (EF-11).
    /// </summary>
    public async Task<EmployeCree> CreerEmployeAsync(string identifiant, string nom, string? prenom, string? email,
        string? telephone, long agenceId, long roleId, string? matricule = null, string? poste = null,
        DateOnly? dateEmbauche = null, CancellationToken ct = default)
    {
        var provisoire = HacheurMotDePasse.GenererProvisoire();
        var id = await ValeurAsync<long>(
            "SELECT employe_creer(@login::text, @hash::text, @nom::text, @prenom::text, @email::text, @tel::text, " +
            "@agence::bigint, @role::bigint, @matricule::text, @poste::text, @embauche::date)",
            ct, ("login", identifiant), ("hash", HacheurMotDePasse.Hacher(provisoire)), ("nom", nom), ("prenom", prenom),
            ("email", email), ("tel", telephone), ("agence", agenceId), ("role", roleId), ("matricule", matricule),
            ("poste", poste), ("embauche", dateEmbauche));
        return new EmployeCree(id, provisoire);
    }

    public Task ModifierEmployeAsync(long utilisateurId, string nom, string? prenom, string? email, string? telephone,
        string? matricule, string? poste, DateOnly? dateEmbauche, DateOnly? dateDepart, CancellationToken ct = default) =>
        ExecuterAsync(
            "SELECT employe_modifier(@id::bigint, @nom::text, @prenom::text, @email::text, @tel::text, @matricule::text, " +
            "@poste::text, @embauche::date, @depart::date)",
            ct, ("id", utilisateurId), ("nom", nom), ("prenom", prenom), ("email", email), ("tel", telephone),
            ("matricule", matricule), ("poste", poste), ("embauche", dateEmbauche), ("depart", dateDepart));

    /// <summary>Désactive (EF-12 : jamais de suppression) ou réactive un employé.</summary>
    public Task ActiverEmployeAsync(long utilisateurId, bool actif, CancellationToken ct = default) =>
        ExecuterAsync("SELECT employe_activer(@id::bigint, @actif::boolean)", ct, ("id", utilisateurId), ("actif", actif));

    /// <summary>Ajoute un rôle dans une agence (agence nulle = rôle d'entreprise, propriétaire uniquement).</summary>
    public Task AttribuerRoleAsync(long utilisateurId, long roleId, long? agenceId, CancellationToken ct = default) =>
        ExecuterAsync("SELECT role_attribuer(@u::bigint, @r::bigint, @a::bigint)", ct,
            ("u", utilisateurId), ("r", roleId), ("a", agenceId));

    public Task RetirerRoleAsync(long utilisateurId, long roleId, long? agenceId, CancellationToken ct = default) =>
        ExecuterAsync("SELECT role_retirer(@u::bigint, @r::bigint, @a::bigint)", ct,
            ("u", utilisateurId), ("r", roleId), ("a", agenceId));

    /// <summary>Réinitialisation par un administrateur (EF-23) : rend le nouveau mot de passe provisoire.</summary>
    public async Task<string> ReinitialiserMotDePasseAsync(long utilisateurId, CancellationToken ct = default)
    {
        var provisoire = HacheurMotDePasse.GenererProvisoire();
        await ExecuterAsync("SELECT employe_reinitialiser_mot_de_passe(@id::bigint, @hash::text)", ct,
            ("id", utilisateurId), ("hash", HacheurMotDePasse.Hacher(provisoire)));
        return provisoire;
    }

    private static Agence LireAgence(NpgsqlDataReader r) => new(
        r.GetInt64(0), r.GetString(1), r.GetString(2), Texte(r, "adresse"), Texte(r, "telephone"), Texte(r, "email"),
        Texte(r, "devise_code"), r.GetBoolean(7));
}

using Npgsql;
using PressingManager.Core.Auth;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Catalogue;
using PressingManager.Infrastructure.Clients;
using PressingManager.Infrastructure.Commandes;
using PressingManager.Infrastructure.Data;
using PressingManager.Infrastructure.Notifications;
using PressingManager.Infrastructure.Organisation;
using PressingManager.Infrastructure.Rapports;

namespace PressingManager.App.Services;

/// <summary>
/// Session de l'application : connexion à la base (une seule source pour tout le programme),
/// utilisateur connecté, agence de travail et permissions. Les écrans prennent leurs dépôts ici :
/// chaque dépôt ouvre ses connexions avec le contexte courant (cloisonnement des entreprises).
/// </summary>
public static class SessionApp
{
    /// <summary>Connexion à la base : variable PRESSING_CONNECTION, sinon base locale de développement.</summary>
    public static NpgsqlDataSource Source { get; } = BaseDeDonnees.CreerSource();

    public static UserSession? Utilisateur { get; private set; }
    public static ContexteSession? Contexte { get; private set; }
    public static Agence? AgenceTravail { get; private set; }
    public static IReadOnlySet<string> CodesPermissions { get; private set; } = new HashSet<string>();

    public static string NomComplet => Utilisateur?.FullName ?? "";
    public static string AgenceLibelle => AgenceTravail is null ? "Toutes les agences" : $"{AgenceTravail.Code} – {AgenceTravail.Nom}";
    public static string Devise => AgenceTravail?.DeviseCode ?? "XAF";

    /// <summary>Vrai si l'utilisateur a cette permission dans son agence de travail.</summary>
    public static bool A(string codePermission) => CodesPermissions.Contains(codePermission);

    private static ContexteSession? ContexteCourant() => Contexte;

    // Dépôts (légers : on peut en créer autant que nécessaire)
    public static OrganisationDepot Organisation => new(Source, ContexteCourant);
    public static ClientDepot Clients => new(Source, ContexteCourant);
    public static CatalogueDepot Catalogue => new(Source, ContexteCourant);
    public static CommandeDepot Commandes => new(Source, ContexteCourant);
    public static NonReclameDepot NonReclames => new(Source, ContexteCourant);
    public static NotificationDepot Notifications => new(Source, ContexteCourant);
    public static RapportDepot Rapports => new(Source, ContexteCourant);

    /// <summary>Après une connexion réussie : contexte sans agence (choix de l'agence ensuite).</summary>
    public static void Ouvrir(UserSession utilisateur)
    {
        Utilisateur = utilisateur;
        AgenceTravail = null;
        CodesPermissions = new HashSet<string>();
        Contexte = new ContexteSession(utilisateur.UserId, utilisateur.CompanyId, null, utilisateur.IsPlatformAdmin,
            Environment.MachineName);
    }

    /// <summary>Agences où l'utilisateur peut travailler (EF-13).</summary>
    public static Task<List<Agence>> AgencesPossiblesAsync() => Organisation.AgencesDeTravailAsync();

    /// <summary>Fixe l'agence de travail (nulle = toute l'entreprise, pour le propriétaire) et recharge les droits.</summary>
    public static async Task ChoisirAgenceAsync(Agence? agence)
    {
        if (Contexte is null) throw new InvalidOperationException("Aucune session ouverte.");
        AgenceTravail = agence;
        Contexte = Contexte.AvecAgence(agence?.Id);
        CodesPermissions = await Organisation.MesPermissionsAsync();
    }

    /// <summary>Vrai si l'utilisateur connecté a le rôle Propriétaire (accès à toute l'entreprise).</summary>
    public static async Task<bool> EstProprietaireAsync()
    {
        if (Contexte is null) return false;
        await using var connexion = await BaseDeDonnees.OuvrirAsync(Source, Contexte);
        await using var commande = new NpgsqlCommand("SELECT auth_est_proprietaire(@u)", connexion);
        commande.Parameters.AddWithValue("u", Contexte.UtilisateurId);
        return await commande.ExecuteScalarAsync() is true;
    }

    /// <summary>Changement de son propre mot de passe (premier mot de passe provisoire, EF-23).</summary>
    public static async Task ChangerMotDePasseAsync(string nouveau)
    {
        if (Contexte is null) throw new InvalidOperationException("Aucune session ouverte.");
        var empreinte = HacheurMotDePasse.Hacher(nouveau);
        try
        {
            await using var connexion = await BaseDeDonnees.OuvrirAsync(Source, Contexte);
            await using var commande = new NpgsqlCommand("SELECT auth_changer_mot_de_passe(@u, @h)", connexion);
            commande.Parameters.AddWithValue("u", Contexte.UtilisateurId);
            commande.Parameters.AddWithValue("h", empreinte);
            await commande.ExecuteNonQueryAsync();
        }
        catch (PostgresException e) { throw BaseDeDonnees.Traduire(e); }
    }

    public static void Fermer()
    {
        Utilisateur = null;
        Contexte = null;
        AgenceTravail = null;
        CodesPermissions = new HashSet<string>();
    }
}

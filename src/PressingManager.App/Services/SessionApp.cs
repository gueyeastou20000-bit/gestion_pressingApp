using Npgsql;
using PressingManager.Core.Auth;
using PressingManager.Core.Email;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Catalogue;
using PressingManager.Infrastructure.Clients;
using PressingManager.Infrastructure.Commandes;
using PressingManager.Infrastructure.Data;
using PressingManager.Infrastructure.Finance;
using PressingManager.Infrastructure.Email;
using PressingManager.Infrastructure.IA;
using PressingManager.Infrastructure.Licences;
using PressingManager.Infrastructure.Livraisons;
using PressingManager.Infrastructure.Notifications;
using PressingManager.Infrastructure.Organisation;
using PressingManager.Infrastructure.Rapports;
namespace PressingManager.App.Services;

public static class SessionApp
{
    public static NpgsqlDataSource Source { get; } = BaseDeDonnees.CreerSource();
    private static SuiviPresenceSession? _suiviPresence;

    public static UserSession? Utilisateur { get; private set; }
    public static ContexteSession? Contexte { get; private set; }
    public static Agence? AgenceTravail { get; private set; }
    public static IReadOnlySet<string> CodesPermissions { get; private set; } = new HashSet<string>();

    public static string NomComplet => Utilisateur?.FullName ?? "";
    public static string AgenceLibelle => AgenceTravail is null ? "Toutes les agences" : $"{AgenceTravail.Code} – {AgenceTravail.Nom}";
    public static string Devise => AgenceTravail?.DeviseCode ?? "XAF";

    public static bool A(string codePermission) => CodesPermissions.Contains(codePermission);

    private static ContexteSession? ContexteCourant() => Contexte;

    public static OrganisationDepot Organisation => new(Source, ContexteCourant);
    public static ParametreDepot Parametres => new(Source, ContexteCourant);
    public static ClientDepot Clients => new(Source, ContexteCourant);
    public static CatalogueDepot Catalogue => new(Source, ContexteCourant);
    public static CommandeDepot Commandes => new(Source, ContexteCourant);
    public static NonReclameDepot NonReclames => new(Source, ContexteCourant);
    public static NotificationDepot Notifications => new(Source, ContexteCourant);
    public static RapportDepot Rapports => new(Source, ContexteCourant);
    public static PostgresLivraisonRepository Livraisons => new(Source, ContexteCourant);
    public static FinanceDepot Finance => new(Source, ContexteCourant);
    public static PlateformeDepot Plateforme => new(Source, ContexteCourant);
    public static SessionPresenceDepot SessionsPresences => new(Source, ContexteCourant);
    public static string CleEmailBase64 => Environment.GetEnvironmentVariable("PRESSING_CLE_SECRETS") is { Length: > 0 } cle
        ? cle
        : CoffreSecretsEmail.ObtenirOuCreerCleBase64();
    public static PostgresConfigurationSmtpRepository ConfigurationEmail => new(Source,
        ProtecteurSecretAesGcm.DepuisBase64(CleEmailBase64), ContexteCourant);
    public static LicenceDepot Licences => new(Source, ContexteCourant);
    public static ConfigurationIaDepot ConfigurationIa => new(Source,
        ProtecteurSecretAesGcm.DepuisBase64(CleEmailBase64), ContexteCourant);
    public static AssistantOrchestrateur CreerAssistant() => new(
        Source, ContexteCourant, A, ProtecteurSecretAesGcm.DepuisBase64(CleEmailBase64));

    public static void Ouvrir(UserSession utilisateur)
    {
        Utilisateur = utilisateur;
        AgenceTravail = null;
        CodesPermissions = new HashSet<string>();
        Contexte = new ContexteSession(utilisateur.UserId, utilisateur.CompanyId, null, utilisateur.IsPlatformAdmin,
            Environment.MachineName);
    }

    public static Task<List<Agence>> AgencesPossiblesAsync() => Organisation.AgencesDeTravailAsync();

    public static async Task ChoisirAgenceAsync(Agence? agence)
    {
        if (Contexte is null) throw new InvalidOperationException("Aucune session ouverte.");
        AgenceTravail = agence;
        Contexte = Contexte.AvecAgence(agence?.Id);
        CodesPermissions = await Organisation.MesPermissionsAsync();
    }

    public static async Task<bool> EstProprietaireAsync()
    {
        if (Contexte is null) return false;
        await using var connexion = await BaseDeDonnees.OuvrirAsync(Source, Contexte);
        await using var commande = new NpgsqlCommand("SELECT auth_est_proprietaire(@u)", connexion);
        commande.Parameters.AddWithValue("u", Contexte.UtilisateurId);
        return await commande.ExecuteScalarAsync() is true;
    }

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

    public static async Task DemarrerPresenceAsync()
    {
        if (Contexte?.EntrepriseId is null || _suiviPresence is not null) return;
        _suiviPresence = await SuiviPresenceSession.DemarrerAsync(SessionsPresences);
    }

    public static async Task ArreterPresenceAsync()
    {
        var suivi = _suiviPresence;
        _suiviPresence = null;
        if (suivi is not null) await suivi.DisposeAsync();
    }

    public static void Fermer()
    {
        Utilisateur = null;
        Contexte = null;
        AgenceTravail = null;
        CodesPermissions = new HashSet<string>();
    }
}


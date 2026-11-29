using System;
using System.Threading;
using System.Threading.Tasks;
using PressingManager.App.ViewModels;
using PressingManager.App.Views;
using PressingManager.Core.Auth;
using PressingManager.Core.Livraisons;
using PressingManager.Infrastructure;
using PressingManager.Infrastructure.Auth;
using PressingManager.Infrastructure.Livraisons;

namespace PressingManager.App;

public static class Composition
{
    public static void Initialiser() => _ = FabriqueConnexion.Instance.ObtenirSource();
    public static void Arreter() => FabriqueConnexion.Instance.Dispose();

    /// <summary>
    /// Crée la session applicative et charge agences + permissions (script 14).
    /// ASYNCHRONE : à appeler depuis un handler async (jamais depuis le thread UI en synchrone).
    /// Lève si la base refuse (compte désactivé, agence non autorisée) : PostgresException.MessageText remonte.
    /// </summary>
    public static async Task<ISessionService> CreerSessionServiceAsync(UserSession session, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        var source = FabriqueConnexion.Instance.ObtenirSource();
        var depot = new PostgresDepotPermissions(source, new ContexteAudit(session.UserId, Environment.MachineName));
        var svc = new SessionService(session, depot);
        await svc.ChargerAsync(ct).ConfigureAwait(false);
        return svc;
    }

    public static DroitsLivraison ObtenirDroitsLivraison(ISessionService session) => new(
        Demander: session.PossedePermission("LIVRAISON_DEMANDER"),
        Affecter: session.PossedePermission("LIVRAISON_AFFECTER"),
        Confirmer: session.PossedePermission("LIVRAISON_EXECUTER"),
        RemettreAvecSolde: session.PossedePermission("COMMANDE_REMETTRE_AVEC_SOLDE"));

    public static LivraisonsViewModel CreerLivraisonsViewModel(ISessionService sessionService)
    {
        ArgumentNullException.ThrowIfNull(sessionService);
        var session = sessionService.SessionCourante
            ?? throw new InvalidOperationException("Aucune session active.");
        var source = FabriqueConnexion.Instance.ObtenirSource();
        var contexteAudit = new ContexteAudit(session.UserId, Environment.MachineName);
        var depot = new PostgresLivraisonRepository(source, contexteAudit);
        var service = new ServiceLivraisons(depot, ObtenirDroitsLivraison(sessionService), sessionService);
        long entrepriseId = session.CompanyId ?? ObtenirEntrepriseIdDefaut();
        return new LivraisonsViewModel(service, entrepriseId);
    }

    public static IAuthService CreerAuthService()
    {
        var source = FabriqueConnexion.Instance.ObtenirSource();
        var depot = new PostgresDepotUtilisateurs(source);
        return new ServiceAuthentification(depot);
    }

    public static LoginWindow CreerLoginWindow() => new(CreerAuthService());

    private static long ObtenirEntrepriseIdDefaut()
    {
        var env = Environment.GetEnvironmentVariable("PRESSING_ENTREPRISE");
        return long.TryParse(env, out var id) ? id : 1;
    }
}
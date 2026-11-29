using System;
using System.Threading;
using System.Threading.Tasks;

namespace PressingManager.Core.Auth;

/// <summary>
/// Données retournées par la tentative de connexion d'un utilisateur.
/// </summary>
public sealed record TentativeConnexionUtilisateur(
    long UtilisateurId,
    string NomUtilisateur,
    string NomComplet,
    string? MotDePasseHash,
    long? EntrepriseId,
    bool EstAdminPlateforme,
    bool DoitChangerMotDePasse,
    bool Actif,
    bool EstVerrouille,
    DateTimeOffset? VerrouilleJusqua,
    int TentativesRestantes);

/// <summary>
/// Contrat de persistance pour l'authentification (utilisé par le service d'authentification pour découpler la logique de la base).
/// </summary>
public interface IDepotUtilisateurs
{
    Task<TentativeConnexionUtilisateur?> TenterConnexionAsync(
        string login,
        string nomPoste,
        string adresseIp,
        CancellationToken cancellationToken = default);

    Task EnregistrerSuccesAsync(
        long utilisateurId,
        string login,
        string nomPoste,
        string adresseIp,
        CancellationToken cancellationToken = default);

    Task<(int TentativesRestantes, DateTimeOffset? VerrouilleJusqua)> EnregistrerEchecAsync(
        long utilisateurId,
        string login,
        string nomPoste,
        string adresseIp,
        CancellationToken cancellationToken = default);

    Task ChangerMotDePasseAsync(
        long utilisateurId,
        string nouveauHash,
        CancellationToken cancellationToken = default);

    Task ReinitialiserMotDePasseAsync(
        long utilisateurId,
        string hashProvisoire,
        CancellationToken cancellationToken = default);
}

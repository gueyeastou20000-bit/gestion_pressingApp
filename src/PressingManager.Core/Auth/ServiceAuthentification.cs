using System;
using System.Threading;
using System.Threading.Tasks;
using PressingManager.Core.Security;

namespace PressingManager.Core.Auth;

/// <summary>
/// Service d'authentification métier (CDC §4.1, EF-20 à EF-26, CV-37).
/// Gère la vérification PBKDF2, l'unification des messages d'erreur, et le cycle de vie du mot de passe.
/// </summary>
public sealed class ServiceAuthentification : IAuthService
{
    public const string MessageIdentifiantsInvalides = "Identifiant ou mot de passe incorrect.";
    public const string MessageCompteInactif = "Ce compte utilisateur est désactivé.";
    public const int LongueurMinimaleMotDePasse = 8;

    private readonly IDepotUtilisateurs _depot;
    private readonly string _nomPoste;
    private readonly string _adresseIp;

    public ServiceAuthentification(IDepotUtilisateurs depot, string? nomPoste = null, string? adresseIp = null)
    {
        _depot = depot ?? throw new ArgumentNullException(nameof(depot));
        _nomPoste = nomPoste ?? Environment.MachineName;
        _adresseIp = adresseIp ?? "127.0.0.1";
    }

    public async Task<AuthResult> LoginAsync(string userName, string password, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrEmpty(password))
        {
            return AuthResult.Failure(AuthStatus.InvalidCredentials, MessageIdentifiantsInvalides);
        }

        var tentative = await _depot.TenterConnexionAsync(userName.Trim(), _nomPoste, _adresseIp, cancellationToken);

        // Identifiant inconnu : même message générique pour éviter l'énumération de comptes
        if (tentative is null)
        {
            return AuthResult.Failure(AuthStatus.InvalidCredentials, MessageIdentifiantsInvalides);
        }

        // Compte inactif
        if (!tentative.Actif)
        {
            return AuthResult.Failure(AuthStatus.AccountDisabled, MessageCompteInactif);
        }

        // Compte verrouillé
        if (tentative.EstVerrouille && tentative.VerrouilleJusqua.HasValue && tentative.VerrouilleJusqua.Value > DateTimeOffset.Now)
        {
            var delai = tentative.VerrouilleJusqua.Value - DateTimeOffset.Now;
            var minutes = Math.Max(1, (int)Math.Ceiling(delai.TotalMinutes));
            return AuthResult.Failure(
                AuthStatus.AccountLocked,
                $"Compte temporairement verrouillé pour des raisons de sécurité. Réessayez dans {minutes} minute(s).",
                0,
                tentative.VerrouilleJusqua);
        }

        // Vérification du mot de passe PBKDF2
        bool motDePasseValide = HacheurMotDePasse.Verifier(password, tentative.MotDePasseHash);

        if (!motDePasseValide)
        {
            var (tentativesRestantes, verrouilleJusqua) = await _depot.EnregistrerEchecAsync(
                tentative.UtilisateurId,
                userName.Trim(),
                _nomPoste,
                _adresseIp,
                cancellationToken);

            if (verrouilleJusqua.HasValue && verrouilleJusqua.Value > DateTimeOffset.Now)
            {
                var delai = verrouilleJusqua.Value - DateTimeOffset.Now;
                var minutes = Math.Max(1, (int)Math.Ceiling(delai.TotalMinutes));
                return AuthResult.Failure(
                    AuthStatus.AccountLocked,
                    $"Compte verrouillé après {AuthPolicy.MaxFailedAttempts} erreurs consécutives. Réessayez dans {minutes} minute(s).",
                    0,
                    verrouilleJusqua);
            }

            var avertissement = tentativesRestantes > 0
                ? $"{MessageIdentifiantsInvalides} Il vous reste {tentativesRestantes} tentative(s)."
                : MessageIdentifiantsInvalides;

            return AuthResult.Failure(AuthStatus.InvalidCredentials, avertissement, tentativesRestantes);
        }

        // Mot de passe correct : enregistrement du succès
        await _depot.EnregistrerSuccesAsync(
            tentative.UtilisateurId,
            userName.Trim(),
            _nomPoste,
            _adresseIp,
            cancellationToken);

        var session = new UserSession(
            tentative.UtilisateurId,
            tentative.NomUtilisateur,
            tentative.NomComplet,
            tentative.EntrepriseId,
            tentative.EstAdminPlateforme,
            MustChangePassword: tentative.DoitChangerMotDePasse);

        return AuthResult.Ok(session);
    }

    public async Task ChangerMotDePasseAsync(long utilisateurId, string ancienMotDePasse, string nouveauMotDePasse, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(nouveauMotDePasse) || nouveauMotDePasse.Length < LongueurMinimaleMotDePasse)
        {
            throw new ArgumentException($"Le nouveau mot de passe doit comporter au moins {LongueurMinimaleMotDePasse} caractères.", nameof(nouveauMotDePasse));
        }

        var nouveauHash = HacheurMotDePasse.Hacher(nouveauMotDePasse);
        await _depot.ChangerMotDePasseAsync(utilisateurId, nouveauHash, cancellationToken);
    }

    public async Task ReinitialiserMotDePasseAsync(long utilisateurId, string motDePasseProvisoire, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(motDePasseProvisoire) || motDePasseProvisoire.Length < LongueurMinimaleMotDePasse)
        {
            throw new ArgumentException($"Le mot de passe provisoire doit comporter au moins {LongueurMinimaleMotDePasse} caractères.", nameof(motDePasseProvisoire));
        }

        var hashProvisoire = HacheurMotDePasse.Hacher(motDePasseProvisoire);
        await _depot.ReinitialiserMotDePasseAsync(utilisateurId, hashProvisoire, cancellationToken);
    }
}

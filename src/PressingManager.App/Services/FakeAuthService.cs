using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using PressingManager.Core.Auth;

namespace PressingManager.App.Services;

/// <summary>
/// SERVICE TEMPORAIRE pour tester l'interface sans base de données.
/// Compte de démo : admin / admin123.
/// Sera remplacé par le vrai service (PostgreSQL + BCrypt) à l'étape suivante.
/// </summary>
public class FakeAuthService : IAuthService
{
    private const string DemoUser = "admin";
    private const string DemoPassword = "admin123";

    private readonly Dictionary<string, int> _failures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _locks = new(StringComparer.OrdinalIgnoreCase);

    public async Task<AuthResult> LoginAsync(string userName, string password, CancellationToken cancellationToken = default)
    {
        await Task.Delay(700, cancellationToken); // simule le temps de réponse de la base

        if (_locks.TryGetValue(userName, out var until) && until > DateTimeOffset.Now)
        {
            var minutes = (int)Math.Ceiling((until - DateTimeOffset.Now).TotalMinutes);
            return AuthResult.Failure(AuthStatus.AccountLocked,
                $"Compte bloqué après {AuthPolicy.MaxFailedAttempts} erreurs. Réessayez dans {minutes} minute(s).",
                0, until);
        }

        if (userName.Equals(DemoUser, StringComparison.OrdinalIgnoreCase) && password == DemoPassword)
        {
            _failures.Remove(userName);
            _locks.Remove(userName);
            return AuthResult.Ok(new UserSession(1, DemoUser, "Administrateur (démo)", null, true));
        }

        var count = _failures.GetValueOrDefault(userName) + 1;

        if (count >= AuthPolicy.MaxFailedAttempts)
        {
            _failures.Remove(userName);
            var lockedUntil = DateTimeOffset.Now.AddMinutes(AuthPolicy.LockoutMinutes);
            _locks[userName] = lockedUntil;
            return AuthResult.Failure(AuthStatus.AccountLocked,
                $"Compte bloqué après {AuthPolicy.MaxFailedAttempts} erreurs. Réessayez dans {AuthPolicy.LockoutMinutes} minutes.",
                0, lockedUntil);
        }

        _failures[userName] = count;
        var remaining = AuthPolicy.MaxFailedAttempts - count;
        return AuthResult.Failure(AuthStatus.InvalidCredentials,
            $"Identifiant ou mot de passe incorrect. Il vous reste {remaining} tentative(s).",
            remaining);
    }

    public Task ChangerMotDePasseAsync(long utilisateurId, string ancienMotDePasse, string nouveauMotDePasse, CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }

    public Task ReinitialiserMotDePasseAsync(long utilisateurId, string motDePasseProvisoire, CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }
}

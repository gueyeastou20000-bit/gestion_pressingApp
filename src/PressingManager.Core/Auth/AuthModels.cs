using System;

namespace PressingManager.Core.Auth;

/// <summary>Règles de sécurité de la connexion (cahier des charges : blocage après 5 erreurs).</summary>
public static class AuthPolicy
{
    public const int MaxFailedAttempts = 5;
    public const int LockoutMinutes = 15;
}

public enum AuthStatus
{
    Success,
    InvalidCredentials,
    AccountLocked,
    AccountDisabled,
    Error
}

/// <summary>Informations sur l'utilisateur connecté.</summary>
public sealed record UserSession(
    long UserId,
    string UserName,
    string FullName,
    long? CompanyId,
    bool IsPlatformAdmin,
    bool MustChangePassword = false,
    long? AgencyId = null);

/// <summary>Résultat d'une tentative de connexion.</summary>
public sealed record AuthResult(
    AuthStatus Status,
    string Message,
    UserSession? Session = null,
    int RemainingAttempts = 0,
    DateTimeOffset? LockedUntil = null)
{
    public static AuthResult Ok(UserSession session) =>
        new(AuthStatus.Success, string.Empty, session);

    public static AuthResult Failure(AuthStatus status, string message,
        int remainingAttempts = 0, DateTimeOffset? lockedUntil = null) =>
        new(status, message, null, remainingAttempts, lockedUntil);
}

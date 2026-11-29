using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace PressingManager.Core.Auth;

/// <summary>Agence où un utilisateur peut travailler (CDC §4.2.1, EF-152).</summary>
public sealed record AgenceUtilisateur(long Id, string Code, string Nom);

/// <summary>
/// Accès aux droits d'un utilisateur (CDC §4.2, RG-07, EF-152).
/// Une seule responsabilité : lire les agences autorisées et les permissions dans une agence.
/// Les implémentations appellent les fonctions SQL auth_agences_utilisateur / auth_permissions_agence (script 14).
/// </summary>
public interface IDepotPermissions
{
    /// <summary>Agences où l'utilisateur peut travailler. Vide pour un administrateur plateforme (toutes implicitement).</summary>
    Task<IReadOnlyList<AgenceUtilisateur>> AgencesAsync(long utilisateurId, CancellationToken ct = default);

    /// <summary>Permissions effectives dans une agence (union des rôles). Lève si l'agence n'est pas autorisée.</summary>
    Task<IReadOnlyList<string>> PermissionsAsync(long utilisateurId, long agenceId, CancellationToken ct = default);

    /// <summary>Permissions sans agence : admin plateforme et propriétaire uniquement (vue consolidée).</summary>
    Task<IReadOnlyList<string>> PermissionsSansAgenceAsync(long utilisateurId, CancellationToken ct = default);
}
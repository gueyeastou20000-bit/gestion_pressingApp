using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace PressingManager.Core.Auth;

public sealed class AccesRefuseException : Exception
{
    public string? PermissionRequise { get; }
    public AccesRefuseException(string message) : base(message) { }
    public AccesRefuseException(string permissionRequise, string message) : base(message) { PermissionRequise = permissionRequise; }
}

public interface ISessionService
{
    UserSession? SessionCourante { get; }
    long? AgenceCouranteId { get; }
    string? AgenceCouranteNom { get; }

    /// <summary>Agences où l'utilisateur peut travailler (vide = admin plateforme, toutes implicitement).</summary>
    IReadOnlyList<AgenceUtilisateur> Agences { get; }

    bool PossedePermission(string permission);
    void Exiger(string permission);

    /// <summary>Chargement initial des agences et des permissions (appelé après connexion réussie).</summary>
    Task ChargerAsync(CancellationToken ct = default);

    /// <summary>Changement d'agence de travail : recharge les permissions de la nouvelle agence.</summary>
    Task ChangerAgenceAsync(long agenceId, string agenceNom, CancellationToken ct = default);
}
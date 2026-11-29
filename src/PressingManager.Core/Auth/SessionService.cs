using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PressingManager.Core.Auth;

public sealed class SessionService : ISessionService
{
    private readonly IDepotPermissions? _depot;
    private readonly HashSet<string> _permissions;
    private IReadOnlyList<AgenceUtilisateur> _agences = Array.Empty<AgenceUtilisateur>();
    private long? _agenceCouranteId;
    private string? _agenceCouranteNom;

    /// <summary>Constructeur de compatibilité (tests, sessions injectées avec permissions fixes).</summary>
    public SessionService(UserSession session, IEnumerable<string>? permissions = null,
                          long? agenceId = null, string? agenceNom = null)
    {
        SessionCourante = session ?? throw new ArgumentNullException(nameof(session));
        _permissions = new HashSet<string>(permissions ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        _agenceCouranteId = agenceId ?? session.AgencyId;
        _agenceCouranteNom = agenceNom;
    }

    /// <summary>Constructeur réel (composition root) : lit la base via IDepotPermissions.</summary>
    public SessionService(UserSession session, IDepotPermissions depot) : this(session)
    {
        _depot = depot ?? throw new ArgumentNullException(nameof(depot));
    }

    public UserSession? SessionCourante { get; }
    public long? AgenceCouranteId => _agenceCouranteId;
    public string? AgenceCouranteNom => _agenceCouranteNom;
    public IReadOnlyList<AgenceUtilisateur> Agences => _agences;

    public bool PossedePermission(string permission)
    {
        if (SessionCourante?.IsPlatformAdmin == true) return true;
        if (string.IsNullOrWhiteSpace(permission)) return true;
        return _permissions.Contains(permission);
    }

    public void Exiger(string permission)
    {
        if (!PossedePermission(permission))
            throw new AccesRefuseException(permission,
                $"Accès refusé : l'opération exige la permission '{permission}'.");
    }

    /// <summary>Compatibilité avec les tests existants (changement local, sans recharger les droits).</summary>
    public void ChangerAgence(long agenceId, string agenceNom)
    {
        _agenceCouranteId = agenceId;
        _agenceCouranteNom = agenceNom;
    }

    public async Task ChargerAsync(CancellationToken ct = default)
    {
        if (_depot is null || SessionCourante is null) return;
        var id = SessionCourante.UserId;

        _agences = await _depot.AgencesAsync(id, ct).ConfigureAwait(false);

        if (SessionCourante.IsPlatformAdmin)
        {
            _permissions.Clear();
            _agenceCouranteId = null;
            _agenceCouranteNom = null;
            return;
        }

        if (_agenceCouranteId is null && _agences.Count == 1)
            _agenceCouranteId = _agences[0].Id;

        if (_agenceCouranteId is null)
        {
            var perms = await _depot.PermissionsSansAgenceAsync(id, ct).ConfigureAwait(false);
            Remplacer(perms);
            return;
        }

        var permsAgence = await _depot.PermissionsAsync(id, _agenceCouranteId.Value, ct).ConfigureAwait(false);
        Remplacer(permsAgence);
        _agenceCouranteNom ??= _agences.FirstOrDefault(a => a.Id == _agenceCouranteId)?.Nom;
    }

    public async Task ChangerAgenceAsync(long agenceId, string agenceNom, CancellationToken ct = default)
    {
        if (_depot is null || SessionCourante is null)
        {
            _agenceCouranteId = agenceId;
            _agenceCouranteNom = agenceNom;
            return;
        }

        var perms = await _depot.PermissionsAsync(SessionCourante.UserId, agenceId, ct).ConfigureAwait(false);
        _agenceCouranteId = agenceId;
        _agenceCouranteNom = agenceNom;
        Remplacer(perms);
    }

    private void Remplacer(IReadOnlyList<string> permissions)
    {
        _permissions.Clear();
        foreach (var p in permissions) _permissions.Add(p);
    }
}
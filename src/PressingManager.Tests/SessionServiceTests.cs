using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using PressingManager.Core.Auth;

namespace PressingManager.Tests;

public class SessionServiceTests
{
    [Fact]
    public void Administrateur_plateforme_possede_toutes_les_permissions()
    {
        var session = new UserSession(1, "admin", "Admin", null, IsPlatformAdmin: true);
        var service = new SessionService(session);
        Assert.True(service.PossedePermission("NIMPORTE_QUELLE_PERMISSION"));
        Assert.True(service.PossedePermission("LIVRAISON_EXECUTER"));
    }

    [Fact]
    public void Utilisateur_standard_sans_permission_recoit_AccesRefuseException()
    {
        var session = new UserSession(2, "livreur", "Livreur", 1, IsPlatformAdmin: false);
        var service = new SessionService(session, new[] { "LIVRAISON_EXECUTER" });

        Assert.True(service.PossedePermission("LIVRAISON_EXECUTER"));
        Assert.False(service.PossedePermission("LIVRAISON_DEMANDER"));

        var ex = Assert.Throws<AccesRefuseException>(() => service.Exiger("LIVRAISON_DEMANDER"));
        Assert.Equal("LIVRAISON_DEMANDER", ex.PermissionRequise);
        Assert.Contains("Accès refusé", ex.Message);
    }

    [Fact]
    public void Union_de_permissions_de_plusieurs_roles_est_correctement_reconnue()
    {
        var session = new UserSession(3, "polyvalent", "Polyvalent", 1, IsPlatformAdmin: false);
        var service = new SessionService(session, new List<string>
            { "CLIENT_CONSULTER", "COMMANDE_CONSULTER", "LIVRAISON_EXECUTER" });

        Assert.True(service.PossedePermission("CLIENT_CONSULTER"));
        Assert.True(service.PossedePermission("COMMANDE_CONSULTER"));
        Assert.True(service.PossedePermission("LIVRAISON_EXECUTER"));
        Assert.False(service.PossedePermission("PARAMETRE_GERER"));
    }

    [Fact]
    public void Changement_agence_met_a_jour_les_informations()
    {
        var session = new UserSession(3, "agent", "Agent", 1, IsPlatformAdmin: false, AgencyId: 1);
        var service = new SessionService(session, agenceId: 1, agenceNom: "Agence Principale");

        Assert.Equal(1, service.AgenceCouranteId);
        Assert.Equal("Agence Principale", service.AgenceCouranteNom);

        service.ChangerAgence(2, "Agence Annexe");   // méthode sync de compatibilité
        Assert.Equal(2, service.AgenceCouranteId);
        Assert.Equal("Agence Annexe", service.AgenceCouranteNom);
    }

    [Fact]
    public async Task ChangerAgenceAsync_recalcule_les_permissions()
    {
        var faux = new FauxDepotPermissions(
            agences: new[] { new AgenceUtilisateur(1, "A1", "Principale"), new AgenceUtilisateur(2, "A2", "Annexe") },
            parAgence: new()
            {
                [1] = new[] { "LIVRAISON_DEMANDER" },
                [2] = new[] { "LIVRAISON_EXECUTER", "CLIENT_CONSULTER" }
            });
        var session = new UserSession(3, "agent", "Agent", 1, IsPlatformAdmin: false, AgencyId: 1);
        var svc = new SessionService(session, faux);

        await svc.ChangerAgenceAsync(2, "Annexe");
        Assert.Equal(2, svc.AgenceCouranteId);
        Assert.True(svc.PossedePermission("LIVRAISON_EXECUTER"));
        Assert.False(svc.PossedePermission("LIVRAISON_DEMANDER"));
    }

    [Fact]
    public async Task ChargerAsync_admin_plateforme_ne_lit_pas_d_agence()
    {
        var faux = new FauxDepotPermissions(Array.Empty<AgenceUtilisateur>(), new());
        var svc = new SessionService(new UserSession(1, "root", "Root", null, IsPlatformAdmin: true), faux);
        await svc.ChargerAsync();
        Assert.Empty(svc.Agences);
        Assert.True(svc.PossedePermission("NIMPORTE_LAQUELLE"));
    }

    // ---- Double de test pour IDepotPermissions ----
    private sealed class FauxDepotPermissions : IDepotPermissions
    {
        private readonly IReadOnlyList<AgenceUtilisateur> _agences;
        private readonly Dictionary<long, IReadOnlyList<string>> _parAgence;

        public FauxDepotPermissions(IReadOnlyList<AgenceUtilisateur> agences,
                                    Dictionary<long, IReadOnlyList<string>> parAgence)
        {
            _agences = agences;
            _parAgence = parAgence;
        }

        public Task<IReadOnlyList<AgenceUtilisateur>> AgencesAsync(long utilisateurId, CancellationToken ct = default)
            => Task.FromResult(_agences);

        public Task<IReadOnlyList<string>> PermissionsAsync(long utilisateurId, long agenceId, CancellationToken ct = default)
            => Task.FromResult(_parAgence.TryGetValue(agenceId, out var p)
                ? p : (IReadOnlyList<string>)Array.Empty<string>());

        public Task<IReadOnlyList<string>> PermissionsSansAgenceAsync(long utilisateurId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
    }
}
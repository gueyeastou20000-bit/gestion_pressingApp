using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using PressingManager.Core.Auth;
using PressingManager.Core.Livraisons;

namespace PressingManager.Tests;

public class AutorisationTests
{
    [Fact]
    public async Task DemanderAsync_sans_permission_leve_AccesRefuse()
    {
        var session = new SessionService(
            new UserSession(2, "livreur", "Livreur", 1, IsPlatformAdmin: false),
            new[] { "LIVRAISON_EXECUTER" });
        var droits = new DroitsLivraison(Demander: false, Affecter: false, Confirmer: true, RemettreAvecSolde: false);
        var service = new ServiceLivraisons(new FauxLivraisonRepo(), droits, session);

        var ex = await Assert.ThrowsAsync<AccesRefuseException>(
            () => service.DemanderAsync(1, 1, "Rue 1"));
        Assert.Equal("LIVRAISON_DEMANDER", ex.PermissionRequise);
        Assert.Contains("Accès refusé", ex.Message);
    }

    [Fact]
    public async Task AssignerAsync_sans_permission_leve_AccesRefuse()
    {
        var session = new SessionService(
            new UserSession(2, "x", "X", 1, IsPlatformAdmin: false),
            new[] { "LIVRAISON_EXECUTER" });
        var service = new ServiceLivraisons(new FauxLivraisonRepo(),
            new DroitsLivraison(false, false, true, false), session);

        await Assert.ThrowsAsync<AccesRefuseException>(() => service.AssignerAsync(1, 1));
    }

    [Fact]
    public async Task ConfirmerAsync_avec_permission_passe()
    {
        var session = new SessionService(
            new UserSession(3, "livreur", "Livreur", 1, IsPlatformAdmin: false),
            new[] { "LIVRAISON_EXECUTER" });
        var service = new ServiceLivraisons(new FauxLivraisonRepo(),
            new DroitsLivraison(false, false, true, false), session);

        var resultat = await service.ConfirmerAsync(1, "123456", "Client", autoriserSolde: false, motif: null);

        // Seul 'Code' est garanti sur ResultatConfirmation (cf. ServiceLivraisons.Message("OK") = succès).
        Assert.Equal("OK", resultat.Code);
    }

    // ---- Double de test ----
    private sealed class FauxLivraisonRepo : ILivraisonRepository
    {
        public Task<IReadOnlyList<LivraisonLigne>> ListerAsync(long entrepriseId, string? statut, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<LivraisonLigne>>(Array.Empty<LivraisonLigne>());
        public Task<IReadOnlyList<CommandeLivrable>> CommandesLivrablesAsync(long entrepriseId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<CommandeLivrable>>(Array.Empty<CommandeLivrable>());
        public Task<IReadOnlyList<ZoneChoix>> ZonesAsync(long entrepriseId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<ZoneChoix>>(Array.Empty<ZoneChoix>());
        public Task<IReadOnlyList<LivreurChoix>> LivreursAsync(long entrepriseId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<LivreurChoix>>(Array.Empty<LivreurChoix>());
        public Task<long> DemanderAsync(long commandeId, long zoneId, string adresse, CancellationToken ct = default)
            => Task.FromResult(1L);
        public Task<string?> AssignerAsync(long livraisonId, long livreurId, CancellationToken ct = default)
            => Task.FromResult<string?>(null);
        public Task<string> ConfirmerAsync(long livraisonId, string? code, byte[]? signature, string receptionnaire,
            bool autoriserSolde, string? motif, CancellationToken ct = default)
            => Task.FromResult("OK");
        public Task AnnulerAsync(long livraisonId, string motif, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
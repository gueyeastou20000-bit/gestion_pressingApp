using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;
using PressingManager.Core.Auth;
using PressingManager.Core.Security;

namespace PressingManager.Tests;

public class ServiceAuthentificationTests
{
    private sealed class FauxDepotUtilisateurs : IDepotUtilisateurs
    {
        public sealed class UtilisateurFictif
        {
            public long Id { get; set; }
            public string Login { get; set; } = string.Empty;
            public string NomComplet { get; set; } = string.Empty;
            public string? MotDePasseHash { get; set; }
            public long? EntrepriseId { get; set; }
            public bool EstAdminPlateforme { get; set; }
            public bool DoitChangerMotDePasse { get; set; }
            public bool Actif { get; set; } = true;
            public int Echecs { get; set; }
            public DateTimeOffset? VerrouilleJusqua { get; set; }
        }

        public readonly Dictionary<string, UtilisateurFictif> Utilisateurs = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> JournalEchecs = new();
        public readonly List<string> JournalSucces = new();

        public Task<TentativeConnexionUtilisateur?> TenterConnexionAsync(
            string login, string nomPoste, string adresseIp, System.Threading.CancellationToken cancellationToken = default)
        {
            if (!Utilisateurs.TryGetValue(login, out var u))
            {
                JournalEchecs.Add($"INCONNU:{login}");
                return Task.FromResult<TentativeConnexionUtilisateur?>(null);
            }

            if (u.VerrouilleJusqua.HasValue && u.VerrouilleJusqua.Value <= DateTimeOffset.Now)
            {
                u.VerrouilleJusqua = null;
                u.Echecs = 0;
            }

            bool estVerrouille = u.VerrouilleJusqua.HasValue && u.VerrouilleJusqua.Value > DateTimeOffset.Now;
            string? hash = (!u.Actif || estVerrouille) ? null : u.MotDePasseHash;

            var res = new TentativeConnexionUtilisateur(
                u.Id,
                u.Login,
                u.NomComplet,
                hash,
                u.EntrepriseId,
                u.EstAdminPlateforme,
                u.DoitChangerMotDePasse,
                u.Actif,
                estVerrouille,
                u.VerrouilleJusqua,
                Math.Max(0, 5 - u.Echecs));

            return Task.FromResult<TentativeConnexionUtilisateur?>(res);
        }

        public Task EnregistrerSuccesAsync(
            long utilisateurId, string login, string nomPoste, string adresseIp, System.Threading.CancellationToken cancellationToken = default)
        {
            if (Utilisateurs.TryGetValue(login, out var u))
            {
                u.Echecs = 0;
                u.VerrouilleJusqua = null;
            }
            JournalSucces.Add(login);
            return Task.CompletedTask;
        }

        public Task<(int TentativesRestantes, DateTimeOffset? VerrouilleJusqua)> EnregistrerEchecAsync(
            long utilisateurId, string login, string nomPoste, string adresseIp, System.Threading.CancellationToken cancellationToken = default)
        {
            if (Utilisateurs.TryGetValue(login, out var u))
            {
                u.Echecs++;
                if (u.Echecs >= 5)
                {
                    u.VerrouilleJusqua = DateTimeOffset.Now.AddMinutes(15);
                }
                JournalEchecs.Add($"ECHEC:{login}:{u.Echecs}");
                return Task.FromResult((Math.Max(0, 5 - u.Echecs), u.VerrouilleJusqua));
            }
            return Task.FromResult((0, (DateTimeOffset?)null));
        }

        public Task ChangerMotDePasseAsync(long utilisateurId, string nouveauHash, System.Threading.CancellationToken cancellationToken = default)
        {
            foreach (var u in Utilisateurs.Values)
            {
                if (u.Id == utilisateurId)
                {
                    u.MotDePasseHash = nouveauHash;
                    u.DoitChangerMotDePasse = false;
                }
            }
            return Task.CompletedTask;
        }

        public Task ReinitialiserMotDePasseAsync(long utilisateurId, string hashProvisoire, System.Threading.CancellationToken cancellationToken = default)
        {
            foreach (var u in Utilisateurs.Values)
            {
                if (u.Id == utilisateurId)
                {
                    u.MotDePasseHash = hashProvisoire;
                    u.DoitChangerMotDePasse = true;
                    u.Echecs = 0;
                    u.VerrouilleJusqua = null;
                }
            }
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Connexion_reussie_avec_bon_mot_de_passe_pbkdf2()
    {
        var faux = new FauxDepotUtilisateurs();
        var hash = HacheurMotDePasse.Hacher("Secret123!");
        faux.Utilisateurs["aicha"] = new FauxDepotUtilisateurs.UtilisateurFictif
        {
            Id = 10,
            Login = "aicha",
            NomComplet = "Aïcha Ndiaye",
            MotDePasseHash = hash,
            EntrepriseId = 1,
            Actif = true
        };

        var service = new ServiceAuthentification(faux);
        var result = await service.LoginAsync("aicha", "Secret123!");

        Assert.Equal(AuthStatus.Success, result.Status);
        Assert.NotNull(result.Session);
        Assert.Equal(10, result.Session.UserId);
        Assert.Equal("aicha", result.Session.UserName);
        Assert.Contains("aicha", faux.JournalSucces);
    }

    [Fact]
    public async Task Mauvais_mot_de_passe_et_identifiant_inconnu_affichent_le_meme_message()
    {
        var faux = new FauxDepotUtilisateurs();
        faux.Utilisateurs["aicha"] = new FauxDepotUtilisateurs.UtilisateurFictif
        {
            Id = 10,
            Login = "aicha",
            NomComplet = "Aïcha",
            MotDePasseHash = HacheurMotDePasse.Hacher("Secret123!"),
            Actif = true
        };

        var service = new ServiceAuthentification(faux);

        // Identifiant inconnu
        var resInconnu = await service.LoginAsync("inconnu", "NimporteQuoi");
        Assert.Equal(AuthStatus.InvalidCredentials, resInconnu.Status);

        // Mauvais mot de passe
        var resMauvais = await service.LoginAsync("aicha", "FauxMotDePasse");
        Assert.Equal(AuthStatus.InvalidCredentials, resMauvais.Status);
        Assert.StartsWith(ServiceAuthentification.MessageIdentifiantsInvalides, resMauvais.Message);
    }

    [Fact]
    public async Task Cinq_echecs_consecutifs_declenchent_un_verrouillage()
    {
        var faux = new FauxDepotUtilisateurs();
        faux.Utilisateurs["aicha"] = new FauxDepotUtilisateurs.UtilisateurFictif
        {
            Id = 10,
            Login = "aicha",
            NomComplet = "Aïcha",
            MotDePasseHash = HacheurMotDePasse.Hacher("Secret123!"),
            Actif = true
        };

        var service = new ServiceAuthentification(faux);

        for (int i = 1; i <= 4; i++)
        {
            var res = await service.LoginAsync("aicha", "Mauvais");
            Assert.Equal(AuthStatus.InvalidCredentials, res.Status);
        }

        // 5ème échec -> Verrouillage
        var res5 = await service.LoginAsync("aicha", "Mauvais");
        Assert.Equal(AuthStatus.AccountLocked, res5.Status);
        Assert.NotNull(res5.LockedUntil);

        // Tentative suivante alors que verrouillé
        var resVerrouille = await service.LoginAsync("aicha", "Secret123!");
        Assert.Equal(AuthStatus.AccountLocked, resVerrouille.Status);
    }

    [Fact]
    public async Task Compte_inactif_est_refuse_avec_message_specifique()
    {
        var faux = new FauxDepotUtilisateurs();
        faux.Utilisateurs["aicha"] = new FauxDepotUtilisateurs.UtilisateurFictif
        {
            Id = 10,
            Login = "aicha",
            NomComplet = "Aïcha",
            MotDePasseHash = HacheurMotDePasse.Hacher("Secret123!"),
            Actif = false
        };

        var service = new ServiceAuthentification(faux);
        var res = await service.LoginAsync("aicha", "Secret123!");

        Assert.Equal(AuthStatus.AccountDisabled, res.Status);
        Assert.Equal(ServiceAuthentification.MessageCompteInactif, res.Message);
    }

    [Fact]
    public async Task Changement_mot_de_passe_refuse_moins_de_8_caracteres()
    {
        var faux = new FauxDepotUtilisateurs();
        var service = new ServiceAuthentification(faux);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.ChangerMotDePasseAsync(1, "Ancien", "Court"));
    }
}

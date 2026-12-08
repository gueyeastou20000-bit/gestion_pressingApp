using System.Collections.ObjectModel;
using PressingManager.App.Common;
using PressingManager.App.Services;
using PressingManager.Core.Licences;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Organisation;

namespace PressingManager.App.ViewModels;

public sealed class GestionPersonnelViewModel : PageViewModel
{
    private Agence? _agence;
    private Employe? _selection;
    private Role? _roleAAttribuer;
    private RoleEmploye? _roleSelectionne;
    private StatutLicence _licence = StatutLicence.DefautEssai(SessionApp.Contexte?.EntrepriseId ?? 0);
    private bool _proprietaire;
    private bool _selectionEstGerant;
    private bool _migrationPersonnelDisponible = true;
    private string _login = "";
    private string _nom = "";
    private string _prenom = "";
    private string _email = "";
    private string _telephone = "";

    public GestionPersonnelViewModel()
    {
        CreerEmployeCommand = new RelayCommand(CreerEmployeAsync);
        AttribuerRoleCommand = new RelayCommand(AttribuerRoleAsync);
        RetirerRoleCommand = new RelayCommand<RoleEmploye>(RetirerRoleAsync,
            r => PeutGererSelection && r.Code != RolesSysteme.Proprietaire);
        BasculerActifCommand = new RelayCommand(BasculerActifAsync);
        ReinitialiserMotDePasseCommand = new RelayCommand(ReinitialiserMotDePasseAsync);
        ActualiserCommand = new RelayCommand(ChargerPersonnelAsync);
    }

    public ObservableCollection<Agence> Agences { get; } = new();
    public ObservableCollection<Employe> Employes { get; } = new();
    public ObservableCollection<Role> RolesAttribuables { get; } = new();
    public ObservableCollection<Role> RolesDisponibles { get; } = new();
    public ObservableCollection<RoleEmploye> RolesEmploye { get; } = new();

    public bool Proprietaire
    {
        get => _proprietaire;
        private set { if (SetProperty(ref _proprietaire, value)) { OnPropertyChanged(nameof(PeutGererSelection)); OnPropertyChanged(nameof(ConseilGerant)); } }
    }

    public string ConseilGerant => Proprietaire
        ? "Vous pouvez créer, modifier les rôles et désactiver les gérants de l’entreprise."
        : "Vous gérez le personnel de cette agence. Les comptes gérants restent administrés par le propriétaire.";
    public bool MigrationPersonnelDisponible
    {
        get => _migrationPersonnelDisponible;
        private set { if (SetProperty(ref _migrationPersonnelDisponible, value)) OnPropertyChanged(nameof(ConseilMigration)); }
    }
    public string ConseilMigration => MigrationPersonnelDisponible ? "" : "La fonction roles_attribuables est introuvable pour la connexion actuelle. La migration a peut-être été appliquée à une autre base, ou le compte SQL de l’application n’a pas EXECUTE. Vérifiez PRESSING_CONNECTION et schema_version dans cette base.";

    public Agence? AgenceSelectionnee
    {
        get => _agence;
        set
        {
            if (!SetProperty(ref _agence, value) || value is null) return;
            _ = ChargerPersonnelAsync();
        }
    }

    public Employe? EmployeSelectionne
    {
        get => _selection;
        set
        {
            if (!SetProperty(ref _selection, value)) return;
            OnPropertyChanged(nameof(PeutGererSelection));
            OnPropertyChanged(nameof(PeutDesactiverSelection));
            OnPropertyChanged(nameof(ActionActifLibelle));
            OnPropertyChanged(nameof(EtatSelection));
            _roleSelectionne = null;
            OnPropertyChanged(nameof(RoleSelectionne));
            if (value is null)
            {
                RolesEmploye.Clear();
                SelectionEstGerant = false;
                RecalculerRolesDisponibles();
                return;
            }
            SelectionEstGerant = value.Roles?.Contains("gérant", StringComparison.OrdinalIgnoreCase) == true;
            _ = ChargerRolesEmployeAsync(value);
        }
    }

    public Role? RoleAAttribuer
    {
        get => _roleAAttribuer;
        set => SetProperty(ref _roleAAttribuer, value);
    }

    public RoleEmploye? RoleSelectionne
    {
        get => _roleSelectionne;
        set => SetProperty(ref _roleSelectionne, value);
    }

    public bool SelectionEstGerant
    {
        get => _selectionEstGerant;
        private set
        {
            if (!SetProperty(ref _selectionEstGerant, value)) return;
            OnPropertyChanged(nameof(PeutGererSelection));
        }
    }

    public bool PeutGererSelection => EmployeSelectionne is not null && (Proprietaire || !SelectionEstGerant);
    public bool PeutDesactiverSelection => PeutGererSelection && EmployeSelectionne?.UtilisateurId != SessionApp.Contexte?.UtilisateurId;
    public string ActionActifLibelle => EmployeSelectionne?.Actif == true ? "Désactiver le compte" : "Réactiver le compte";
    public string EtatSelection => EmployeSelectionne?.Actif == true ? "Compte actif" : "Compte désactivé";

    public string ResumeLicenceEmployes => $"Licence {_licence.TypeLicence} · {_licence.ResumeEmployes}";
    public bool PeutAjouterEmploye => ReglesLicence.VerifierCreationEmploye(_licence).Autorise;
    public string MessageLimiteLicence => ReglesLicence.VerifierCreationEmploye(_licence).Raison ?? "";
    public bool ALimiteLicenceAtteinte => !PeutAjouterEmploye;

    public string Login { get => _login; set => SetProperty(ref _login, value); }
    public string Nom { get => _nom; set => SetProperty(ref _nom, value); }
    public string Prenom { get => _prenom; set => SetProperty(ref _prenom, value); }
    public string Email { get => _email; set => SetProperty(ref _email, value); }
    public string Telephone { get => _telephone; set => SetProperty(ref _telephone, value); }

    public RelayCommand CreerEmployeCommand { get; }
    public RelayCommand AttribuerRoleCommand { get; }
    public RelayCommand<RoleEmploye> RetirerRoleCommand { get; }
    public RelayCommand BasculerActifCommand { get; }
    public RelayCommand ReinitialiserMotDePasseCommand { get; }
    public RelayCommand ActualiserCommand { get; }

    public override async Task ChargerAsync()
    {
        if (!SessionApp.A(Permissions.UtilisateurGerer))
        {
            AfficherErreur("Votre rôle ne permet pas de gérer le personnel.");
            return;
        }

        try
        {
            Proprietaire = await SessionApp.EstProprietaireAsync();
            Agences.Clear();
            foreach (var agence in await SessionApp.AgencesPossiblesAsync()) Agences.Add(agence);
            var agenceInitiale = Agences.FirstOrDefault(a => a.Id == SessionApp.AgenceTravail?.Id)
                ?? Agences.FirstOrDefault();
            if (agenceInitiale is not null)
            {
                _agence = agenceInitiale;
                OnPropertyChanged(nameof(AgenceSelectionnee));
                await ChargerPersonnelAsync();
            }
            else AfficherErreur("Aucune agence accessible pour la gestion du personnel.");
        }
        catch (Exception ex) { AfficherErreur("Chargement impossible : " + ex.Message); }
    }

    private async Task ChargerPersonnelAsync()
    {
        if (AgenceSelectionnee is not { } agence) return;
        await ExecuterAsync(async () =>
        {
            var selectionId = EmployeSelectionne?.UtilisateurId;
            try
            {
                RolesAttribuables.Clear();
                foreach (var role in await SessionApp.Organisation.ListerRolesAttribuablesAsync(agence.Id))
                    if (role.Code is not RolesSysteme.AdminPlateforme and not RolesSysteme.Proprietaire)
                        RolesAttribuables.Add(role);
                MigrationPersonnelDisponible = true;
            }
            catch (Npgsql.PostgresException ex) when (ex.SqlState == Npgsql.PostgresErrorCodes.UndefinedFunction &&
                ex.MessageText.Contains("roles_attribuables", StringComparison.OrdinalIgnoreCase))
            {
                RolesAttribuables.Clear();
                foreach (var role in await SessionApp.Organisation.ListerRolesAttribuablesCompatAsync(agence.Id))
                if (role.Code is not RolesSysteme.AdminPlateforme and not RolesSysteme.Proprietaire)
                    RolesAttribuables.Add(role);
                MigrationPersonnelDisponible = false;
            }

            var liste = await SessionApp.Organisation.ListerEmployesAsync(agence.Id);
            Employes.Clear();
            foreach (var employe in liste) Employes.Add(employe);
            EmployeSelectionne = Employes.FirstOrDefault(e => e.UtilisateurId == selectionId)
                ?? Employes.FirstOrDefault();
            RecalculerRolesDisponibles();
            await ActualiserLicenceAsync();
            if (!MigrationPersonnelDisponible) Erreur = null;
        });
    }

    private async Task ActualiserLicenceAsync()
    {
        try
        {
            _licence = await SessionApp.Licences.LireStatutCourantAsync();
            OnPropertyChanged(nameof(ResumeLicenceEmployes));
            OnPropertyChanged(nameof(PeutAjouterEmploye));
            OnPropertyChanged(nameof(MessageLimiteLicence));
            OnPropertyChanged(nameof(ALimiteLicenceAtteinte));
        }
        catch { }
    }

    private async Task ChargerRolesEmployeAsync(Employe employe)
    {
        if (AgenceSelectionnee is not { } agence) return;
        try
        {
            List<RoleEmploye> roles;
            try { roles = await SessionApp.Organisation.ListerRolesEmployeAsync(employe.UtilisateurId, agence.Id); }
            catch (Npgsql.PostgresException ex) when (ex.SqlState == Npgsql.PostgresErrorCodes.UndefinedFunction &&
                ex.MessageText.Contains("employe_roles_lister", StringComparison.OrdinalIgnoreCase))
            {
                MigrationPersonnelDisponible = false;
                roles = await SessionApp.Organisation.ListerRolesEmployeCompatAsync(employe.UtilisateurId, agence.Id);
            }
            if (EmployeSelectionne?.UtilisateurId != employe.UtilisateurId) return;
            RolesEmploye.Clear();
            foreach (var role in roles) RolesEmploye.Add(role);
            SelectionEstGerant = roles.Any(r => r.Code == RolesSysteme.Gerant);
            OnPropertyChanged(nameof(PeutGererSelection));
            OnPropertyChanged(nameof(PeutDesactiverSelection));
            OnPropertyChanged(nameof(ActionActifLibelle));
            OnPropertyChanged(nameof(EtatSelection));
            RecalculerRolesDisponibles();
            if (!MigrationPersonnelDisponible) Erreur = null;
        }
        catch (Exception ex) { AfficherErreur("Lecture des rôles impossible : " + ex.Message); }
    }

    private async Task CreerEmployeAsync()
    {
        await ActualiserLicenceAsync();
        var verifLicence = ReglesLicence.VerifierCreationEmploye(_licence);
        if (!verifLicence.Autorise)
        {
            AfficherErreur(verifLicence.Raison!);
            return;
        }
        if (AgenceSelectionnee is not { } agence || RoleAAttribuer is not { } role)
        {
            AfficherErreur("Choisissez une agence et un rôle pour le nouveau compte.");
            return;
        }
        if (string.IsNullOrWhiteSpace(Login) || string.IsNullOrWhiteSpace(Nom))
        {
            AfficherErreur("L’identifiant et le nom sont obligatoires.");
            return;
        }
        EmployeCree? resultat = null;
        var ok = await ExecuterAsync(async () =>
        {
            resultat = await SessionApp.Organisation.CreerEmployeAsync(Login.Trim(), Nom.Trim(), Prenom,
                Email, Telephone, agence.Id, role.Id, poste: role.Libelle);
            await ChargerPersonnelAsync();
            EmployeSelectionne = Employes.FirstOrDefault(e => e.UtilisateurId == resultat.UtilisateurId);
        });
        if (!ok || resultat is null) return;

        var identifiant = Login.Trim();
        Login = Nom = Prenom = Email = Telephone = "";
        AfficherInfo($"Compte « {identifiant} » créé dans {agence.Code}. Mot de passe provisoire à transmettre à la personne : {resultat.MotDePasseProvisoire}. Il devra être changé à la première connexion.");
    }

    private async Task AttribuerRoleAsync()
    {
        if (EmployeSelectionne is not { } employe || AgenceSelectionnee is not { } agence || RoleAAttribuer is not { } role) return;
        if (!PeutGererSelection) { AfficherErreur("Seul le propriétaire peut gérer les rôles d’un gérant."); return; }
        await ExecuterAsync(async () =>
        {
            await SessionApp.Organisation.AttribuerRoleAsync(employe.UtilisateurId, role.Id, agence.Id);
            await ChargerRolesEmployeAsync(employe);
            await ActualiserEmployeSelectionneAsync(employe.UtilisateurId);
        }, $"Rôle « {role.Libelle} » attribué dans {agence.Code}.");
    }

    private async Task RetirerRoleAsync(RoleEmploye role)
    {
        if (EmployeSelectionne is not { } employe) return;
        if (!PeutGererSelection) { AfficherErreur("Seul le propriétaire peut gérer les rôles d’un gérant."); return; }
        await ExecuterAsync(async () =>
        {
            await SessionApp.Organisation.RetirerRoleAsync(employe.UtilisateurId, role.RoleId, role.AgenceId);
            await ChargerRolesEmployeAsync(employe);
            await ActualiserEmployeSelectionneAsync(employe.UtilisateurId);
        }, $"Rôle « {role.Libelle} » retiré.");
    }

    private async Task BasculerActifAsync()
    {
        if (EmployeSelectionne is not { } employe || !PeutDesactiverSelection) return;
        var actif = !employe.Actif;
        if (actif)
        {
            await ActualiserLicenceAsync();
            var verif = ReglesLicence.VerifierCreationEmploye(_licence);
            if (!verif.Autorise)
            {
                AfficherErreur(verif.Raison!);
                return;
            }
        }
        await ExecuterAsync(async () =>
        {
            await SessionApp.Organisation.ActiverEmployeAsync(employe.UtilisateurId, actif);
            await ChargerPersonnelAsync();
        }, actif ? "Compte réactivé." : "Compte désactivé. Son historique est conservé.");
    }

    private async Task ReinitialiserMotDePasseAsync()
    {
        if (EmployeSelectionne is not { } employe || !PeutGererSelection) return;
        await ExecuterAsync(async () =>
        {
            var provisoire = await SessionApp.Organisation.ReinitialiserMotDePasseAsync(employe.UtilisateurId);
            AfficherInfo($"Nouveau mot de passe provisoire pour {employe.Identifiant} : {provisoire}. Il devra être changé à sa prochaine connexion.");
        });
    }

    private async Task ActualiserEmployeSelectionneAsync(long id)
    {
        var miseAJour = (await SessionApp.Organisation.ListerEmployesAsync(AgenceSelectionnee?.Id))
            .FirstOrDefault(e => e.UtilisateurId == id);
        var existante = Employes.FirstOrDefault(e => e.UtilisateurId == id);
        if (miseAJour is null)
        {
            if (existante is not null) Employes.Remove(existante);
            EmployeSelectionne = Employes.FirstOrDefault();
            return;
        }
        if (existante is null)
        {
            Employes.Add(miseAJour);
            EmployeSelectionne = miseAJour;
            return;
        }
        var index = Employes.IndexOf(existante);
        Employes[index] = miseAJour;
        EmployeSelectionne = miseAJour;
    }

    private void RecalculerRolesDisponibles()
    {
        RolesDisponibles.Clear();
        foreach (var role in RolesAttribuables.Where(r => !RolesEmploye.Any(a => a.RoleId == r.Id)))
            RolesDisponibles.Add(role);
        if (RoleAAttribuer is not null && !RolesDisponibles.Any(r => r.Id == RoleAAttribuer.Id)) RoleAAttribuer = null;
    }
}

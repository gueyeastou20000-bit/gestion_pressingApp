using System.Collections.ObjectModel;
using System.IO;
using Microsoft.Win32;
using PressingManager.App.Common;
using PressingManager.App.Services;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Organisation;

namespace PressingManager.App.ViewModels;

/// <summary>Choix affiché dans une liste déroulante (valeur numérique + libellé).</summary>
public sealed record ChoixNombre(int Valeur, string Libelle);

/// <summary>
/// Écran Paramètres : entreprise (identité, devise, logo), règles métier, agences, employés,
/// apparence et sécurité du poste.
/// Chaque onglet n'est actif que si l'utilisateur a le droit correspondant ; la base contrôle de toute façon.
/// </summary>
public sealed class ParametresViewModel : PageViewModel
{
    private static ParametreDepot Parametres => SessionApp.Parametres;
    private static OrganisationDepot Organisation => SessionApp.Organisation;

    // ------------------------------------------------------------------ Droits
    public bool PeutEntreprise => SessionApp.A(Permissions.EntrepriseParametrer);
    public bool PeutAgences => SessionApp.A(Permissions.AgenceGerer);
    public bool PeutEmployes => SessionApp.A(Permissions.UtilisateurGerer);

    private int _ongletActif;
    /// <summary>Onglet affiché : 0 Entreprise, 1 Règles, 2 Agences, 3 Employés, 4 Apparence, 5 Sécurité.</summary>
    public int OngletActif { get => _ongletActif; set => SetProperty(ref _ongletActif, value); }

    // ------------------------------------------------------------------ Entreprise
    private string _nom = "", _telephone = "", _email = "", _adresse = "", _numeroFiscal = "";
    private DeviseChoix? _devise;
    private bool _aLogo;

    public string Nom { get => _nom; set => SetProperty(ref _nom, value); }
    public string Telephone { get => _telephone; set => SetProperty(ref _telephone, value); }
    public string Email { get => _email; set => SetProperty(ref _email, value); }
    public string Adresse { get => _adresse; set => SetProperty(ref _adresse, value); }
    public string NumeroFiscal { get => _numeroFiscal; set => SetProperty(ref _numeroFiscal, value); }
    public ObservableCollection<DeviseChoix> Devises { get; } = new();
    public DeviseChoix? Devise { get => _devise; set => SetProperty(ref _devise, value); }
    public bool ALogo { get => _aLogo; private set { if (SetProperty(ref _aLogo, value)) OnPropertyChanged(nameof(LogoTexte)); } }
    public string LogoTexte => ALogo ? "Un logo est enregistré." : "Aucun logo enregistré.";

    public RelayCommand EnregistrerEntrepriseCommand { get; }
    public RelayCommand ChoisirLogoCommand { get; }
    public RelayCommand RetirerLogoCommand { get; }

    // ------------------------------------------------------------------ Règles métier
    private string _delaiRetrait = "", _taux = "", _pied = "", _delaiDecision = "", _delaiAvertissement = "",
        _regulierJours = "", _regulierCommandes = "", _indicatif = "";
    private bool _afficherLogo;

    public string DelaiRetrait { get => _delaiRetrait; set => SetProperty(ref _delaiRetrait, value); }
    public string TauxTaxe { get => _taux; set => SetProperty(ref _taux, value); }
    public string PiedDeRecu { get => _pied; set => SetProperty(ref _pied, value); }
    public bool AfficherLogoRecu { get => _afficherLogo; set => SetProperty(ref _afficherLogo, value); }
    public string DelaiDecision { get => _delaiDecision; set => SetProperty(ref _delaiDecision, value); }
    public string DelaiAvertissement { get => _delaiAvertissement; set => SetProperty(ref _delaiAvertissement, value); }
    public string RegulierJours { get => _regulierJours; set => SetProperty(ref _regulierJours, value); }
    public string RegulierCommandes { get => _regulierCommandes; set => SetProperty(ref _regulierCommandes, value); }
    public string Indicatif { get => _indicatif; set => SetProperty(ref _indicatif, value); }

    public RelayCommand EnregistrerReglesCommand { get; }

    // ------------------------------------------------------------------ Agences
    private Agence? _agenceSel;
    private string _agCode = "", _agNom = "", _agAdresse = "", _agTel = "", _agEmail = "", _agDevise = "";

    public ObservableCollection<Agence> Agences { get; } = new();
    public Agence? AgenceSelectionnee
    {
        get => _agenceSel;
        set
        {
            if (!SetProperty(ref _agenceSel, value)) return;
            OnPropertyChanged(nameof(AgenceExistante));
            OnPropertyChanged(nameof(CodeModifiable));
            OnPropertyChanged(nameof(ActiverAgenceTexte));
            if (value is null) return;
            AgCode = value.Code; AgNom = value.Nom; AgAdresse = value.Adresse ?? ""; AgTel = value.Telephone ?? "";
            AgEmail = value.Email ?? ""; AgDevise = value.DeviseCode ?? "";
        }
    }
    public bool AgenceExistante => AgenceSelectionnee is not null;
    public bool CodeModifiable => AgenceSelectionnee is null; // le code figure dans les numéros déjà émis
    public string ActiverAgenceTexte => AgenceSelectionnee?.Actif == false ? "Réactiver l'agence" : "Désactiver l'agence";
    public string AgCode { get => _agCode; set => SetProperty(ref _agCode, value); }
    public string AgNom { get => _agNom; set => SetProperty(ref _agNom, value); }
    public string AgAdresse { get => _agAdresse; set => SetProperty(ref _agAdresse, value); }
    public string AgTel { get => _agTel; set => SetProperty(ref _agTel, value); }
    public string AgEmail { get => _agEmail; set => SetProperty(ref _agEmail, value); }
    public string AgDevise { get => _agDevise; set => SetProperty(ref _agDevise, value); }

    public RelayCommand NouvelleAgenceCommand { get; }
    public RelayCommand EnregistrerAgenceCommand { get; }
    public RelayCommand ActiverAgenceCommand { get; }

    // ------------------------------------------------------------------ Employés
    private Employe? _employeSel;
    private string _emLogin = "", _emNom = "", _emPrenom = "", _emEmail = "", _emTel = "", _emPoste = "", _emMatricule = "";
    private Agence? _emAgence;
    private Role? _emRole;

    public ObservableCollection<Employe> Employes { get; } = new();
    public ObservableCollection<Role> Roles { get; } = new();
    public Employe? EmployeSelectionne
    {
        get => _employeSel;
        set { if (SetProperty(ref _employeSel, value)) OnPropertyChanged(nameof(ActiverEmployeTexte)); }
    }
    public string ActiverEmployeTexte => EmployeSelectionne?.Actif == false ? "Réactiver l'employé" : "Désactiver l'employé";
    public string EmLogin { get => _emLogin; set => SetProperty(ref _emLogin, value); }
    public string EmNom { get => _emNom; set => SetProperty(ref _emNom, value); }
    public string EmPrenom { get => _emPrenom; set => SetProperty(ref _emPrenom, value); }
    public string EmEmail { get => _emEmail; set => SetProperty(ref _emEmail, value); }
    public string EmTel { get => _emTel; set => SetProperty(ref _emTel, value); }
    public string EmPoste { get => _emPoste; set => SetProperty(ref _emPoste, value); }
    public string EmMatricule { get => _emMatricule; set => SetProperty(ref _emMatricule, value); }
    public Agence? EmAgence { get => _emAgence; set => SetProperty(ref _emAgence, value); }
    public Role? EmRole { get => _emRole; set => SetProperty(ref _emRole, value); }

    public RelayCommand CreerEmployeCommand { get; }
    public RelayCommand ActiverEmployeCommand { get; }
    public RelayCommand ReinitialiserMotDePasseCommand { get; }

    // ------------------------------------------------------------------ Apparence (préférences de ce poste)
    public ObservableCollection<string> ThemesDisponibles { get; } = new() { "Clair", "Sombre" };

    private string _themeChoisi = "Clair";
    private bool _chargementPreferences;
    /// <summary>Le thème est appliqué et enregistré dès que l'on change le choix.</summary>
    public string ThemeChoisi
    {
        get => _themeChoisi;
        set
        {
            if (!SetProperty(ref _themeChoisi, value) || _chargementPreferences) return;
            var sombre = value == "Sombre";
            PreferencesLocales.Actuelles.ThemeSombre = sombre;
            PreferencesLocales.Enregistrer();
            ThemeService.Appliquer(sombre);
        }
    }

    // ------------------------------------------------------------------ Sécurité (préférences de ce poste)
    public ObservableCollection<ChoixNombre> DelaisInactivite { get; } = new()
    {
        new(0, "Jamais"), new(5, "5 minutes"), new(15, "15 minutes"), new(30, "30 minutes")
    };

    private ChoixNombre? _inactiviteChoisie;
    public ChoixNombre? InactiviteChoisie { get => _inactiviteChoisie; set => SetProperty(ref _inactiviteChoisie, value); }

    public RelayCommand EnregistrerSecuriteCommand { get; }

    public ParametresViewModel()
    {
        EnregistrerEntrepriseCommand = new RelayCommand(EnregistrerEntrepriseAsync);
        ChoisirLogoCommand = new RelayCommand(ChoisirLogoAsync);
        RetirerLogoCommand = new RelayCommand(RetirerLogoAsync);
        EnregistrerReglesCommand = new RelayCommand(EnregistrerReglesAsync);
        NouvelleAgenceCommand = new RelayCommand(NouvelleAgence);
        EnregistrerAgenceCommand = new RelayCommand(EnregistrerAgenceAsync);
        ActiverAgenceCommand = new RelayCommand(ActiverAgenceAsync, () => AgenceSelectionnee is not null);
        CreerEmployeCommand = new RelayCommand(CreerEmployeAsync);
        ActiverEmployeCommand = new RelayCommand(ActiverEmployeAsync, () => EmployeSelectionne is not null);
        ReinitialiserMotDePasseCommand = new RelayCommand(ReinitialiserMotDePasseAsync, () => EmployeSelectionne is not null);
        EnregistrerSecuriteCommand = new RelayCommand(EnregistrerSecurite);

        // Apparence et Sécurité sont toujours accessibles : elles ne concernent que ce poste.
        _ongletActif = PeutEntreprise ? 0 : PeutAgences ? 2 : PeutEmployes ? 3 : 4;
        ChargerPreferencesLocales();
    }

    public override async Task ChargerAsync()
    {
        await ExecuterAsync(async () =>
        {
            if (PeutEntreprise)
            {
                var devises = await Parametres.ListerDevisesAsync();
                Devises.Clear();
                foreach (var d in devises) Devises.Add(d);

                var infos = await Parametres.LireEntrepriseAsync();
                if (infos is not null)
                {
                    Nom = infos.Nom; Telephone = infos.Telephone ?? ""; Email = infos.Email ?? "";
                    Adresse = infos.Adresse ?? ""; NumeroFiscal = infos.NumeroFiscal ?? ""; ALogo = infos.ALogo;
                    Devise = Devises.FirstOrDefault(d => d.Code == infos.DeviseCode);
                }
                await ChargerReglesAsync();
            }
            if (PeutAgences || PeutEmployes) await ChargerAgencesAsync();
            if (PeutEmployes)
            {
                var roles = await Organisation.ListerRolesAsync();
                Roles.Clear();
                foreach (var r in roles) Roles.Add(r);
                await ChargerEmployesAsync();
            }
        });
    }

    // ------------------------------------------------------------------ Entreprise : actions

    private async Task EnregistrerEntrepriseAsync()
    {
        await ExecuterAsync(() => Parametres.EnregistrerEntrepriseAsync(Nom, Telephone, Email, Adresse, NumeroFiscal, Devise?.Code),
            "Informations de l'entreprise enregistrées.");
    }

    private async Task ChoisirLogoAsync()
    {
        var dialogue = new OpenFileDialog { Title = "Choisir le logo", Filter = "Images PNG ou JPEG|*.png;*.jpg;*.jpeg" };
        if (dialogue.ShowDialog() != true) return;
        var info = new FileInfo(dialogue.FileName);
        if (info.Length > 512_000) { AfficherErreur("Le logo ne doit pas dépasser 512 Ko."); return; }
        var octets = await File.ReadAllBytesAsync(dialogue.FileName);
        if (await ExecuterAsync(() => Parametres.DefinirLogoAsync(octets), "Logo enregistré.")) ALogo = true;
    }

    private async Task RetirerLogoAsync()
    {
        if (await ExecuterAsync(() => Parametres.DefinirLogoAsync(null), "Logo retiré.")) ALogo = false;
    }

    // ------------------------------------------------------------------ Règles métier : actions

    private async Task ChargerReglesAsync()
    {
        var p = await Parametres.LireParametresAsync();
        DelaiRetrait = p[ClesParametre.DelaiRetraitJours];
        TauxTaxe = p[ClesParametre.TauxTaxe];
        PiedDeRecu = p[ClesParametre.PiedDeRecu];
        AfficherLogoRecu = string.Equals(p[ClesParametre.AfficherLogo], "true", StringComparison.OrdinalIgnoreCase);
        DelaiDecision = p[ClesParametre.DelaiDecisionNonReclame];
        DelaiAvertissement = p[ClesParametre.DelaiDernierAvertissement];
        RegulierJours = p[ClesParametre.ClientRegulierJours];
        RegulierCommandes = p[ClesParametre.ClientRegulierCommandes];
        Indicatif = p[ClesParametre.IndicatifPays];
    }

    private async Task EnregistrerReglesAsync()
    {
        await ExecuterAsync(async () =>
        {
            await Parametres.EnregistrerParametreAsync(ClesParametre.DelaiRetraitJours, DelaiRetrait);
            await Parametres.EnregistrerParametreAsync(ClesParametre.TauxTaxe, TauxTaxe);
            await Parametres.EnregistrerParametreAsync(ClesParametre.PiedDeRecu, PiedDeRecu ?? "");
            await Parametres.EnregistrerParametreAsync(ClesParametre.AfficherLogo, AfficherLogoRecu ? "true" : "false");
            await Parametres.EnregistrerParametreAsync(ClesParametre.DelaiDecisionNonReclame, DelaiDecision);
            await Parametres.EnregistrerParametreAsync(ClesParametre.DelaiDernierAvertissement, DelaiAvertissement);
            await Parametres.EnregistrerParametreAsync(ClesParametre.ClientRegulierJours, RegulierJours);
            await Parametres.EnregistrerParametreAsync(ClesParametre.ClientRegulierCommandes, RegulierCommandes);
            await Parametres.EnregistrerParametreAsync(ClesParametre.IndicatifPays, Indicatif);
        }, "Règles métier enregistrées.");
    }

    // ------------------------------------------------------------------ Agences : actions

    private async Task ChargerAgencesAsync()
    {
        var agences = await Organisation.ListerAgencesAsync(inclureInactives: true);
        Agences.Clear();
        foreach (var a in agences) Agences.Add(a);
    }

    private void NouvelleAgence()
    {
        AgenceSelectionnee = null;
        AgCode = AgNom = AgAdresse = AgTel = AgEmail = "";
        AgDevise = SessionApp.Devise;
    }

    private async Task EnregistrerAgenceAsync()
    {
        var idSelection = AgenceSelectionnee?.Id;
        long idEnregistre = 0;
        var ok = await ExecuterAsync(async () =>
            idEnregistre = await Organisation.EnregistrerAgenceAsync(idSelection, AgCode, AgNom, AgAdresse, AgTel, AgEmail,
                string.IsNullOrWhiteSpace(AgDevise) ? null : AgDevise),
            "Agence enregistrée.");
        if (!ok) return;
        await ExecuterSansEffacerAsync(ChargerAgencesAsync);
        AgenceSelectionnee = Agences.FirstOrDefault(a => a.Id == idEnregistre);
    }

    private async Task ActiverAgenceAsync()
    {
        var agence = AgenceSelectionnee;
        if (agence is null) return;
        var ok = await ExecuterAsync(() => Organisation.ActiverAgenceAsync(agence.Id, !agence.Actif),
            agence.Actif ? "Agence désactivée." : "Agence réactivée.");
        if (!ok) return;
        await ExecuterSansEffacerAsync(ChargerAgencesAsync);
        AgenceSelectionnee = Agences.FirstOrDefault(a => a.Id == agence.Id);
    }

    // ------------------------------------------------------------------ Employés : actions

    private async Task ChargerEmployesAsync()
    {
        var employes = await Organisation.ListerEmployesAsync(null);
        Employes.Clear();
        foreach (var e in employes) Employes.Add(e);
    }

    private async Task CreerEmployeAsync()
    {
        if (EmAgence is null || EmRole is null) { AfficherErreur("Choisissez une agence et un rôle."); return; }
        EmployeCree? cree = null;
        var ok = await ExecuterAsync(async () =>
            cree = await Organisation.CreerEmployeAsync(EmLogin, EmNom, NullSiVide(EmPrenom), NullSiVide(EmEmail),
                NullSiVide(EmTel), EmAgence.Id, EmRole.Id, NullSiVide(EmMatricule), NullSiVide(EmPoste)));
        if (!ok || cree is null) return;
        AfficherInfo($"Employé créé. Mot de passe provisoire à lui remettre (affiché une seule fois) : {cree.MotDePasseProvisoire}");
        EmLogin = EmNom = EmPrenom = EmEmail = EmTel = EmPoste = EmMatricule = "";
        await ExecuterSansEffacerAsync(ChargerEmployesAsync);
    }

    private async Task ActiverEmployeAsync()
    {
        var employe = EmployeSelectionne;
        if (employe is null) return;
        var ok = await ExecuterAsync(() => Organisation.ActiverEmployeAsync(employe.UtilisateurId, !employe.Actif),
            employe.Actif ? "Employé désactivé." : "Employé réactivé.");
        if (ok) await ExecuterSansEffacerAsync(ChargerEmployesAsync);
    }

    private async Task ReinitialiserMotDePasseAsync()
    {
        var employe = EmployeSelectionne;
        if (employe is null) return;
        string? provisoire = null;
        var ok = await ExecuterAsync(async () => provisoire = await Organisation.ReinitialiserMotDePasseAsync(employe.UtilisateurId));
        if (ok && provisoire is not null)
            AfficherInfo($"Nouveau mot de passe provisoire de {employe.NomComplet} (affiché une seule fois) : {provisoire}");
    }

    // ------------------------------------------------------------------ Apparence et Sécurité : actions

    private void ChargerPreferencesLocales()
    {
        var p = PreferencesLocales.Actuelles;
        _chargementPreferences = true;
        ThemeChoisi = p.ThemeSombre ? "Sombre" : "Clair";
        _chargementPreferences = false;
        InactiviteChoisie = DelaisInactivite.FirstOrDefault(d => d.Valeur == p.InactiviteMinutes) ?? DelaisInactivite[0];
    }

    private void EnregistrerSecurite()
    {
        PreferencesLocales.Actuelles.InactiviteMinutes = InactiviteChoisie?.Valeur ?? 0;
        PreferencesLocales.Enregistrer();
        AfficherInfo("Réglage de sécurité enregistré pour ce poste. Il s'appliquera à la prochaine connexion.");
    }

    // ------------------------------------------------------------------ Outils

    private static string? NullSiVide(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Recharge une liste après une action réussie sans effacer le message de réussite affiché.</summary>
    private async Task ExecuterSansEffacerAsync(Func<Task> chargement)
    {
        var info = Info;
        if (await ExecuterAsync(chargement) && info is not null) AfficherInfo(info);
    }
}
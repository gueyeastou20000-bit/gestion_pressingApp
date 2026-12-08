using System.Collections.ObjectModel;
using System.IO;
using Microsoft.Win32;
using PressingManager.App.Common;
using PressingManager.App.Services;
using PressingManager.Core.IA;
using PressingManager.Core.Licences;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.IA;
using PressingManager.Infrastructure.Licences;
using PressingManager.Infrastructure.Organisation;

namespace PressingManager.App.ViewModels;

/// <summary>Choix affiché dans une liste déroulante (valeur numérique + libellé).</summary>
public sealed record ChoixNombre(int Valeur, string Libelle);

/// <summary>
/// Écran Paramètres : entreprise (identité, devise, logo), règles métier, agences, employés,
/// apparence, sécurité du poste, assistant IA et licence d'abonnement.
/// Chaque onglet n'est actif que si l'utilisateur a le droit correspondant ; la base contrôle de toute façon.
/// </summary>
public sealed class ParametresViewModel : PageViewModel
{
    private static ParametreDepot Parametres => SessionApp.Parametres;
    private static OrganisationDepot Organisation => SessionApp.Organisation;
    private static ConfigurationIaDepot ConfigIaDepot => SessionApp.ConfigurationIa;
    private static LicenceDepot Licences => SessionApp.Licences;

    // ------------------------------------------------------------------ Droits
    public bool PeutEntreprise => SessionApp.A(Permissions.EntrepriseParametrer);
    public bool PeutAgences => SessionApp.A(Permissions.AgenceGerer);
    public bool PeutEmployes => SessionApp.A(Permissions.UtilisateurGerer);

    private int _ongletActif;
    /// <summary>Onglet affiché : 0 Entreprise, 1 Règles, 2 Agences, 3 Employés, 4 Apparence, 5 Sécurité, 6 Assistant IA, 7 Licence.</summary>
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

    // ------------------------------------------------------------------ Assistant IA (Local Qwen 3.5 2B & En ligne Gemini)
    public IReadOnlyList<ChoixModeIa> ModesIa { get; } = new[]
    {
        new ChoixModeIa(ModeFournisseurIa.Auto, "Auto (Gemini puis Local)"),
        new ChoixModeIa(ModeFournisseurIa.Local, "Local uniquement (Qwen 3.5 2B)"),
        new ChoixModeIa(ModeFournisseurIa.Gemini, "En ligne uniquement (Google Gemini)")
    };

    private ChoixModeIa _iaModeChoisi;
    private string _iaOllamaUrl = "http://localhost:11434";
    private string _iaModeleLocal = "qwen3.5:2b-q4_K_M";
    private string _iaModeleGemini = ConfigurationIa.ModeleGeminiDefaut;
    private string _iaCleApiGemini = "";
    private bool _iaThinkingActif;
    private int _iaLimiteContexte = 25000;
    private string _iaTemperature = "0.25";
    private string _iaStatutTest = "Non testé";

    public ChoixModeIa IaModeChoisi { get => _iaModeChoisi; set => SetProperty(ref _iaModeChoisi, value); }
    public string IaOllamaUrl { get => _iaOllamaUrl; set => SetProperty(ref _iaOllamaUrl, value); }
    public string IaModeleLocal { get => _iaModeleLocal; set => SetProperty(ref _iaModeleLocal, value); }
    public string IaModeleGemini { get => _iaModeleGemini; set => SetProperty(ref _iaModeleGemini, value); }
    public string IaCleApiGemini { get => _iaCleApiGemini; set => SetProperty(ref _iaCleApiGemini, value); }
    public bool IaThinkingActif { get => _iaThinkingActif; set => SetProperty(ref _iaThinkingActif, value); }
    public int IaLimiteContexte
    {
        get => _iaLimiteContexte;
        set
        {
            if (SetProperty(ref _iaLimiteContexte, Math.Clamp(value, ReglesLicence.ContexteMin, ReglesLicence.ContexteMax)))
                OnPropertyChanged(nameof(IaContexteEffectifTexte));
        }
    }
    public string IaContexteEffectifTexte =>
        $"Fenêtre demandée : {IaLimiteContexte:N0} tokens · Plafond licence {_statutLicence.TypeLicence} : {ReglesLicence.ClamperContexte(IaLimiteContexte, _statutLicence):N0} tokens";
    public string IaTemperature { get => _iaTemperature; set => SetProperty(ref _iaTemperature, value); }
    public string IaStatutTest { get => _iaStatutTest; private set => SetProperty(ref _iaStatutTest, value); }

    public RelayCommand EnregistrerIaCommand { get; }
    public RelayCommand TesterOllamaCommand { get; }

    // ------------------------------------------------------------------ Licence & Abonnement (FREE / MAX / PREMIUM)
    private StatutLicence _statutLicence = StatutLicence.DefautEssai(SessionApp.Contexte?.EntrepriseId ?? 0);
    private string _quantiteRecharge = "100";
    private string _referenceRecharge = "";
    private string _cleActivationLicence = "";

    public ObservableCollection<RechargeCreditsIa> RechargesCredits { get; } = new();
    public string ResumeLicenceEmployes => $"Licence {_statutLicence.TypeLicence} · {_statutLicence.ResumeEmployes}";
    public string LicencePlanTitre => $"Plan actuel : {_statutLicence.LibellePlan}";
    public string LicenceEtatBadge => $"État : {_statutLicence.Etat}" +
        (_statutLicence.DateFin is { } df ? $" · Échéance : {df:dd/MM/yyyy}" : " · Sans expiration");
    public string LicenceAgencesResume => _statutLicence.NbAgencesMax is null
        ? $"{_statutLicence.NbAgencesActives} agence(s) active(s) (illimité)"
        : $"{_statutLicence.NbAgencesActives} / {_statutLicence.NbAgencesMax} agences actives";
    public string LicenceEmployesResume => _statutLicence.ResumeEmployes;
    public string LicenceMessagesResume => _statutLicence.ResumeMessagesIa;
    public string LicenceContexteResume => $"Contexte IA autorisé : jusqu'à {_statutLicence.ContexteIaMax:N0} tokens";
    public string LicenceCapacitesResume =>
        $"IA locale : {(_statutLicence.IaLocaleAutorisee ? "Oui" : "Non")} · " +
        $"IA Gemini en ligne : {(_statutLicence.IaEnLigneAutorisee ? "Oui" : "Non")} · " +
        $"Fiches PDF IA : {(_statutLicence.IaFichesAutorisees ? "Oui" : "Non")} · " +
        $"E-mails programmés IA : {(_statutLicence.IaEmailsProgrammesAutorises ? "Oui" : "Non")}";
    public bool EstPlanMax => _statutLicence.MessagesPayantsAutorises;
    public string QuantiteRecharge
    {
        get => _quantiteRecharge;
        set { if (SetProperty(ref _quantiteRecharge, value)) OnPropertyChanged(nameof(CoutEstimeRecharge)); }
    }
    public string ReferenceRecharge { get => _referenceRecharge; set => SetProperty(ref _referenceRecharge, value); }
    public string CleActivationLicence
    {
        get => _cleActivationLicence;
        set => SetProperty(ref _cleActivationLicence, value);
    }
    public string CoutEstimeRecharge
    {
        get
        {
            if (!int.TryParse(QuantiteRecharge, out var q) || q <= 0) return "Montant estimé : —";
            var cout = q * _statutLicence.PrixMessageSup;
            return $"Coût au compte ({_statutLicence.PrixMessageSup:N0} {SessionApp.Devise}/msg) : {cout:N0} {SessionApp.Devise}";
        }
    }

    public RelayCommand ChoisirFreeCommand { get; }
    public RelayCommand ChoisirMaxCommand { get; }
    public RelayCommand ChoisirPremiumCommand { get; }
    public RelayCommand CrediterMessagesCommand { get; }
    public RelayCommand ActualiserLicenceCommand { get; }
    public RelayCommand ActiverLicenceCommand { get; }

    public ParametresViewModel()
    {
        _iaModeChoisi = ModesIa[0];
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
        EnregistrerIaCommand = new RelayCommand(EnregistrerIaAsync);
        TesterOllamaCommand = new RelayCommand(TesterOllamaAsync);
        ChoisirFreeCommand = new RelayCommand(() => ChangerPlanAsync(PlanAbonnement.Free));
        ChoisirMaxCommand = new RelayCommand(() => ChangerPlanAsync(PlanAbonnement.Max));
        ChoisirPremiumCommand = new RelayCommand(() => ChangerPlanAsync(PlanAbonnement.Premium));
        CrediterMessagesCommand = new RelayCommand(CrediterMessagesAsync);
        ActualiserLicenceCommand = new RelayCommand(ChargerLicenceAsync);
        ActiverLicenceCommand = new RelayCommand(ActiverLicenceAsync);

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
                await ChargerConfigurationIaAsync();
                await ChargerLicenceAsync();
            }
            else if (PeutEmployes)
            {
                await ChargerLicenceAsync();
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
        await ChargerLicenceAsync();
        var verif = ReglesLicence.VerifierCreationEmploye(_statutLicence);
        if (!verif.Autorise) { AfficherErreur(verif.Raison!); return; }
        if (EmAgence is null || EmRole is null) { AfficherErreur("Choisissez une agence et un rôle."); return; }
        EmployeCree? cree = null;
        var ok = await ExecuterAsync(async () =>
            cree = await Organisation.CreerEmployeAsync(EmLogin, EmNom, NullSiVide(EmPrenom), NullSiVide(EmEmail),
                NullSiVide(EmTel), EmAgence.Id, EmRole.Id, NullSiVide(EmMatricule), NullSiVide(EmPoste)));
        if (!ok || cree is null) return;
        AfficherInfo($"Employé créé. Mot de passe provisoire à lui remettre (affiché une seule fois) : {cree.MotDePasseProvisoire}");
        EmLogin = EmNom = EmPrenom = EmEmail = EmTel = EmPoste = EmMatricule = "";
        await ExecuterSansEffacerAsync(async () => { await ChargerEmployesAsync(); await ChargerLicenceAsync(); });
    }

    private async Task ActiverEmployeAsync()
    {
        var employe = EmployeSelectionne;
        if (employe is null) return;
        if (!employe.Actif)
        {
            await ChargerLicenceAsync();
            var verif = ReglesLicence.VerifierCreationEmploye(_statutLicence);
            if (!verif.Autorise) { AfficherErreur(verif.Raison!); return; }
        }
        var ok = await ExecuterAsync(() => Organisation.ActiverEmployeAsync(employe.UtilisateurId, !employe.Actif),
            employe.Actif ? "Employé désactivé." : "Employé réactivé.");
        if (ok) await ExecuterSansEffacerAsync(async () => { await ChargerEmployesAsync(); await ChargerLicenceAsync(); });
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

    // ------------------------------------------------------------------ Assistant IA : actions

    private async Task ChargerConfigurationIaAsync()
    {
        var cfg = await ConfigIaDepot.LireConfigurationAsync();
        IaModeChoisi = ModesIa.FirstOrDefault(m => m.Mode == cfg.Mode) ?? ModesIa[0];
        IaOllamaUrl = cfg.OllamaUrl;
        IaModeleLocal = cfg.ModeleLocal;
        IaModeleGemini = cfg.ModeleGemini;
        IaCleApiGemini = cfg.CleApiGemini ?? "";
        IaThinkingActif = cfg.ThinkingActif;
        IaLimiteContexte = cfg.ContexteBorne;
        IaTemperature = cfg.Temperature.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
    }

    private async Task EnregistrerIaAsync()
    {
        if (!double.TryParse(IaTemperature.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var temp))
        {
            AfficherErreur("La température doit être un nombre entre 0.00 et 1.00 (ex. 0.25).");
            return;
        }

        var config = new ConfigurationIa(
            Mode: IaModeChoisi.Mode,
            OllamaUrl: string.IsNullOrWhiteSpace(IaOllamaUrl) ? "http://localhost:11434" : IaOllamaUrl.Trim(),
            ModeleLocal: string.IsNullOrWhiteSpace(IaModeleLocal) ? "qwen3.5:2b-q4_K_M" : IaModeleLocal.Trim(),
            ModeleGemini: string.IsNullOrWhiteSpace(IaModeleGemini) ? ConfigurationIa.ModeleGeminiDefaut : IaModeleGemini.Trim(),
            CleApiGemini: string.IsNullOrWhiteSpace(IaCleApiGemini) ? null : IaCleApiGemini.Trim(),
            ThinkingActif: IaThinkingActif,
            LimiteContexte: Math.Clamp(IaLimiteContexte, ReglesLicence.ContexteMin, ReglesLicence.ContexteMax),
            Temperature: Math.Clamp(temp, 0.0, 1.0));

        await ExecuterAsync(() => ConfigIaDepot.EnregistrerConfigurationAsync(config),
            "Configuration de l'assistant IA enregistrée (clé Gemini chiffrée en base).");
    }

    private async Task TesterOllamaAsync()
    {
        IaStatutTest = "Test en cours…";
        var assistant = SessionApp.CreerAssistant();
        var ok = await assistant.TesterOllamaAsync(IaOllamaUrl);
        if (!ok)
        {
            IaStatutTest = $"Ollama inaccessible sur {IaOllamaUrl}. Vérifiez qu'Ollama est démarré.";
            return;
        }
        var modeles = await assistant.ListerModelesLocauxAsync(IaOllamaUrl);
        IaStatutTest = modeles.Count > 0
            ? $"Ollama connecté. Modèles disponibles : {string.Join(", ", modeles)}"
            : "Ollama connecté (aucun modèle listé, exécutez : ollama pull qwen3.5:2b-q4_K_M).";
    }

    // ------------------------------------------------------------------ Licence & Abonnement : actions

    private async Task ChargerLicenceAsync()
    {
        _statutLicence = await Licences.LireStatutCourantAsync();
        NotifierLicence();

        RechargesCredits.Clear();
        foreach (var r in await Licences.ListerRechargesAsync())
            RechargesCredits.Add(r);
    }

    private async Task ChangerPlanAsync(PlanAbonnement plan)
    {
        await ExecuterAsync(async () =>
        {
            await Licences.ChangerPlanAsync(plan);
            await ChargerLicenceAsync();
        }, $"Abonnement basculé vers le plan {plan.ToString().ToUpperInvariant()}.");
    }

    private async Task CrediterMessagesAsync()
    {
        if (!int.TryParse(QuantiteRecharge, out var q) || q <= 0)
        {
            AfficherErreur("Indiquez une quantité entière de messages supérieure à 0.");
            return;
        }

        await ExecuterAsync(async () =>
        {
            var montant = q * _statutLicence.PrixMessageSup;
            await Licences.CrediterMessagesAsync(q, montant, NullSiVide(ReferenceRecharge));
            ReferenceRecharge = "";
            await ChargerLicenceAsync();
        }, $"{q} messages supplémentaires crédités au compte.");
    }

    private async Task ActiverLicenceAsync()
    {
        await ExecuterAsync(async () =>
        {
            await Licences.ActiverCleLicenceAsync(CleActivationLicence);
            CleActivationLicence = "";
            await ChargerLicenceAsync();
        }, "Licence activée avec succès.");
    }

    private void NotifierLicence()
    {
        OnPropertyChanged(nameof(ResumeLicenceEmployes));
        OnPropertyChanged(nameof(LicencePlanTitre));
        OnPropertyChanged(nameof(LicenceEtatBadge));
        OnPropertyChanged(nameof(LicenceAgencesResume));
        OnPropertyChanged(nameof(LicenceEmployesResume));
        OnPropertyChanged(nameof(LicenceMessagesResume));
        OnPropertyChanged(nameof(LicenceContexteResume));
        OnPropertyChanged(nameof(LicenceCapacitesResume));
        OnPropertyChanged(nameof(EstPlanMax));
        OnPropertyChanged(nameof(CoutEstimeRecharge));
        OnPropertyChanged(nameof(IaContexteEffectifTexte));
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
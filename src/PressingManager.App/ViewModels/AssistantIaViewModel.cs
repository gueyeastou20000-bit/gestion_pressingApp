using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using PressingManager.App.Common;
using PressingManager.App.Services;
using PressingManager.Core.Email;
using PressingManager.Core.IA;
using PressingManager.Core.Licences;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Clients;
using PressingManager.Infrastructure.Email;
using PressingManager.Infrastructure.IA;

namespace PressingManager.App.ViewModels;

public sealed record ChoixModeIa(ModeFournisseurIa Mode, string Libelle);

public sealed class BulleMessageIaViewModel
{
    public bool EstUtilisateur { get; init; }
    public string Auteur => EstUtilisateur ? "Vous" : "Assistant KING PRESSING";
    public string Contenu { get; init; } = "";
    public string Meta { get; init; } = "";
    public bool AMeta => !string.IsNullOrWhiteSpace(Meta);
    public string? CheminFichier { get; init; }
    public bool AFichier => !string.IsNullOrWhiteSpace(CheminFichier) && File.Exists(CheminFichier);
}

public sealed class AssistantIaViewModel : PageViewModel
{
    private readonly AssistantOrchestrateur _orchestrateur = SessionApp.CreerAssistant();
    private FilConversationCompacte _fil = new();
    private StatutLicence _licence = StatutLicence.DefautEssai(SessionApp.Contexte?.EntrepriseId ?? 0);
    private ConfigurationIa _config = new();
    private ChoixModeIa _modeSelectionne;
    private string _question = "";
    private string _numeroCommandeFiche = "";
    private string _rechercheClientFiche = "";
    private string? _dernierFichierPdf;
    private ClientTrouve? _clientEmailSelectionne;
    private DateTime _dateEmailProgramme = DateTime.Today;
    private string _heureEmailProgramme = DateTime.Now.AddMinutes(10).ToString("HH:mm");
    private string _objetEmailProgramme = "";
    private string _corpsEmailProgramme = "";
    private bool _enGeneration;

    public AssistantIaViewModel()
    {
        ModesDisponibles = new[]
        {
            new ChoixModeIa(ModeFournisseurIa.Auto, "Auto (Gemini puis Local)"),
            new ChoixModeIa(ModeFournisseurIa.Local, "Local · Qwen 3.5 2B (Thinking OFF)"),
            new ChoixModeIa(ModeFournisseurIa.Gemini, "En ligne · Google Gemini")
        };
        _modeSelectionne = ModesDisponibles[0];

        EnvoyerCommand = new RelayCommand(EnvoyerAsync, () => !EnGeneration && !string.IsNullOrWhiteSpace(Question));
        CompacterCommand = new RelayCommand(CompacterAsync, () => !EnGeneration && _fil.Messages.Count > 2);
        NouvelleConversationCommand = new RelayCommand(NouvelleConversationAsync, () => !EnGeneration);
        PromptRapideCommand = new RelayCommand<string>(p => { Question = p; return EnvoyerAsync(); });
        OuvrirFichierCommand = new RelayCommand<string>(p => { OuvrirFichier(p); return Task.CompletedTask; });

        FicheAnalyseCommand = new RelayCommand(() => ExecuterFicheAsync(() => _orchestrateur.GenererFicheAnalyseDirecteAsync(30, SessionApp.AgenceTravail?.Id)));
        FicheClientCommand = new RelayCommand(() => ExecuterFicheAsync(() => _orchestrateur.GenererFicheClientDirecteAsync(RechercheClientFiche)));
        FicheCommandeCommand = new RelayCommand(() => ExecuterFicheAsync(() => _orchestrateur.GenererFicheCommandeDirecteAsync(NumeroCommandeFiche)));
        ProgrammerEmailCommand = new RelayCommand(ProgrammerEmailAsync);
        AnnulerEmailProgrammeCommand = new RelayCommand<JournalEmailLigne>(AnnulerEmailProgrammeAsync);
        ActualiserOutilsCommand = new RelayCommand(ChargerOutilsAsync);
    }

    public IReadOnlyList<ChoixModeIa> ModesDisponibles { get; }
    public ObservableCollection<BulleMessageIaViewModel> Messages { get; } = new();
    public ObservableCollection<ClientTrouve> Clients { get; } = new();
    public ObservableCollection<JournalEmailLigne> EmailsProgrammes { get; } = new();

    public ChoixModeIa ModeSelectionne
    {
        get => _modeSelectionne;
        set => SetProperty(ref _modeSelectionne, value);
    }

    public string Question
    {
        get => _question;
        set
        {
            if (SetProperty(ref _question, value))
                System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    public bool EnGeneration
    {
        get => _enGeneration;
        private set
        {
            if (SetProperty(ref _enGeneration, value))
            {
                OnPropertyChanged(nameof(StatutGeneration));
                System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public string StatutGeneration => EnGeneration ? "L'assistant analyse et rédige…" : "";
    public string BadgeLicence => $"Plan {_licence.TypeLicence} · {_licence.ResumeMessagesIa}";
    public string BadgeContexte =>
        $"Contexte max : {ReglesLicence.ClamperContexte(_config.ContexteBorne, _licence):N0} tokens · Thinking OFF · Local : {_config.ModeleLocal}";
    public string EtatMemoire =>
        $"Mémoire JSON.gz : {_fil.Messages.Count} messages actifs" +
        (_fil.Resume is { NbMessagesCompactes: > 0 } ? $" · {_fil.Resume.NbMessagesCompactes} compactés" : "");

    public bool PeutFiches => _licence.IaFichesAutorisees;
    public bool PeutEmailsProgrammes => _licence.IaEmailsProgrammesAutorises && SessionApp.A(Permissions.EmailParametrer);

    public string RechercheClientFiche { get => _rechercheClientFiche; set => SetProperty(ref _rechercheClientFiche, value); }
    public string NumeroCommandeFiche { get => _numeroCommandeFiche; set => SetProperty(ref _numeroCommandeFiche, value); }
    public string? DernierFichierPdf
    {
        get => _dernierFichierPdf;
        private set { if (SetProperty(ref _dernierFichierPdf, value)) OnPropertyChanged(nameof(ADernierFichierPdf)); }
    }
    public bool ADernierFichierPdf => !string.IsNullOrWhiteSpace(DernierFichierPdf) && File.Exists(DernierFichierPdf);

    public ClientTrouve? ClientEmailSelectionne { get => _clientEmailSelectionne; set => SetProperty(ref _clientEmailSelectionne, value); }
    public DateTime DateEmailProgramme { get => _dateEmailProgramme; set => SetProperty(ref _dateEmailProgramme, value); }
    public string HeureEmailProgramme { get => _heureEmailProgramme; set => SetProperty(ref _heureEmailProgramme, value); }
    public string ObjetEmailProgramme { get => _objetEmailProgramme; set => SetProperty(ref _objetEmailProgramme, value); }
    public string CorpsEmailProgramme { get => _corpsEmailProgramme; set => SetProperty(ref _corpsEmailProgramme, value); }

    public RelayCommand EnvoyerCommand { get; }
    public RelayCommand CompacterCommand { get; }
    public RelayCommand NouvelleConversationCommand { get; }
    public RelayCommand<string> PromptRapideCommand { get; }
    public RelayCommand<string> OuvrirFichierCommand { get; }
    public RelayCommand FicheAnalyseCommand { get; }
    public RelayCommand FicheClientCommand { get; }
    public RelayCommand FicheCommandeCommand { get; }
    public RelayCommand ProgrammerEmailCommand { get; }
    public RelayCommand<JournalEmailLigne> AnnulerEmailProgrammeCommand { get; }
    public RelayCommand ActualiserOutilsCommand { get; }

    public override async Task ChargerAsync()
    {
        await ExecuterAsync(async () =>
        {
            _licence = await _orchestrateur.ChargerLicenceAsync();
            _config = await _orchestrateur.ChargerConfigurationAsync();
            _modeSelectionne = ModesDisponibles.FirstOrDefault(m => m.Mode == _config.Mode) ?? ModesDisponibles[0];
            OnPropertyChanged(nameof(ModeSelectionne));

            _fil = await _orchestrateur.ChargerConversationAsync();
            ReconstruireBulles();
            ActualiserBadges();
            await ChargerOutilsAsync();
        });
    }

    private async Task ChargerOutilsAsync()
    {
        if (SessionApp.A(Permissions.ClientConsulter))
        {
            var clients = await SessionApp.Clients.ListerAsync(60, 0);
            Clients.Clear();
            foreach (var c in clients.Where(c => !string.IsNullOrWhiteSpace(c.Email)))
                Clients.Add(c);
            if (ClientEmailSelectionne is null && Clients.Count > 0)
                ClientEmailSelectionne = Clients[0];
        }

        if (SessionApp.A(Permissions.EmailJournalConsulter) || SessionApp.A(Permissions.EmailParametrer))
        {
            var repo = new PostgresJournalEmailRepository(SessionApp.Source, () => SessionApp.Contexte);
            var enAttente = await repo.ListerAsync("EN_ATTENTE");
            EmailsProgrammes.Clear();
            foreach (var e in enAttente.Take(20))
                EmailsProgrammes.Add(e);
        }
    }

    private async Task EnvoyerAsync()
    {
        var texte = Question.Trim();
        if (string.IsNullOrEmpty(texte)) return;

        Erreur = null;
        Info = null;
        Question = "";
        Messages.Add(new BulleMessageIaViewModel
        {
            EstUtilisateur = true,
            Contenu = texte,
            Meta = DateTime.Now.ToString("HH:mm")
        });

        EnGeneration = true;
        try
        {
            var rep = await _orchestrateur.EnvoyerMessageAsync(
                texte, _fil, ModeSelectionne.Mode, SessionApp.AgenceTravail?.Id);

            _licence = rep.LicenceActualisee;

            var fournisseurTexte = rep.Fournisseur == FournisseurIaActif.Gemini ? "Gemini" : "Qwen 3.5 2B (Local)";
            var meta = $"{fournisseurTexte} · {rep.Duree.TotalSeconds:0.0}s · RAG: {string.Join(", ", rep.SourcesRag.Take(3))}";
            if (rep.CreditPayantUtilise) meta += " · 1 crédit compte utilisé";
            if (rep.ACompacteHistorique) meta += " · Historique compacté";

            string? cheminPdf = rep.Actions.FirstOrDefault(a => a.Succes && !string.IsNullOrWhiteSpace(a.CheminFichier))?.CheminFichier;
            if (!string.IsNullOrWhiteSpace(cheminPdf))
                DernierFichierPdf = cheminPdf;

            var suffixeActions = new List<string>();
            foreach (var act in rep.Actions)
                suffixeActions.Add(act.Succes ? $"[OK] {act.Description}" : $"[Refus/Erreur] {act.Description}");

            var contenuFinal = suffixeActions.Count > 0
                ? $"{rep.ReponseTexte}\n\n{string.Join("\n", suffixeActions)}"
                : rep.ReponseTexte;

            Messages.Add(new BulleMessageIaViewModel
            {
                EstUtilisateur = false,
                Contenu = contenuFinal,
                Meta = meta,
                CheminFichier = cheminPdf
            });

            if (rep.Actions.Any(a => a.TypeAction == "EMAIL_PROGRAMME" && a.Succes))
                await ChargerOutilsAsync();

            ActualiserBadges();
        }
        catch (Exception ex)
        {
            AfficherErreur(ex.Message);
        }
        finally
        {
            EnGeneration = false;
        }
    }

    private async Task CompacterAsync()
    {
        await ExecuterAsync(async () =>
        {
            var ok = await _orchestrateur.CompacterManuellementAsync(_fil);
            ReconstruireBulles();
            ActualiserBadges();
            AfficherInfo(ok
                ? "Conversation compactée et sauvegardée en JSON compressé."
                : "La conversation est déjà compacte.");
        });
    }

    private async Task NouvelleConversationAsync()
    {
        await ExecuterAsync(async () =>
        {
            await _orchestrateur.ReinitialiserConversationAsync(_fil);
            ReconstruireBulles();
            ActualiserBadges();
            AfficherInfo("Nouveau fil démarré (archive réinitialisée).");
        });
    }

    private async Task ExecuterFicheAsync(Func<Task<ActionExecutee>> fabrique)
    {
        await ExecuterAsync(async () =>
        {
            var res = await fabrique();
            if (!res.Succes)
            {
                AfficherErreur(res.Description);
                return;
            }
            DernierFichierPdf = res.CheminFichier;
            Messages.Add(new BulleMessageIaViewModel
            {
                EstUtilisateur = false,
                Contenu = res.Description,
                Meta = $"Fiche PDF générée à {DateTime.Now:HH:mm}",
                CheminFichier = res.CheminFichier
            });
            AfficherInfo(res.Description);
        });
    }

    private async Task ProgrammerEmailAsync()
    {
        if (ClientEmailSelectionne is null)
        {
            AfficherErreur("Sélectionnez un client ayant une adresse e-mail.");
            return;
        }
        if (string.IsNullOrWhiteSpace(ObjetEmailProgramme) || string.IsNullOrWhiteSpace(CorpsEmailProgramme))
        {
            AfficherErreur("Renseignez l'objet et le message de l'e-mail.");
            return;
        }
        if (!TimeSpan.TryParseExact(HeureEmailProgramme.Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out var heure))
        {
            AfficherErreur("L'heure doit être au format HH:mm (ex. 14:30).");
            return;
        }

        var dateLocale = DateEmailProgramme.Date.Add(heure);
        var dateOffset = new DateTimeOffset(dateLocale, TimeZoneInfo.Local.GetUtcOffset(dateLocale));

        await ExecuterAsync(async () =>
        {
            var res = await _orchestrateur.ProgrammerEmailDirectAsync(
                ClientEmailSelectionne.Id,
                dateOffset,
                ObjetEmailProgramme.Trim(),
                CorpsEmailProgramme.Trim());

            if (!res.Succes)
            {
                AfficherErreur(res.Description);
                return;
            }
            ObjetEmailProgramme = "";
            CorpsEmailProgramme = "";
            await ChargerOutilsAsync();
            AfficherInfo(res.Description + " (Pensez à vérifier que EmailService est lancé dans le module E-mails).");
        });
    }

    private async Task AnnulerEmailProgrammeAsync(JournalEmailLigne? ligne)
    {
        if (ligne is null) return;
        await ExecuterAsync(async () =>
        {
            var repo = new PostgresJournalEmailRepository(SessionApp.Source, () => SessionApp.Contexte);
            await repo.AnnulerProgrammeAsync(ligne.Id);
            await ChargerOutilsAsync();
        }, "E-mail programmé annulé.");
    }

    private void OuvrirFichier(string? chemin)
    {
        if (string.IsNullOrWhiteSpace(chemin) || !File.Exists(chemin))
        {
            AfficherErreur("Le fichier PDF est introuvable.");
            return;
        }
        Process.Start(new ProcessStartInfo { FileName = chemin, UseShellExecute = true });
    }

    private void ReconstruireBulles()
    {
        Messages.Clear();
        if (_fil.Resume is { Synthese.Length: > 0 } resume)
        {
            Messages.Add(new BulleMessageIaViewModel
            {
                EstUtilisateur = false,
                Contenu = $"[Mémoire compactée · {resume.NbMessagesCompactes} messages résumés]\n{resume.Synthese}",
                Meta = "JSON compressé"
            });
        }

        foreach (var m in _fil.Messages)
        {
            Messages.Add(new BulleMessageIaViewModel
            {
                EstUtilisateur = m.Role == "u",
                Contenu = m.ContenuEssentiel,
                Meta = DateTimeOffset.FromUnixTimeSeconds(m.TimestampUnix).ToLocalTime().ToString("dd/MM HH:mm")
            });
        }

        if (Messages.Count == 0)
        {
            Messages.Add(new BulleMessageIaViewModel
            {
                EstUtilisateur = false,
                Contenu = "Bonjour ! Je suis l'assistant KING PRESSING (RAG connecté à votre application et vos données). " +
                          "Je peux analyser votre activité, sortir des fiches PDF (client, commande, bilan), programmer des e-mails ou répondre à vos questions sur l'application.",
                Meta = "Prêt"
            });
        }
    }

    private void ActualiserBadges()
    {
        OnPropertyChanged(nameof(BadgeLicence));
        OnPropertyChanged(nameof(BadgeContexte));
        OnPropertyChanged(nameof(EtatMemoire));
        OnPropertyChanged(nameof(PeutFiches));
        OnPropertyChanged(nameof(PeutEmailsProgrammes));
    }
}

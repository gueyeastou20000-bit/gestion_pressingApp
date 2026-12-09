using System.Collections.ObjectModel;
using PressingManager.App.Common;
using PressingManager.App.Services;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Organisation;

namespace PressingManager.App.ViewModels;

public sealed record FiltreAgenceConnectee(long? Id, string Libelle);

public sealed class ComptesConnectesViewModel : PageViewModel
{
    private FiltreAgenceConnectee? _filtreSelectionne;
    private bool _initialise;
    private string _resume = "Chargement des comptes connectés…";

    public ComptesConnectesViewModel() => ActualiserCommand = new RelayCommand(ActualiserAsync);

    public ObservableCollection<FiltreAgenceConnectee> FiltresAgences { get; } = new();
    public ObservableCollection<SessionConnectee> Sessions { get; } = new();
    public RelayCommand ActualiserCommand { get; }

    public FiltreAgenceConnectee? FiltreSelectionne
    {
        get => _filtreSelectionne;
        set
        {
            if (!SetProperty(ref _filtreSelectionne, value) || !_initialise) return;
            _ = ActualiserAsync();
        }
    }

    public string Resume
    {
        get => _resume;
        private set => SetProperty(ref _resume, value);
    }

    public override async Task ChargerAsync()
    {
        if (!SessionApp.A(Permissions.UtilisateurGerer))
        {
            AfficherErreur("Votre rôle ne permet pas de consulter les comptes connectés.");
            return;
        }

        try
        {
            var proprietaire = await SessionApp.EstProprietaireAsync();
            FiltresAgences.Clear();
            if (proprietaire) FiltresAgences.Add(new FiltreAgenceConnectee(null, "Toutes les agences"));
            var agences = await SessionApp.AgencesPossiblesAsync();
            foreach (var agence in agences)
                FiltresAgences.Add(new FiltreAgenceConnectee(agence.Id, agence.Libelle));

            _filtreSelectionne = SessionApp.AgenceTravail is { } agenceTravail
                ? FiltresAgences.FirstOrDefault(f => f.Id == agenceTravail.Id)
                : FiltresAgences.FirstOrDefault(f => f.Id is null);
            if (_filtreSelectionne is null) _filtreSelectionne = FiltresAgences.FirstOrDefault();
            OnPropertyChanged(nameof(FiltreSelectionne));
            _initialise = true;
            await ActualiserAsync();
        }
        catch (Exception ex) { AfficherErreur("Chargement des agences impossible : " + ex.Message); }
    }

    public async Task ActualiserAsync()
    {
        if (!_initialise) return;
        var succes = await ExecuterAsync(async () =>
        {
            var sessions = await SessionApp.SessionsPresences.ListerActivesAsync(FiltreSelectionne?.Id);
            Sessions.Clear();
            foreach (var session in sessions) Sessions.Add(session);
            Resume = Sessions.Count == 1 ? "1 compte actuellement connecté" : $"{Sessions.Count} comptes actuellement connectés";
        });
        if (!succes && Erreur?.Contains("sessions_lister_actives", StringComparison.OrdinalIgnoreCase) == true)
            Erreur = "La migration SQL 025 (sessions connectées) n'est pas appliquée. Lancez database\\installer_base.ps1 -MigrationsSeulement.";
    }
}

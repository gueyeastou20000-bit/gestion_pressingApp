using System.Collections.ObjectModel;
using PressingManager.App.Common;
using PressingManager.App.Services;
using PressingManager.App.Views;
using PressingManager.Core.Fidelite;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Clients;
using PressingManager.Infrastructure.Fidelite;

namespace PressingManager.App.ViewModels;

public sealed class FideliteViewModel : PageViewModel
{
    private readonly ServiceFidelite _service = new(new PostgresFideliteRepository(SessionApp.Source, () => SessionApp.Contexte));
    private string _recherche = "";
    private ClientTrouve? _client;
    private ProgressionFidelite? _progression;

    public ObservableCollection<ClientTrouve> Clients { get; } = new();
    public ObservableCollection<RecompenseFidelite> Recompenses { get; } = new();
    public string Recherche { get => _recherche; set { if (SetProperty(ref _recherche, value)) _ = RechercherAsync(); } }
    public ClientTrouve? ClientSelectionne { get => _client; set { if (SetProperty(ref _client, value) && value is not null) _ = ChargerClientAsync(value.Id); } }
    public ProgressionFidelite? Progression { get => _progression; private set => SetProperty(ref _progression, value); }
    public string ProgressionTexte => Progression is null ? "Sélectionnez un client." : $"{Progression.Progression} / {Progression.Seuil} commande(s) · {Progression.RecompensesDisponibles} récompense(s) disponible(s)";
    public bool PeutAjuster => SessionApp.A(Permissions.FideliteAjuster);
    public RelayCommand ActualiserCommand { get; }
    public RelayCommand AjusterCommand { get; }

    public FideliteViewModel()
    {
        ActualiserCommand = new RelayCommand(() => ChargerAsync());
        AjusterCommand = new RelayCommand(() => AjusterAsync(), () => PeutAjuster && ClientSelectionne is not null);
    }

    public override async Task ChargerAsync()
    {
        await ExecuterAsync(async () =>
        {
            Clients.Clear();
            foreach (var c in await SessionApp.Clients.ListerAsync(500)) Clients.Add(c);
            OnPropertyChanged(nameof(Clients));
        });
    }

    private async Task RechercherAsync()
    {
        if (Recherche.Trim().Length < 2) return;
        await ExecuterAsync(async () =>
        {
            Clients.Clear();
            foreach (var c in await SessionApp.Clients.RechercherAsync(Recherche.Trim(), 50)) Clients.Add(c);
        });
    }

    private async Task ChargerClientAsync(long id)
    {
        await ExecuterAsync(async () =>
        {
            Progression = await _service.ProgressionAsync(id);
            Recompenses.Clear();
            foreach (var r in await _service.RecompensesAsync(id)) Recompenses.Add(r);
            OnPropertyChanged(nameof(ProgressionTexte));
        });
    }

    public Task AjusterAsyncPublicAsync() => AjusterAsync();

    private async Task AjusterAsync()
    {
        if (ClientSelectionne is null) return;
        var texte = SaisieDialog.Demander("Ajuster fidélité", "Points à ajouter ou retirer", "1");
        if (!int.TryParse(texte, out var points) || points == 0) return;
        var motif = SaisieDialog.Demander("Ajuster fidélité", "Motif obligatoire", "Correction", true, true);
        if (string.IsNullOrWhiteSpace(motif)) return;
        await ExecuterAsync(async () => { await _service.AjusterAsync(ClientSelectionne.Id, points, motif); await ChargerClientAsync(ClientSelectionne.Id); }, "Fidélité ajustée.");
    }
}

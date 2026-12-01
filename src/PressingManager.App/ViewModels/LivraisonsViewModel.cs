using System.Collections.ObjectModel;
using PressingManager.App.Common;
using PressingManager.App.Services;
using PressingManager.Core.Livraisons;
using PressingManager.Core.Securite;

namespace PressingManager.App.ViewModels;

public sealed class LivraisonsViewModel : PageViewModel
{
    private readonly ServiceLivraisons _service;
    private string? _statut;

    public LivraisonsViewModel(long? commandePreselectionneeId = null)
    {
        CommandePreselectionneeId = commandePreselectionneeId;
        _service = new ServiceLivraisons(SessionApp.Livraisons);   // ← via SessionApp
        ActualiserCommand = new RelayCommand(() => ActualiserAsync());
    }

    public ObservableCollection<LivraisonLigne> Livraisons { get; } = new();
    public IReadOnlyList<LivraisonLigne> Selection => Livraisons;
    public RelayCommand ActualiserCommand { get; }

    public bool PeutDemander => SessionApp.A(Permissions.LivraisonDemander);
    public bool PeutAffecter => SessionApp.A(Permissions.LivraisonAffecter);
    public bool PeutExecuter => SessionApp.A(Permissions.LivraisonExecuter);
    public bool PeutAnnuler => PeutDemander || PeutAffecter;

    public string? StatutFiltre
    {
        get => _statut;
        set { if (SetProperty(ref _statut, value)) _ = ActualiserAsync(); }
    }

    public ServiceLivraisons Service => _service;
    public long? CommandePreselectionneeId { get; }

    public override Task ChargerAsync() => ActualiserAsync();

    public async Task ActualiserAsync()
    {
        await ExecuterAsync(async () =>
        {
            var lignes = await _service.ListerAsync(StatutFiltre);
            Livraisons.Clear();
            foreach (var ligne in lignes) Livraisons.Add(ligne);
            OnPropertyChanged(nameof(Selection));
        });
    }
}

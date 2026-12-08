using System.Collections.ObjectModel;
using PressingManager.App.Common;
using PressingManager.App.Services;
using PressingManager.Infrastructure.Notifications;

namespace PressingManager.App.ViewModels;

/// <summary>Une alerte affichée dans la liste, avec son état « lue » modifiable.</summary>
public class AlerteAffichee : ViewModelBase
{
    private bool _lue;
    public AlerteAffichee(Notification n) { Notification = n; _lue = n.Lue; }
    public Notification Notification { get; }
    public string Titre => Notification.Titre;
    public string Message => Notification.Message;
    public string Quand => Notification.CreeLe.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
    public string Niveau => Notification.Niveau;
    public bool EstImportante => Notification.Niveau is "ATTENTION" or "IMPORTANT";
    public bool ACommande => Notification.CommandeId is not null;
    public bool Lue { get => _lue; set { if (SetProperty(ref _lue, value)) OnPropertyChanged(nameof(NonLue)); } }
    public bool NonLue => !Lue;
}

/// <summary>
/// Alertes de l'application (CDC §4.13) : commande prête, retard, articles non réclamés, solde impayé…
/// La base décide qui voit quoi ; l'écran liste, marque comme lu et ouvre la commande concernée.
/// </summary>
public class AlertesViewModel : PageViewModel
{
    private readonly MainViewModel _main;
    private readonly SurveillanceNotifications _surveillance;
    private bool _nonLuesSeulement = true;

    public AlertesViewModel(MainViewModel main, SurveillanceNotifications surveillance)
    {
        _main = main;
        _surveillance = surveillance;
        ActualiserCommand = new RelayCommand(ActualiserAsync);
        ToutLireCommand = new RelayCommand(ToutLireAsync, () => Alertes.Any(a => a.NonLue));
        MarquerLueCommand = new RelayCommand<AlerteAffichee>(MarquerLueAsync, a => a.NonLue);
        OuvrirCommandeCommand = new RelayCommand<AlerteAffichee>(OuvrirAsync, a => a.ACommande);
    }

    public ObservableCollection<AlerteAffichee> Alertes { get; } = new();
    public bool Vide => Alertes.Count == 0;

    public bool NonLuesSeulement
    {
        get => _nonLuesSeulement;
        set { if (SetProperty(ref _nonLuesSeulement, value)) _ = ChargerAsync(); }
    }

    public RelayCommand ActualiserCommand { get; }
    public RelayCommand ToutLireCommand { get; }
    public RelayCommand<AlerteAffichee> MarquerLueCommand { get; }
    public RelayCommand<AlerteAffichee> OuvrirCommandeCommand { get; }

    public override async Task ChargerAsync()
    {
        await ExecuterAsync(async () =>
        {
            var liste = await SessionApp.Notifications.ListerAsync(NonLuesSeulement, 200);
            Alertes.Clear();
            foreach (var n in liste) Alertes.Add(new AlerteAffichee(n));
        });
        OnPropertyChanged(nameof(Vide));
    }

    /// <summary>Lance tout de suite les contrôles (retards, non réclamés…) au lieu d'attendre le prochain passage.</summary>
    private async Task ActualiserAsync()
    {
        await ExecuterAsync(async () => await SessionApp.Notifications.GenererAsync());
        await ChargerAsync();
        await RafraichirCompteurAsync();
    }

    private async Task MarquerLueAsync(AlerteAffichee a)
    {
        if (await ExecuterAsync(() => SessionApp.Notifications.MarquerLueAsync(a.Notification.Id)))
        {
            a.Lue = true;
            if (NonLuesSeulement) Alertes.Remove(a);
            OnPropertyChanged(nameof(Vide));
            await RafraichirCompteurAsync();
        }
    }

    private async Task ToutLireAsync()
    {
        if (await ExecuterAsync(() => SessionApp.Notifications.ToutMarquerLuesAsync(), "Toutes les alertes sont marquées comme lues."))
        {
            await ChargerAsync();
            await RafraichirCompteurAsync();
        }
    }

    private async Task OuvrirAsync(AlerteAffichee a)
    {
        if (a.Notification.CommandeId is not { } id) return;
        if (a.NonLue) await MarquerLueAsync(a);
        _main.OuvrirCommande(id);
    }

    private async Task RafraichirCompteurAsync()
    {
        try { await _surveillance.RafraichirAsync(); }
        catch (Exception) { /* le compteur se mettra à jour au prochain passage */ }
    }
}

using System.Collections.ObjectModel;
using PressingManager.App.Common;
using PressingManager.App.Services;
using PressingManager.Core.Email;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Email;

namespace PressingManager.App.ViewModels;

public sealed class JournalEmailViewModel : PageViewModel
{
    private readonly IJournalEmailRepository _depot = new PostgresJournalEmailRepository(SessionApp.Source, () => SessionApp.Contexte);
    private string? _statut;

    public ObservableCollection<JournalEmailLigne> Emails { get; } = new();
    public string? Statut { get => _statut; set { if (SetProperty(ref _statut, value)) _ = ChargerAsync(); } }
    public bool PeutRenvoyer => SessionApp.A(Permissions.EmailJournalConsulter);
    public RelayCommand ActualiserCommand { get; }
    public RelayCommand RenvoyerCommand { get; }

    public JournalEmailViewModel()
    {
        ActualiserCommand = new RelayCommand(() => ChargerAsync());
        RenvoyerCommand = new RelayCommand(() => RenvoyerSelectionAsync());
    }

    public override async Task ChargerAsync()
    {
        await ExecuterAsync(async () =>
        {
            var lignes = await _depot.ListerAsync(Statut);
            Emails.Clear();
            foreach (var ligne in lignes) Emails.Add(ligne);
        });
    }

    public async Task RenvoyerAsync(long id)
    {
        if (!PeutRenvoyer) return;
        await ExecuterAsync(async () =>
        {
            await _depot.RenvoyerAsync(id);
            await ChargerAsync();
        }, "L’e-mail a été remis en file d’envoi.");
    }

    private Task RenvoyerSelectionAsync() => Task.CompletedTask;
}

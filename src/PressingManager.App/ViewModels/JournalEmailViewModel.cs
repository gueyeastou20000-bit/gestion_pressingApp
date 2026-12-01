using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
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
    private JournalEmailLigne? _selection;

    public ObservableCollection<JournalEmailLigne> Emails { get; } = new();

    public string? Statut
    {
        get => _statut;
        set => SetProperty(ref _statut, value);
    }

    public JournalEmailLigne? Selection
    {
        get => _selection;
        set => SetProperty(ref _selection, value);
    }

    public bool PeutRenvoyer => SessionApp.A(Permissions.EmailJournalConsulter);
    public bool PeutConfigurer => SessionApp.A(Permissions.EmailParametrer);
    public bool PeutEnvoyerManuel => SessionApp.A(Permissions.EmailParametrer);

    public RelayCommand ActualiserCommand { get; }
    public RelayCommand RenvoyerCommand { get; }
    public RelayCommand LancerWorkerCommand { get; }

    public JournalEmailViewModel()
    {
        ActualiserCommand = new RelayCommand(() => ChargerAsync());
        RenvoyerCommand = new RelayCommand(() => RenvoyerSelectionAsync());
        LancerWorkerCommand = new RelayCommand(() => LancerServiceEmailAsync());
    }

    public override async Task ChargerAsync()
    {
        await ExecuterAsync(async () =>
        {
            var lignes = await _depot.ListerAsync(Statut);
            Emails.Clear();
            foreach (var ligne in lignes)
            {
                Emails.Add(ligne);
            }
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

    public async Task LancerServiceEmailAsync()
    {
        await ExecuterAsync(async () =>
        {
            var exePath = TrouverExecutableEmailService();
            if (exePath is null)
            {
                throw new FileNotFoundException(
                    "PressingManager.EmailService.exe introuvable. Compilez la solution ou lancez PressingManager.EmailService manuellement.");
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                WorkingDirectory = Path.GetDirectoryName(exePath)!,
                UseShellExecute = true
            });

            await Task.Delay(1200);
            await ChargerAsync();
        }, "Service d’envoi d’e-mails lancé. Actualisez si le traitement SMTP est en cours.");
    }

    private Task RenvoyerSelectionAsync()
        => Selection is { Id: > 0 } ? RenvoyerAsync(Selection.Id) : Task.CompletedTask;

    private static string? TrouverExecutableEmailService()
    {
        var baseDir = AppContext.BaseDirectory;
        var candidats = new[]
        {
            Path.Combine(baseDir, "PressingManager.EmailService.exe"),
            Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\PressingManager.EmailService\bin\Debug\net10.0\PressingManager.EmailService.exe")),
            Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\PressingManager.EmailService\bin\Release\net10.0\PressingManager.EmailService.exe"))
        };

        return candidats.FirstOrDefault(File.Exists);
    }
}

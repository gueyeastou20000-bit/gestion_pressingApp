using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using System.IO;
using PressingManager.App.Common;
using PressingManager.App.Services;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Rapports;

namespace PressingManager.App.ViewModels;

public sealed class RapportsViewModel : PageViewModel
{
    private readonly RapportDepot _depot = new(SessionApp.Source, () => SessionApp.Contexte);
    private TypeRapport _type = TypeRapport.ChiffreAffaires;
    private DateTime _debut = DateTime.Today.AddDays(-30);
    private DateTime _fin = DateTime.Today;
    private DataView? _resultat;

    public IReadOnlyList<TypeRapport> Types { get; } = Enum.GetValues<TypeRapport>();
    public TypeRapport Type { get => _type; set => SetProperty(ref _type, value); }
    public DateTime Debut { get => _debut; set => SetProperty(ref _debut, value); }
    public DateTime Fin { get => _fin; set => SetProperty(ref _fin, value); }
    public DataView? Resultat { get => _resultat; private set => SetProperty(ref _resultat, value); }
    public string Titre => RapportDepot.Titre(Type);
    public bool PeutExporter => SessionApp.A(Permissions.RapportExporter);
    public RelayCommand GenererCommand { get; }
    public RelayCommand ExporterCommand { get; }

    public RapportsViewModel()
    {
        GenererCommand = new RelayCommand(GenererAsync);
        ExporterCommand = new RelayCommand(ExporterCsv, () => PeutExporter && Resultat is not null);
    }

    public Task GenererAsyncPublicAsync() => GenererAsync();

    public override Task ChargerAsync() => GenererAsync();

    private async Task GenererAsync()
    {
        await ExecuterAsync(async () =>
        {
            var debut = new DateTimeOffset(Debut.Date, TimeZoneInfo.Local.GetUtcOffset(Debut.Date));
            var fin = new DateTimeOffset(Fin.Date.AddDays(1), TimeZoneInfo.Local.GetUtcOffset(Fin.Date.AddDays(1)));
            var table = await _depot.ChargerAsync(Type, debut, fin, SessionApp.AgenceTravail?.Id);
            Resultat = table.DefaultView;
            OnPropertyChanged(nameof(Titre));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        });
    }

    private void ExporterCsv()
    {
        if (Resultat is null) return;
        var dialogue = new Microsoft.Win32.SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = $"rapport-{DateTime.Now:yyyyMMdd-HHmm}.csv" };
        if (dialogue.ShowDialog() != true) return;
        using var writer = new StreamWriter(dialogue.FileName, false, new System.Text.UTF8Encoding(true));
        var table = Resultat.ToTable();
        writer.WriteLine(string.Join(";", table.Columns.Cast<DataColumn>().Select(c => Csv(c.ColumnName))));
        foreach (DataRow row in table.Rows)
            writer.WriteLine(string.Join(";", table.Columns.Cast<DataColumn>().Select(c => Csv(Convert.ToString(row[c], CultureInfo.CurrentCulture) ?? ""))));
        AfficherInfo("Rapport exporté.");
    }

    private static string Csv(string value) => $"\"{value.Replace("\"", "\"\"")}\"";
}

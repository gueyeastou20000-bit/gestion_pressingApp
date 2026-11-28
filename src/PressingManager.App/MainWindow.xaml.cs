using System.Windows;
using Npgsql;
using PressingManager.Core.Reporting;
using PressingManager.Infrastructure.Reporting;
using PressingManager.App.Views;

namespace PressingManager.App;

public partial class MainWindow : Window
{
    // Chaîne de connexion : variable d'environnement PRESSING_CONNECTION, sinon la base locale.
    private const string ConnexionParDefaut =
        "Host=localhost;Port=5432;Database=pressing;Username=postgres;Password=237chronothinkpad_2024";

    public MainWindow()
    {
        InitializeComponent();
        Title = "Pressing Manager";
        Width = 1100;
        Height = 650;

        var connexion = Environment.GetEnvironmentVariable("PRESSING_CONNECTION") ?? ConnexionParDefaut;
        var source = NpgsqlDataSource.Create(connexion);
        // Provisoire, en attendant le module de connexion : entreprise 1, pas d'utilisateur identifié.
        var contexte = new ContexteUtilisateur(null, Environment.MachineName);
        var service = new TableauBordService(new PostgresRapportRepository(source, contexte));

        Content = new DashboardView(service, entrepriseId: 1);
        Closed += (_, _) => source.Dispose();
    }
}

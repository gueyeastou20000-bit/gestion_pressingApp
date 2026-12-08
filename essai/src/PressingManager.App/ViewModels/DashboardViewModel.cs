using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using PressingManager.App.Common;
using PressingManager.Core.Auth;

namespace PressingManager.App.ViewModels;

/// <summary>Une carte d'indicateur (valeur modifiable par les autres modules).</summary>
public class IndicatorItem : ViewModelBase
{
    private string _value;

    public IndicatorItem(string key, string title, string value, string subtitle, string color)
    {
        Key = key;
        Title = title;
        _value = value;
        Subtitle = subtitle;
        Color = (Brush)(Application.Current?.TryFindResource(color) ?? Brushes.SlateGray);
    }

    public string Key { get; }
    public string Title { get; }
    public string Subtitle { get; }
    public Brush Color { get; }

    public string Value
    {
        get => _value;
        set => SetProperty(ref _value, value);
    }
}

/// <summary>Une barre d'avancement (0 à 100 %).</summary>
public class ProgressItem : ViewModelBase
{
    private int _count;
    private double _percent;

    public ProgressItem(string label, string color)
    {
        Label = label;
        Color = (Brush)(Application.Current?.TryFindResource(color) ?? Brushes.SlateGray);
    }

    public string Label { get; }
    public Brush Color { get; }

    public int Count
    {
        get => _count;
        set => SetProperty(ref _count, value);
    }

    public double Percent
    {
        get => _percent;
        set => SetProperty(ref _percent, value);
    }
}

/// <summary>Une ligne du tableau « Dernières commandes ».</summary>
public sealed record OrderRow(string Number, string Client, string Status, string Amount);

/// <summary>Tableau de bord du pressing : tout est affiché, mais vide, sans aucune donnée.</summary>
public class DashboardViewModel : ViewModelBase
{
    private string _selectedPeriod = "Aujourd'hui";
    private string _lastUpdate = "";

    public DashboardViewModel(UserSession session)
    {
        Session = session;
        Periods = new[] { "Aujourd'hui", "Semaine", "Mois", "Année" };

        Indicators = new ObservableCollection<IndicatorItem>
        {
            new("commandes",  "Commandes",          "0",      "déposées sur la période",   "Orange"),
            new("attente",    "En attente",         "0",      "à prendre en charge",       "OrangeHover"),
            new("traitement", "En traitement",      "0",      "en cours de traitement",    "NavyLight"),
            new("pretes",     "Prêtes à récupérer", "0",      "à remettre aux clients",    "Success"),
            new("retard",     "En retard",          "0",      "date de retrait dépassée",  "Danger"),
            new("ca",         "Chiffre d'affaires", "0 FCFA", "commandes de la période",   "Navy"),
            new("encaisse",   "Montants encaissés", "0 FCFA", "paiements nets de la période", "Orange"),
            new("reste",      "Reste à percevoir",  "0 FCFA", "soldes non réglés",         "OrangeHover"),
        };

        Progress = new ObservableCollection<ProgressItem>
        {
            new("En attente",         "OrangeHover"),
            new("En traitement",      "NavyLight"),
            new("Prêtes à récupérer", "Success"),
        };

        Orders = new ObservableCollection<OrderRow>();
    }

    public UserSession Session { get; }

    public string Greeting
    {
        get
        {
            var date = DateTime.Now.ToString("dddd d MMMM", new CultureInfo("fr-FR"));
            date = char.ToUpper(date[0]) + date[1..];
            return $"Bonjour, {Session.FullName}  ·  {date}";
        }
    }

    public string[] Periods { get; }
    public ObservableCollection<IndicatorItem> Indicators { get; }
    public ObservableCollection<ProgressItem> Progress { get; }
    public ObservableCollection<OrderRow> Orders { get; }

    public string SelectedPeriod
    {
        get => _selectedPeriod;
        set
        {
            if (SetProperty(ref _selectedPeriod, value))
                PeriodChanged?.Invoke(value);
        }
    }

    public string LastUpdate
    {
        get => _lastUpdate;
        private set => SetProperty(ref _lastUpdate, value);
    }

    /// <summary>Les autres modules s'abonnent ici pour recharger leurs valeurs.</summary>
    public event Action<string>? PeriodChanged;
    public event Action? RefreshRequested;

    public void Refresh()
    {
        LastUpdate = $"Mis à jour à {DateTime.Now:HH:mm}";
        RefreshRequested?.Invoke();
    }

    /// <summary>Change la valeur d'une carte (clés : commandes, attente, traitement, pretes, retard, ca, encaisse, reste).</summary>
    public void SetIndicator(string key, string value)
    {
        var item = Indicators.FirstOrDefault(i => i.Key == key);
        if (item is not null) item.Value = value;
    }

    /// <summary>Règle une barre (libellés : En attente, En traitement, Prêtes à récupérer).</summary>
    public void SetProgress(string label, int count, double percent)
    {
        var item = Progress.FirstOrDefault(p => p.Label == label);
        if (item is null) return;
        item.Count = count;
        item.Percent = percent;
    }

    /// <summary>Ajoute une ligne dans « Dernières commandes ».</summary>
    public void AddOrder(string number, string client, string status, string amount)
        => Orders.Add(new OrderRow(number, client, status, amount));
}

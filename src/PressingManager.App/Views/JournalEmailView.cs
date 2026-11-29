using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using PressingManager.Core.Email;

namespace PressingManager.App.Views;

public sealed class JournalEmailView : UserControl
{
    private readonly IJournalEmailRepository _repo;
    private readonly long _entrepriseId;

    private readonly ComboBox _filtreStatut = new() { Width = 140 };
    private readonly Button _actualiser = Ui.Bouton("Actualiser");
    private readonly Button _renvoyer = Ui.Bouton("Renvoyer l'e-mail sélectionné");
    private readonly TextBlock _message = new() { Margin = new Thickness(0, 6, 0, 6), TextWrapping = TextWrapping.Wrap };
    private readonly DataGrid _grille = new()
    {
        AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single,
        Margin = new Thickness(0, 8, 0, 0), HeadersVisibility = DataGridHeadersVisibility.Column
    };

    public JournalEmailView(IJournalEmailRepository repo, long entrepriseId)
    {
        _repo = repo;
        _entrepriseId = entrepriseId;

        ConstruireInterface();
        Loaded += async (_, _) => await ChargerAsync();
    }

    private void ConstruireInterface()
    {
        _filtreStatut.Items.Add("Tous les statuts");
        _filtreStatut.Items.Add("EN_ATTENTE");
        _filtreStatut.Items.Add("ENVOYE");
        _filtreStatut.Items.Add("ECHEC");
        _filtreStatut.Items.Add("ANNULE");
        _filtreStatut.SelectedIndex = 0;

        void Col(string titre, string chemin, double? largeur = null)
        {
            var col = new DataGridTextColumn { Header = titre, Binding = new System.Windows.Data.Binding(chemin) };
            if (largeur.HasValue) col.Width = largeur.Value;
            _grille.Columns.Add(col);
        }

        Col("N°", nameof(JournalEmailLigne.Id), 60);
        Col("Type", nameof(JournalEmailLigne.TypeEmail), 140);
        Col("Destinataire", nameof(JournalEmailLigne.Destinataire), 180);
        Col("Statut", nameof(JournalEmailLigne.Statut), 100);
        Col("Tentatives", nameof(JournalEmailLigne.Tentatives), 80);
        Col("Créé le", nameof(JournalEmailLigne.DateCreation), 130);
        Col("Dernière erreur", nameof(JournalEmailLigne.DerniereErreur));

        var barre = new StackPanel { Orientation = Orientation.Horizontal };
        barre.Children.Add(_filtreStatut);
        barre.Children.Add(_actualiser);
        barre.Children.Add(_renvoyer);

        var racine = new DockPanel { Margin = new Thickness(16) };
        var haut = new StackPanel();
        haut.Children.Add(barre);
        haut.Children.Add(_message);
        DockPanel.SetDock(haut, Dock.Top);

        racine.Children.Add(haut);
        racine.Children.Add(_grille);
        Content = racine;

        _actualiser.Click += async (_, _) => await ChargerAsync();
        _filtreStatut.SelectionChanged += async (_, _) => await ChargerAsync();
        _grille.SelectionChanged += (_, _) => MettreAJourBoutons();
        _renvoyer.Click += async (_, _) => await RenvoyerSelectionAsync();

        MettreAJourBoutons();
    }

    private void MettreAJourBoutons()
    {
        var item = _grille.SelectedItem as JournalEmailLigne;
        _renvoyer.IsEnabled = item?.Statut == "ECHEC";
    }

    private async Task ChargerAsync()
    {
        _message.Text = string.Empty;
        var statutChoisi = _filtreStatut.SelectedIndex <= 0 ? null : _filtreStatut.SelectedItem?.ToString();

        try
        {
            var liste = await _repo.ListerAsync(_entrepriseId, statutChoisi);
            _grille.ItemsSource = liste;
            MettreAJourBoutons();
        }
        catch (Exception ex)
        {
            _message.Text = "Erreur de chargement du journal : " + ex.Message;
            _message.Foreground = System.Windows.Media.Brushes.Firebrick;
        }
    }

    private async Task RenvoyerSelectionAsync()
    {
        if (_grille.SelectedItem is not JournalEmailLigne item) return;

        try
        {
            await _repo.RenvoyerAsync(item.Id);
            _message.Text = $"E-mail n° {item.Id} replacé en file d'attente pour réexpédition.";
            _message.Foreground = System.Windows.Media.Brushes.DarkGreen;
            await ChargerAsync();
        }
        catch (Exception ex)
        {
            _message.Text = "Erreur lors du renvoi : " + ex.Message;
            _message.Foreground = System.Windows.Media.Brushes.Firebrick;
        }
    }
}

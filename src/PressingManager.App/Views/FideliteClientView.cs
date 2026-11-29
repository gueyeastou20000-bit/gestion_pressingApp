using System;
using System.Windows;
using System.Windows.Controls;
using PressingManager.Core.Fidelite;

namespace PressingManager.App.Views;

/// <summary>
/// Composant autonome affichant la carte de fidélité d'un client (EF-111).
/// Conçu pour être inséré facilement dans la fiche client du Membre 2 :
/// Intégration pour le Membre 2 : <views:FideliteClientView DataContext="{Binding FideliteViewModel}"/>
/// </summary>
public sealed class FideliteClientView : UserControl
{
    private ServiceFidelite? _service;
    private long _clientId;

    private readonly TextBlock _titreProgression = new() { FontSize = 16, FontWeight = FontWeights.Bold };
    private readonly ProgressBar _barreProgression = new() { Height = 14, Margin = new Thickness(0, 6, 0, 12) };
    private readonly ListBox _listeRecompenses = new() { Height = 90, Margin = new Thickness(0, 4, 0, 10) };
    private readonly Button _ajusterBouton = Ui.Bouton("Ajuster les points");
    private readonly Button _utiliserBouton = Ui.Bouton("Utiliser récompense");
    private readonly TextBlock _message = new() { FontSize = 12, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };

    public FideliteClientView()
    {
        ConstruireInterface();
    }

    public void Initialiser(ServiceFidelite service, long clientId, bool peutAjuster)
    {
        _service = service;
        _clientId = clientId;
        _ajusterBouton.Visibility = peutAjuster ? Visibility.Visible : Visibility.Collapsed;

        _ = RechargerAsync();
    }

    private void ConstruireInterface()
    {
        var panneau = new StackPanel { Margin = new Thickness(12) };
        panneau.Children.Add(new TextBlock { Text = "Programme de Fidélité", FontWeight = FontWeights.SemiBold, Foreground = System.Windows.Media.Brushes.DarkSlateGray });
        panneau.Children.Add(_titreProgression);
        panneau.Children.Add(_barreProgression);

        panneau.Children.Add(new TextBlock { Text = "Récompenses disponibles :", FontWeight = FontWeights.Medium, Margin = new Thickness(0, 4, 0, 2) });
        panneau.Children.Add(_listeRecompenses);

        var boutons = new StackPanel { Orientation = Orientation.Horizontal };
        boutons.Children.Add(_ajusterBouton);
        boutons.Children.Add(_utiliserBouton);
        panneau.Children.Add(boutons);
        panneau.Children.Add(_message);

        Content = new Border
        {
            BorderBrush = System.Windows.Media.Brushes.LightGray,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Background = System.Windows.Media.Brushes.White,
            Child = panneau
        };

        _ajusterBouton.Click += async (_, _) => await OuvrirAjustementAsync();
        _utiliserBouton.Click += async (_, _) => await UtiliserRecompenseSelectionneeAsync();
    }

    public async Task RechargerAsync()
    {
        if (_service == null || _clientId <= 0) return;

        try
        {
            var prog = await _service.ObtenirProgressionClientAsync(_clientId);
            _titreProgression.Text = $"Progression : {prog.ProgressionTexte} points";
            _barreProgression.Maximum = prog.PointsObjectif;
            _barreProgression.Value = Math.Min(prog.PointsActuels, prog.PointsObjectif);

            _listeRecompenses.ItemsSource = prog.RecompensesDisponibles;
            _listeRecompenses.DisplayMemberPath = nameof(RecompenseDisponible.Libelle);
            _utiliserBouton.IsEnabled = prog.RecompensesDisponibles.Count > 0;
        }
        catch (Exception ex)
        {
            _message.Text = "Erreur chargement fidélité : " + ex.Message;
            _message.Foreground = System.Windows.Media.Brushes.Firebrick;
        }
    }

    private async Task OuvrirAjustementAsync()
    {
        if (_service == null || _clientId <= 0) return;

        var dialogue = new Window
        {
            Title = "Ajustement manuel de fidélité",
            Width = 360,
            Height = 240,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = Window.GetWindow(this)
        };

        var sp = new StackPanel { Margin = new Thickness(16) };
        var pointsBox = new TextBox { Text = "1", Width = 80, HorizontalAlignment = HorizontalAlignment.Left };
        var motifBox = new TextBox { Height = 50, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
        var err = Ui.BlocErreur();
        var valider = Ui.Bouton("Valider", parDefaut: true);
        var annuler = Ui.Bouton("Annuler", annuler: true);

        sp.Children.Add(Ui.Etiquette("Points à ajouter (ou déduire ex: -2)"));
        sp.Children.Add(pointsBox);
        sp.Children.Add(Ui.Etiquette("Motif obligatoire (EF-116)"));
        sp.Children.Add(motifBox);
        sp.Children.Add(err);
        sp.Children.Add(Ui.BarreBoutons(annuler, valider));
        dialogue.Content = sp;

        valider.Click += async (_, _) =>
        {
            if (!int.TryParse(pointsBox.Text, out var pts) || pts == 0)
            {
                Ui.Afficher(err, "Indiquez un nombre de points non nul.");
                return;
            }
            if (string.IsNullOrWhiteSpace(motifBox.Text))
            {
                Ui.Afficher(err, "Le motif est obligatoire.");
                return;
            }

            try
            {
                await _service.AjusterFideliteAsync(_clientId, pts, motifBox.Text);
                dialogue.DialogResult = true;
                dialogue.Close();
            }
            catch (Exception ex)
            {
                Ui.Afficher(err, Ui.Texte(ex));
            }
        };

        if (dialogue.ShowDialog() == true)
        {
            await RechargerAsync();
            _message.Text = "Ajustement enregistré avec succès.";
            _message.Foreground = System.Windows.Media.Brushes.DarkGreen;
        }
    }

    private async Task UtiliserRecompenseSelectionneeAsync()
    {
        if (_service == null || _listeRecompenses.SelectedItem is not RecompenseDisponible r)
        {
            _message.Text = "Sélectionnez une récompense à utiliser.";
            _message.Foreground = System.Windows.Media.Brushes.Firebrick;
            return;
        }

        var dialogue = new Window
        {
            Title = "Utiliser la récompense",
            Width = 340,
            Height = 180,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = Window.GetWindow(this)
        };

        var sp = new StackPanel { Margin = new Thickness(16) };
        var cmdBox = new TextBox { Width = 120, HorizontalAlignment = HorizontalAlignment.Left };
        var err = Ui.BlocErreur();
        var valider = Ui.Bouton("Appliquer", parDefaut: true);

        sp.Children.Add(Ui.Etiquette("N° Commande"));
        sp.Children.Add(cmdBox);
        sp.Children.Add(err);
        sp.Children.Add(Ui.BarreBoutons(Ui.Bouton("Fermer", annuler: true), valider));
        dialogue.Content = sp;

        valider.Click += async (_, _) =>
        {
            if (!long.TryParse(cmdBox.Text, out var cmdId) || cmdId <= 0)
            {
                Ui.Afficher(err, "Numéro de commande invalide.");
                return;
            }

            try
            {
                var montantRemise = await _service.UtiliserRecompenseAsync(r.Id, cmdId);
                dialogue.DialogResult = true;
                dialogue.Close();

                _message.Text = $"Récompense validée : remise de {montantRemise:N0} FCFA à appliquer sur la commande (Membre 3).";
                _message.Foreground = System.Windows.Media.Brushes.DarkGreen;
                await RechargerAsync();
            }
            catch (Exception ex)
            {
                Ui.Afficher(err, Ui.Texte(ex));
            }
        };

        dialogue.ShowDialog();
    }
}

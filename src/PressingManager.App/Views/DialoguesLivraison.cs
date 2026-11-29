using System.Windows;
using System.Windows.Controls;
using PressingManager.Core.Livraisons;

namespace PressingManager.App.Views;

/// <summary>Nouvelle demande de livraison (demander_livraison) : le tarif de la zone est figé par la base.</summary>
internal sealed class DemandeLivraisonWindow : Window
{
    private readonly ServiceLivraisons _service;
    private readonly ComboBox _commandes = new() { DisplayMemberPath = nameof(CommandeLivrable.Libelle) };
    private readonly ComboBox _zones = new() { DisplayMemberPath = nameof(ZoneChoix.Libelle) };
    private readonly TextBox _adresse = new() { AcceptsReturn = true, Height = 60, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _erreur = Ui.BlocErreur();
    private readonly Button _ok = Ui.Bouton("Créer", parDefaut: true);

    public DemandeLivraisonWindow(ServiceLivraisons service, IReadOnlyList<CommandeLivrable> commandes, IReadOnlyList<ZoneChoix> zones)
    {
        _service = service;
        _commandes.ItemsSource = commandes;
        _zones.ItemsSource = zones;
        _commandes.SelectionChanged += (_, _) =>
        {
            if (_commandes.SelectedItem is CommandeLivrable c && string.IsNullOrWhiteSpace(_adresse.Text))
                _adresse.Text = c.AdresseClient ?? "";
        };

        var annuler = Ui.Bouton("Annuler", annuler: true);
        _ok.Click += async (_, _) => await ValiderAsync();

        var panneau = new StackPanel { Margin = new Thickness(16) };
        panneau.Children.Add(Ui.Etiquette("Commande"));
        panneau.Children.Add(_commandes);
        panneau.Children.Add(Ui.Etiquette("Zone de livraison"));
        panneau.Children.Add(_zones);
        panneau.Children.Add(Ui.Etiquette("Adresse de livraison"));
        panneau.Children.Add(_adresse);
        panneau.Children.Add(_erreur);
        panneau.Children.Add(Ui.BarreBoutons(annuler, _ok));
        Content = panneau;
        Ui.ConfigurerDialogue(this, "Nouvelle livraison", 460);
    }

    private async Task ValiderAsync()
    {
        _erreur.Visibility = Visibility.Collapsed;
        if (_commandes.SelectedItem is not CommandeLivrable commande || _zones.SelectedItem is not ZoneChoix zone)
        {
            Ui.Afficher(_erreur, "Choisissez une commande et une zone.");
            return;
        }

        _ok.IsEnabled = false;
        try
        {
            await _service.DemanderAsync(commande.Id, zone.Id, _adresse.Text);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            Ui.Afficher(_erreur, Ui.Texte(ex));
            _ok.IsEnabled = true;
        }
    }
}

/// <summary>
/// Affectation d'un livreur (assigner_livreur). Quand le client ne peut pas recevoir d'e-mail,
/// la base renvoie le code : l'agence doit le lui communiquer par téléphone (EF-103).
/// </summary>
internal sealed class AssignationWindow : Window
{
    private readonly ServiceLivraisons _service;
    private readonly long _livraisonId;
    private readonly ComboBox _livreurs = new() { DisplayMemberPath = nameof(LivreurChoix.Libelle) };
    private readonly TextBlock _erreur = Ui.BlocErreur();
    private readonly StackPanel _panneau = new() { Margin = new Thickness(16) };
    private readonly Button _ok = Ui.Bouton("Affecter", parDefaut: true);

    public AssignationWindow(ServiceLivraisons service, LivraisonLigne livraison, IReadOnlyList<LivreurChoix> livreurs)
    {
        _service = service;
        _livraisonId = livraison.Id;
        _livreurs.ItemsSource = livreurs;
        var courant = livraison.Livreur is null ? null : livreurs.FirstOrDefault(l => l.Nom == livraison.Livreur);
        _livreurs.SelectedItem = courant;

        var annuler = Ui.Bouton("Annuler", annuler: true);
        _ok.Click += async (_, _) => await ValiderAsync();

        _panneau.Children.Add(new TextBlock
        {
            Text = $"Commande {livraison.NumeroCommande} - {livraison.Client}\n{livraison.Adresse}",
            TextWrapping = TextWrapping.Wrap,
        });
        if (livraison.Statut == StatutsLivraison.Assignee)
            _panneau.Children.Add(new TextBlock
            {
                Text = "Réaffecter génère un nouveau code : l'ancien QR ne fonctionnera plus.",
                Foreground = System.Windows.Media.Brushes.DarkOrange, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
            });
        _panneau.Children.Add(Ui.Etiquette("Livreur"));
        _panneau.Children.Add(_livreurs);
        _panneau.Children.Add(_erreur);
        _panneau.Children.Add(Ui.BarreBoutons(annuler, _ok));
        Content = _panneau;
        Ui.ConfigurerDialogue(this, "Affecter un livreur", 460);
    }

    private async Task ValiderAsync()
    {
        _erreur.Visibility = Visibility.Collapsed;
        if (_livreurs.SelectedItem is not LivreurChoix livreur)
        {
            Ui.Afficher(_erreur, "Choisissez un livreur.");
            return;
        }

        _ok.IsEnabled = false;
        try
        {
            var resultat = await _service.AssignerAsync(_livraisonId, livreur.Id);
            if (resultat.CodeAAgence is null)
            {
                DialogResult = true;
                return;
            }

            // Pas d'e-mail possible : on affiche le code à communiquer par téléphone, puis on laisse fermer.
            _panneau.Children.Clear();
            _panneau.Children.Add(new TextBlock { Text = resultat.Message, TextWrapping = TextWrapping.Wrap });
            _panneau.Children.Add(new TextBox
            {
                Text = resultat.CodeAAgence, IsReadOnly = true, FontSize = 32, FontWeight = FontWeights.Bold,
                HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0),
            });
            var fermer = Ui.Bouton("Fermer", parDefaut: true);
            fermer.Click += (_, _) => DialogResult = true;
            _panneau.Children.Add(Ui.BarreBoutons(fermer));
        }
        catch (Exception ex)
        {
            Ui.Afficher(_erreur, Ui.Texte(ex));
            _ok.IsEnabled = true;
        }
    }
}

/// <summary>
/// Dialogue d'annulation d'une livraison (annuler_livraison, script 15).
/// </summary>
internal sealed class AnnulationLivraisonWindow : Window
{
    private readonly ServiceLivraisons _service;
    private readonly long _livraisonId;
    private readonly TextBox _motif = new() { AcceptsReturn = true, Height = 70, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _erreur = Ui.BlocErreur();
    private readonly Button _ok = Ui.Bouton("Confirmer l'annulation", parDefaut: true);

    public AnnulationLivraisonWindow(ServiceLivraisons service, long livraisonId, string libelle)
    {
        _service = service;
        _livraisonId = livraisonId;

        var annuler = Ui.Bouton("Fermer", annuler: true);
        _ok.Click += async (_, _) => await ValiderAsync();

        var panneau = new StackPanel { Margin = new Thickness(16) };
        panneau.Children.Add(new TextBlock { Text = $"Annulation de la livraison : {libelle}", FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        panneau.Children.Add(new TextBlock
        {
            Text = "Attention : le code sera invalidé et les e-mails en attente annulés.",
            Foreground = System.Windows.Media.Brushes.Firebrick,
            Margin = new Thickness(0, 6, 0, 10),
            TextWrapping = TextWrapping.Wrap
        });
        panneau.Children.Add(Ui.Etiquette("Motif d'annulation (obligatoire)"));
        panneau.Children.Add(_motif);
        panneau.Children.Add(_erreur);
        panneau.Children.Add(Ui.BarreBoutons(annuler, _ok));

        Content = panneau;
        Ui.ConfigurerDialogue(this, "Annuler la livraison", 440);
        Loaded += (_, _) => _motif.Focus();
    }

    private async Task ValiderAsync()
    {
        _erreur.Visibility = Visibility.Collapsed;
        if (string.IsNullOrWhiteSpace(_motif.Text))
        {
            Ui.Afficher(_erreur, "Le motif d'annulation est obligatoire.");
            return;
        }

        _ok.IsEnabled = false;
        try
        {
            await _service.AnnulerAsync(_livraisonId, _motif.Text);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            Ui.Afficher(_erreur, Ui.Texte(ex));
            _ok.IsEnabled = true;
        }
    }
}

/// <summary>
/// Confirmation de la remise (confirmer_livraison) : code saisi ou signature InkCanvas (EF-104), nom du réceptionnaire obligatoire.
/// Si un solde reste à payer, la remise n'est possible que pour qui a le droit, avec un motif.
/// </summary>
internal sealed class ConfirmationWindow : Window
{
    private readonly ServiceLivraisons _service;
    private readonly long _livraisonId;
    private readonly RadioButton _optCode = new() { Content = "Code à 6 chiffres", IsChecked = true, Margin = new Thickness(0, 0, 16, 0) };
    private readonly RadioButton _optSignature = new() { Content = "Signature manuscrite" };
    private readonly TextBox _code = new() { MaxLength = 6, FontSize = 22, HorizontalContentAlignment = HorizontalAlignment.Center };
    private readonly System.Windows.Controls.InkCanvas _signatureCanvas = new()
    {
        Height = 120,
        Background = System.Windows.Media.Brushes.White,
        Visibility = Visibility.Collapsed
    };
    private readonly Button _effacerSignature = Ui.Bouton("Effacer signature");
    private readonly StackPanel _zoneSignature = new() { Visibility = Visibility.Collapsed };
    private readonly TextBox _receptionnaire = new();
    private readonly CheckBox _autoriser = new() { Content = "Remettre la commande malgré le solde impayé" };
    private readonly TextBox _motif = new() { AcceptsReturn = true, Height = 50, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _zoneSolde = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _erreur = Ui.BlocErreur();
    private readonly Button _ok = Ui.Bouton("Confirmer la livraison", parDefaut: true);

    /// <summary>Message de la base quand la confirmation a réussi.</summary>
    public string? MessageResultat { get; private set; }

    public ConfirmationWindow(ServiceLivraisons service, long livraisonId, string libelle, string? codePrerempli)
    {
        _service = service;
        _livraisonId = livraisonId;
        _code.Text = codePrerempli ?? "";

        _zoneSolde.Children.Add(_autoriser);
        _zoneSolde.Children.Add(Ui.Etiquette("Motif (obligatoire)"));
        _zoneSolde.Children.Add(_motif);

        _effacerSignature.Click += (_, _) => _signatureCanvas.Strokes.Clear();
        _zoneSignature.Children.Add(new Border
        {
            BorderBrush = System.Windows.Media.Brushes.LightGray,
            BorderThickness = new Thickness(1),
            Child = _signatureCanvas
        });
        _zoneSignature.Children.Add(_effacerSignature);

        var modeChoix = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
        modeChoix.Children.Add(_optCode);
        modeChoix.Children.Add(_optSignature);

        _optCode.Checked += (_, _) =>
        {
            _code.Visibility = Visibility.Visible;
            _zoneSignature.Visibility = Visibility.Collapsed;
        };
        _optSignature.Checked += (_, _) =>
        {
            _code.Visibility = Visibility.Collapsed;
            _zoneSignature.Visibility = Visibility.Visible;
        };

        var annuler = Ui.Bouton("Annuler", annuler: true);
        _ok.Click += async (_, _) => await ValiderAsync();

        var panneau = new StackPanel { Margin = new Thickness(16) };
        panneau.Children.Add(new TextBlock { Text = libelle, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        panneau.Children.Add(Ui.Etiquette("Mode de confirmation"));
        panneau.Children.Add(modeChoix);
        panneau.Children.Add(_code);
        panneau.Children.Add(_zoneSignature);
        panneau.Children.Add(Ui.Etiquette("Nom de la personne qui réceptionne"));
        panneau.Children.Add(_receptionnaire);
        panneau.Children.Add(_zoneSolde);
        panneau.Children.Add(_erreur);
        panneau.Children.Add(Ui.BarreBoutons(annuler, _ok));
        Content = panneau;
        Ui.ConfigurerDialogue(this, "Confirmation de livraison", 440);
        Loaded += (_, _) => (_receptionnaire.Text.Length == 0 ? _receptionnaire : _code).Focus();
    }

    private byte[]? ExporterSignaturePng()
    {
        if (_signatureCanvas.Strokes.Count == 0) return null;

        int w = (int)_signatureCanvas.ActualWidth;
        int h = (int)_signatureCanvas.ActualHeight;
        if (w <= 0 || h <= 0) { w = 380; h = 120; }

        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        rtb.Render(_signatureCanvas);

        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
        using var ms = new System.IO.MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    private async Task ValiderAsync()
    {
        _erreur.Visibility = Visibility.Collapsed;
        _ok.IsEnabled = false;
        try
        {
            var autoriser = _zoneSolde.Visibility == Visibility.Visible && _autoriser.IsChecked == true;
            string? code = _optCode.IsChecked == true ? _code.Text : null;
            byte[]? signature = _optSignature.IsChecked == true ? ExporterSignaturePng() : null;

            var resultat = await _service.ConfirmerAsync(_livraisonId, code, signature, _receptionnaire.Text, autoriser, _motif.Text);
            if (resultat.Succes)
            {
                MessageResultat = resultat.Message;
                DialogResult = true;
                return;
            }

            Ui.Afficher(_erreur, resultat.Message);
            if (resultat.SoldeAutorisable) _zoneSolde.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            Ui.Afficher(_erreur, Ui.Texte(ex));
        }
        _ok.IsEnabled = true;
    }
}

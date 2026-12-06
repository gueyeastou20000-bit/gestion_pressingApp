using System.IO;
using System.Net.Mail;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using PressingManager.App.Services;
using PressingManager.Core.Email;
using PressingManager.Infrastructure.Email;

namespace PressingManager.App.Views;

public partial class ConfigurationEmailWindow : Window
{
    private readonly long _entrepriseId;
    private readonly PostgresConfigurationSmtpRepository _depot;
    private byte[]? _logo;
    private string? _logoMime;
    private string? _logoNom;
    private ConfigurationSmtp? _existante;

    public ConfigurationEmailWindow()
    {
        InitializeComponent();
        if (!SessionApp.A(PressingManager.Core.Securite.Permissions.EmailParametrer))
            throw new UnauthorizedAccessException("Le rôle courant ne peut pas modifier la configuration e-mail.");
        _entrepriseId = SessionApp.Contexte?.EntrepriseId
            ?? throw new InvalidOperationException("Aucune entreprise active.");
        _depot = SessionApp.ConfigurationEmail;
        Securite.SelectedIndex = 0;
        Title = $"Configuration e-mail — entreprise {_entrepriseId}";
        Loaded += async (_, _) => await ChargerAsync();
    }

    private async Task ChargerAsync()
    {
        try
        {
            _existante = await _depot.ObtenirAsync(_entrepriseId);
            if (_existante is null)
            {
                Info.Text = "Configurez le compte SMTP de l’entreprise. Pour Gmail, utilisez un mot de passe d’application.";
                return;
            }

            Hote.Text = _existante.Hote;
            Port.Text = _existante.Port.ToString();
            Securite.SelectedIndex = _existante.Securite == SecuriteSmtp.SslTls ? 1 : 0;
            Identifiant.Text = _existante.Identifiant;
            NomExpediteur.Text = _existante.NomExpediteur;
            AdresseReponse.Text = _existante.AdresseReponse ?? "";
            Limite.Text = _existante.LimiteParHeure.ToString();
            _logo = _existante.Logo;
            _logoMime = _existante.LogoMime;
            if (_logo is { Length: > 0 }) AfficherLogo(_logo, _logoMime, "Logo enregistré");
            Info.Text = string.IsNullOrEmpty(_existante.MotDePasse)
                ? "Le secret SMTP enregistré ne peut pas être relu avec la clé actuelle. Saisissez le nouveau mot de passe d’application puis enregistrez."
                : "Configuration chargée. Le mot de passe n’est jamais affiché.";
        }
        catch (Exception ex) { Info.Text = "Lecture impossible : " + ex.Message; }
    }

    private void ChoisirLogo_Click(object sender, RoutedEventArgs e)
    {
        var dialogue = new OpenFileDialog
        {
            Title = "Choisir le logo de l’entreprise",
            Filter = "Images PNG ou JPEG|*.png;*.jpg;*.jpeg",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialogue.ShowDialog(this) != true) return;
        var info = new FileInfo(dialogue.FileName);
        if (info.Length is <= 0 or > 512_000)
        {
            MessageBox.Show(this, "Choisissez une image de moins de 500 Ko.", "Logo trop volumineux", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        string extensionImage = Path.GetExtension(dialogue.FileName).ToLowerInvariant();
        _logoMime = extensionImage.Equals(".png", StringComparison.Ordinal) ? "image/png" : "image/jpeg";
        _logo = File.ReadAllBytes(dialogue.FileName);
        _logoNom = info.Name;
        AfficherLogo(_logo, _logoMime, _logoNom);
    }

    private void AfficherLogo(byte[] contenu, string? mime, string nom)
    {
        try
        {
            using var flux = new MemoryStream(contenu);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = flux;
            image.EndInit();
            image.Freeze();
            LogoPreview.Source = image;
            LogoNom.Text = $"{nom} · {contenu.Length / 1024.0:0} Ko · {mime}";
        }
        catch (Exception ex)
        {
            _logo = null;
            _logoMime = null;
            LogoPreview.Source = null;
            LogoNom.Text = "Image invalide";
            Info.Text = "Impossible de lire cette image : " + ex.Message;
        }
    }

    private async void Enregistrer_Click(object sender, RoutedEventArgs e)
    {
        if (!CommencerOperation("Enregistrement de la configuration…")) return;
        try { await EnregistrerAsync(); }
        finally { TerminerOperation(); }
    }

    private async void Tester_Click(object sender, RoutedEventArgs e)
    {
        if (!CommencerOperation("Enregistrement puis test SMTP…")) return;
        try
        {
            if (!await EnregistrerAsync()) return;
            if (!MailAddress.TryCreate(DestinataireTest.Text.Trim(), out var destinataire) ||
                !string.Equals(destinataire.Address, DestinataireTest.Text.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                Info.Text = "Saisissez une adresse e-mail valide pour recevoir le test.";
                EtatOperation.Text = "Test non lancé : vérifiez l’adresse de destination.";
                DestinataireTest.Focus();
                return;
            }
            try
            {
                EtatOperation.Text = $"Configuration enregistrée pour l’entreprise {_entrepriseId}. Connexion SMTP en cours (délai maximal : 30 s)…";
                using var delai = new CancellationTokenSource(TimeSpan.FromSeconds(35));
                var service = new ServiceEnvoiEmails(new PostgresFileEmailRepository(SessionApp.Source), _depot,
                    new ExpediteurMailKit(), new GenerateurQrCode(), generateurDocuments: new GenerateurDocumentEmail());
                await service.EnvoyerTestAsync(_entrepriseId, destinataire.Address, delai.Token);
                Info.Text = $"E-mail de test envoyé à {destinataire.Address}. Vérifiez aussi les courriers indésirables.";
                EtatOperation.Text = "Test SMTP réussi.";
            }
            catch (OperationCanceledException)
            {
                Info.Text = "Le test SMTP a dépassé 35 secondes. Vérifiez le réseau, le serveur et le port SMTP.";
                EtatOperation.Text = "Test interrompu après expiration du délai.";
            }
            catch (Exception ex)
            {
                Info.Text = "Échec du test SMTP : " + ex.Message;
                EtatOperation.Text = "La configuration est enregistrée, mais le test SMTP a échoué.";
            }
        }
        finally { TerminerOperation(); }
    }

    private async Task<bool> EnregistrerAsync()
    {
        if (!int.TryParse(Port.Text, out var port) || port is < 1 or > 65535 ||
            !int.TryParse(Limite.Text, out var limite) || limite < 1)
        {
            Info.Text = "Le port doit être entre 1 et 65535 et la limite horaire doit être supérieure à zéro.";
            EtatOperation.Text = "Enregistrement annulé : corrigez les champs signalés.";
            return false;
        }
        if (!MailAddress.TryCreate(Identifiant.Text.Trim(), out var compte) ||
            !string.Equals(compte.Address, Identifiant.Text.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            Info.Text = "Le compte SMTP doit être une adresse complète (par exemple nom@gmail.com), pas un nom seul.";
            EtatOperation.Text = "Enregistrement annulé : le compte SMTP doit être une adresse e-mail complète.";
            Identifiant.Focus();
            return false;
        }
        if (!string.IsNullOrWhiteSpace(AdresseReponse.Text) && !MailAddress.TryCreate(AdresseReponse.Text.Trim(), out _))
        {
            Info.Text = "L’adresse de réponse n’est pas valide.";
            EtatOperation.Text = "Enregistrement annulé : corrigez l’adresse de réponse.";
            AdresseReponse.Focus();
            return false;
        }

        var motDePasse = MotDePasse.Password;
        if (string.IsNullOrWhiteSpace(motDePasse)) motDePasse = _existante?.MotDePasse ?? "";
        if (string.IsNullOrWhiteSpace(motDePasse))
        {
            Info.Text = "Saisissez le mot de passe d’application du compte SMTP.";
            EtatOperation.Text = "Enregistrement annulé : saisissez le mot de passe d’application.";
            MotDePasse.Focus();
            return false;
        }
        if (string.IsNullOrWhiteSpace(Hote.Text) || string.IsNullOrWhiteSpace(NomExpediteur.Text))
        {
            Info.Text = "Le serveur SMTP et le nom d’expéditeur sont obligatoires.";
            EtatOperation.Text = "Enregistrement annulé : le serveur SMTP et le nom sont obligatoires.";
            return false;
        }

        try
        {
            var cle = SessionApp.CleEmailBase64;
            CoffreSecretsEmail.EnregistrerCleBase64(cle);
            var securite = Securite.SelectedIndex == 1 ? SecuriteSmtp.SslTls : SecuriteSmtp.StartTls;
            var configuration = new ConfigurationSmtp(Hote.Text.Trim(), port, securite, compte.Address,
                motDePasse, compte.Address, NomExpediteur.Text.Trim(),
                string.IsNullOrWhiteSpace(AdresseReponse.Text) ? null : AdresseReponse.Text.Trim(),
                limite, _logo, _logoMime);
            await _depot.EnregistrerAsync(_entrepriseId, configuration);
            var relue = await _depot.ObtenirAsync(_entrepriseId);
            if (relue is null || string.IsNullOrWhiteSpace(relue.MotDePasse))
                throw new InvalidOperationException($"L’écriture n’est pas relisible pour l’entreprise {_entrepriseId}. Vérifiez la connexion à la base, les droits et la clé de chiffrement.");
            _existante = relue;
            MotDePasse.Clear();
            Info.Text = $"Configuration enregistrée et relue pour l’entreprise {_entrepriseId}. Le secret est protégé dans le coffre Windows de ce compte.";
            EtatOperation.Text = $"Configuration SMTP active pour l’entreprise {_entrepriseId}.";
            return true;
        }
        catch (Exception ex)
        {
            Info.Text = "Enregistrement impossible : " + ex.Message;
            EtatOperation.Text = "La configuration n’a pas été confirmée en base.";
            return false;
        }
    }

    private bool CommencerOperation(string message)
    {
        if (!IsLoaded || !BoutonEnregistrer.IsEnabled) return false;
        BoutonFermer.IsEnabled = false;
        BoutonEnregistrer.IsEnabled = false;
        BoutonTester.IsEnabled = false;
        EtatOperation.Text = message;
        return true;
    }

    private void TerminerOperation()
    {
        BoutonFermer.IsEnabled = true;
        BoutonEnregistrer.IsEnabled = true;
        BoutonTester.IsEnabled = true;
    }

    private void Fermer_Click(object sender, RoutedEventArgs e) => Close();
}

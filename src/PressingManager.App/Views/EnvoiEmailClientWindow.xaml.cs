using System.Windows;
using System.Windows.Controls;
using PressingManager.App.Services;
using PressingManager.Core.Securite;
using PressingManager.Core.Email;
using PressingManager.Infrastructure.Clients;
using PressingManager.Infrastructure.Commandes;
using PressingManager.Infrastructure.Email;

namespace PressingManager.App.Views;

public partial class EnvoiEmailClientWindow : Window
{
    private sealed record TypeMailOption(string Type, string Libelle, string Structure, bool CommandeRequise, bool MessageLibre);

    private static readonly TypeMailOption[] Types =
    [
        new("COMMANDE_ENREGISTREE", "Facture / récapitulatif de commande (PDF)", "Salutation, résumé et lignes de la commande, totaux, coordonnées de l’agence, pied de message et facture PDF jointe.", true, false),
        new("DEMANDE_PAIEMENT", "Demande de paiement (facture PDF)", "Salutation, montant dû, solde restant, échéance si disponible, coordonnées de l’agence et facture PDF jointe.", true, false),
        new("RAPPORT_COMMANDE", "Rapport de commande (PDF)", "Salutation, état et détails de la commande, montants, coordonnées de l’agence et récapitulatif PDF joint.", true, false),
        new("RECOMPENSE_FIDELITE", "Récompense de fidélité disponible", "Salutation, récompense disponible, valeur et date d’expiration, avec les coordonnées de l’agence." , false, false),
        new("MESSAGE_PROMOTION", "Promotion ou message personnalisé", "Objet et texte personnalisés dans le gabarit de l’entreprise ; envoi soumis au consentement e-mail.", false, true)
    ];

    private readonly PostgresCommunicationManuelleRepository _depot =
        new(SessionApp.Source, () => SessionApp.Contexte);

    public EnvoiEmailClientWindow()
    {
        InitializeComponent();
        if (!SessionApp.A(Permissions.EmailParametrer))
            throw new UnauthorizedAccessException("Le rôle courant ne peut pas envoyer de communications manuelles.");

        TypeMail.ItemsSource = Types;
        TypeMail.SelectedIndex = 0;
        Loaded += async (_, _) =>
        {
            try
            {
                Client.ItemsSource = await SessionApp.Clients.ListerAsync(500);
                Information.Text = "Le modèle produit un e-mail HTML et texte avec l’identité du pressing ; les factures et rapports joignent un PDF. L’envoi est tenté immédiatement. Les promotions exigent le consentement du client.";
            }
            catch (Exception ex) { Information.Text = "Impossible de charger les clients : " + ex.Message; }
        };
    }

    private async void Client_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Client.SelectedItem is not ClientTrouve client) return;
        var email = string.IsNullOrWhiteSpace(client.Email) ? "Aucune adresse e-mail enregistrée." : client.Email;
        EmailConsentement.Text = client.ConsentementEmail
            ? $"Destinataire : {email} · consentement e-mail enregistré."
            : $"Destinataire : {email} · seuls les messages transactionnels seront acceptés sans consentement promotionnel.";
        try
        {
            var commandes = await SessionApp.Commandes.RechercherAsync(client.Telephone, null, 200);
            Commande.ItemsSource = commandes.Where(c => c.ClientId == client.Id).ToList();
            if (Commande.Items.Count > 0) Commande.SelectedIndex = 0;
        }
        catch (Exception ex) { Information.Text = "Impossible de charger les commandes du client : " + ex.Message; }
    }

    private void TypeMail_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TypeMail.SelectedItem is not TypeMailOption option) return;
        CommandePanel.Visibility = option.CommandeRequise ? Visibility.Visible : Visibility.Collapsed;
        MessagePanel.Visibility = option.MessageLibre ? Visibility.Visible : Visibility.Collapsed;
        StructureModele.Text = option.Structure;
    }

    private async void Envoyer_Click(object sender, RoutedEventArgs e)
    {
        if (Client.SelectedItem is not ClientTrouve client)
        {
            Information.Text = "Sélectionnez le client destinataire dans la liste.";
            return;
        }
        if (string.IsNullOrWhiteSpace(client.Email))
        {
            Information.Text = "Ajoutez d’abord une adresse e-mail à la fiche client.";
            return;
        }
        if (TypeMail.SelectedItem is not TypeMailOption option) return;
        if (option.CommandeRequise && Commande.SelectedItem is not CommandeResume)
        {
            Information.Text = "Sélectionnez une commande du client.";
            return;
        }
        if (option.MessageLibre && !client.ConsentementEmail)
        {
            Information.Text = "Le client n’a pas consenti aux messages promotionnels. Vous pouvez enregistrer son consentement dans sa fiche.";
            return;
        }
        try
        {
            Envoyer.IsEnabled = false;
            var commande = Commande.SelectedItem as CommandeResume;
            var id = await _depot.EnvoyerAsync(client.Id, commande?.Id, option.Type,
                option.MessageLibre ? Objet.Text : null, option.MessageLibre ? Message.Text : null);
            var contexte = SessionApp.Contexte;
            var service = new ServiceEnvoiEmails(new PostgresFileEmailRepository(SessionApp.Source, () => contexte),
                SessionApp.ConfigurationEmail, new ExpediteurMailKit(), new GenerateurQrCode(),
                generateurDocuments: new GenerateurDocumentEmail());
            var resultat = await service.EnvoyerImmediatementAsync(id);
            Information.Text = resultat switch
            {
                { Envoyes: > 0 } => $"E-mail envoyé immédiatement à {client.Email}. Il est consigné dans le journal.",
                { Reportes: > 0 } => $"E-mail enregistré pour {client.Email}, mais l’envoi immédiat est reporté. Vérifiez la configuration SMTP et le journal.",
                { Echecs: > 0 } => "L’e-mail a été enregistré, mais l’envoi a échoué. Consultez le journal pour le motif.",
                null => "L’e-mail a été enregistré, mais il n’a pas pu être réservé pour l’envoi. Actualisez le journal.",
                _ => "Le traitement de l’e-mail est terminé. Consultez le journal pour son statut."
            };
            DialogResult = true;
        }
        catch (Exception ex)
        {
            Information.Text = "Envoi impossible : " + ex.Message;
            Envoyer.IsEnabled = true;
        }
    }

    private void Annuler_Click(object sender, RoutedEventArgs e) => Close();
}

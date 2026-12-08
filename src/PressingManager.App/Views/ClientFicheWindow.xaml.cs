using System.Windows;
using PressingManager.App.ViewModels;

namespace PressingManager.App.Views;

/// <summary>Fenêtre « Ajouter un client » / « Modifier le client ».</summary>
public partial class ClientFicheWindow : Window
{
    private readonly ClientFicheViewModel _vm;

    public ClientFicheWindow(long? clientId)
    {
        InitializeComponent();
        _vm = new ClientFicheViewModel(clientId);
        DataContext = _vm;
        _vm.FermetureDemandee += resultat => DialogResult = resultat;
        Loaded += async (_, _) =>
        {
            ChampNom.Focus();
            await _vm.ChargerAsync();
        };
    }

    /// <summary>
    /// Ouvre la fenêtre et attend sa fermeture. Renvoie le client à afficher
    /// (fiche enregistrée ou fiche existante choisie parmi les doublons), ou null si l'utilisateur annule.
    /// </summary>
    public static long? Ouvrir(long? clientId = null)
    {
        var fenetre = new ClientFicheWindow(clientId) { Owner = Application.Current.MainWindow };
        return fenetre.ShowDialog() == true ? fenetre._vm.ClientResultat : null;
    }
}

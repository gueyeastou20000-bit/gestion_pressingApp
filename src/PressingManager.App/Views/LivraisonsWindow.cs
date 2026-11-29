using System.Windows;
using PressingManager.Core.Livraisons;

namespace PressingManager.App.Views;

/// <summary>
/// Fenêtre de secours provisoire pour l'écran des livraisons (utilisable hors navigation du shell).
/// L'intégration principale s'effectue via le menu du shell et LivraisonsViewModel.
/// </summary>
public sealed class LivraisonsWindow : Window
{
    public LivraisonsWindow(ServiceLivraisons service, long entrepriseId)
    {
        Title = "Livraisons";
        Width = 1180;
        Height = 640;
        Content = new LivraisonsView(service, entrepriseId);
    }
}

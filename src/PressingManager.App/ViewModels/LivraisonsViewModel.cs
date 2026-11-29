using System;
using PressingManager.App.Common;
using PressingManager.Core.Livraisons;

namespace PressingManager.App.ViewModels;

/// <summary>
/// ViewModel de l'écran des livraisons (CDC §4.9).
/// Porte le ServiceLivraisons et l'identifiant de l'entreprise.
/// </summary>
public sealed class LivraisonsViewModel : ViewModelBase
{
    public LivraisonsViewModel(ServiceLivraisons service, long entrepriseId)
    {
        Service = service ?? throw new ArgumentNullException(nameof(service));
        EntrepriseId = entrepriseId;
    }

    public ServiceLivraisons Service { get; }
    public long EntrepriseId { get; }
}

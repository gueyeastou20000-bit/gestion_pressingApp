using PressingManager.App.Common;
using PressingManager.App.Services;

namespace PressingManager.App.ViewModels;

/// <summary>Émission de clés d’abonnement par un administrateur plateforme.</summary>
public sealed class EmissionCleLicenceViewModel : PageViewModel
{
    private string _plan = "MAX";
    private string _dureeJours = "365";
    private string _cleEmise = "";

    public string[] Plans { get; } = ["FREE", "MAX", "PREMIUM"];
    public RelayCommand GenererCleCommand { get; }

    public string Plan
    {
        get => _plan;
        set => SetProperty(ref _plan, value);
    }

    public string DureeJours
    {
        get => _dureeJours;
        set => SetProperty(ref _dureeJours, value);
    }

    public string CleEmise
    {
        get => _cleEmise;
        private set => SetProperty(ref _cleEmise, value);
    }

    public EmissionCleLicenceViewModel()
    {
        if (SessionApp.Utilisateur?.IsPlatformAdmin != true)
            throw new UnauthorizedAccessException("Cette fonction est réservée à l’administrateur de la plateforme.");

        GenererCleCommand = new RelayCommand(GenererCleAsync);
    }

    private async Task GenererCleAsync()
    {
        if (Plan is not ("FREE" or "MAX" or "PREMIUM"))
        {
            AfficherErreur("Choisissez un plan valide.");
            return;
        }

        if (Plan != "FREE" && (!int.TryParse(DureeJours, out var jours) || jours is < 30 or > 3650))
        {
            AfficherErreur("La durée d’un abonnement MAX ou PREMIUM doit être comprise entre 30 et 3650 jours.");
            return;
        }

        var duree = Plan == "FREE" ? 365 : int.Parse(DureeJours);
        await ExecuterAsync(async () =>
        {
            CleEmise = await SessionApp.Plateforme.GenererCleLicenceAsync(
                Plan, duree, DateTimeOffset.UtcNow.AddDays(30));
        }, "Clé générée. Copiez-la et transmettez-la au client; elle ne sera plus affichée après fermeture de cet écran.");
    }
}

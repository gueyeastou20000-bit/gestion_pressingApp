using System.Globalization;
using PressingManager.Core.Securite;

namespace PressingManager.App.Common;

/// <summary>
/// Base des écrans de travail : message d'erreur (refus de la base, en français), message de réussite,
/// indicateur « occupé ». Chaque action passe par ExecuterAsync.
/// </summary>
public abstract class PageViewModel : ViewModelBase
{
    private string? _erreur;
    private string? _info;
    private bool _occupe;

    public string? Erreur
    {
        get => _erreur;
        protected set { if (SetProperty(ref _erreur, value)) OnPropertyChanged(nameof(AErreur)); }
    }
    public bool AErreur => !string.IsNullOrEmpty(Erreur);

    public string? Info
    {
        get => _info;
        protected set { if (SetProperty(ref _info, value)) OnPropertyChanged(nameof(AInfo)); }
    }
    public bool AInfo => !string.IsNullOrEmpty(Info);

    public bool Occupe
    {
        get => _occupe;
        private set => SetProperty(ref _occupe, value);
    }

    /// <summary>Chargement initial de l'écran (appelé par la navigation).</summary>
    public virtual Task ChargerAsync() => Task.CompletedTask;

    /// <summary>Exécute une action en affichant le refus éventuel de la base. Renvoie vrai si tout s'est bien passé.</summary>
    protected async Task<bool> ExecuterAsync(Func<Task> action, string? messageSucces = null)
    {
        Erreur = null;
        Info = null;
        Occupe = true;
        try
        {
            await action();
            if (messageSucces is not null) Info = messageSucces;
            return true;
        }
        catch (OperationRefuseeException e)
        {
            Erreur = e.Message;
            return false;
        }
        catch (Npgsql.NpgsqlException e)
        {
            Erreur = "Base de données injoignable ou erreur technique : " + e.Message;
            return false;
        }
        finally
        {
            Occupe = false;
        }
    }

    protected void AfficherErreur(string message) { Info = null; Erreur = message; }
    protected void AfficherInfo(string message) { Erreur = null; Info = message; }

    /// <summary>Lit un montant ou une quantité saisis « 2,5 » ou « 2.5 ». Vide ou invalide : null.</summary>
    public static decimal? LireNombre(string? texte)
    {
        if (string.IsNullOrWhiteSpace(texte)) return null;
        var t = texte.Trim().Replace("\u00A0", "").Replace("\u202F", "").Replace(" ", "").Replace(',', '.');
        return decimal.TryParse(t, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    public static string Montant(decimal montant, string devise) => MoneyFormatter.Format(montant, devise);

    public static string DateCourte(DateTimeOffset? date) =>
        date is null ? "" : date.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm", new CultureInfo("fr-FR"));
}

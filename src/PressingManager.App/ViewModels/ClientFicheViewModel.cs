using System.Collections.ObjectModel;
using PressingManager.App.Common;
using PressingManager.App.Services;
using PressingManager.App.Views;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Clients;

namespace PressingManager.App.ViewModels;

/// <summary>
/// Fenêtre « Ajouter un client » / « Modifier le client » (EF-30). Les doublons sont signalés pendant la saisie
/// (EF-32) ; le numéro CL-000001… est attribué par la base à l'enregistrement.
/// </summary>
public class ClientFicheViewModel : PageViewModel
{
    private readonly long? _id;
    private CancellationTokenSource? _doublonsEnCours;
    private string _numero = "";
    private string _nom = "", _prenom = "", _telephone = "", _adresse = "", _email = "", _observations = "";
    private bool _consentement, _regulierManuel;

    /// <param name="id">Nul : nouveau client. Sinon : fiche à modifier.</param>
    public ClientFicheViewModel(long? id)
    {
        _id = id;
        EnregistrerCommand = new RelayCommand(EnregistrerAsync, () => !Occupe && PeutEnregistrer);
        AnnulerCommand = new RelayCommand(() => FermetureDemandee?.Invoke(false));
        OuvrirDoublonCommand = new RelayCommand<DoublonClient>(d =>
        {
            ClientResultat = d.Id;
            FermetureDemandee?.Invoke(true);
            return Task.CompletedTask;
        });
        FusionnerCommand = new RelayCommand<DoublonClient>(FusionnerAsync, _ => _id is not null && SessionApp.A(Permissions.ClientFusionner));
    }

    /// <summary>La fenêtre se ferme (vrai = un client est à afficher : ClientResultat).</summary>
    public event Action<bool>? FermetureDemandee;

    /// <summary>Client enregistré, ou fiche existante choisie parmi les doublons.</summary>
    public long? ClientResultat { get; private set; }

    public bool EstNouveau => _id is null;
    public string TitreFenetre => EstNouveau ? "Ajouter un client" : $"Modifier le client {_numero}";
    public string NumeroTexte => EstNouveau ? "Numéro client : attribué automatiquement à l'enregistrement (CL-…)" : $"Numéro client : {_numero}";
    private bool PeutEnregistrer => SessionApp.A(EstNouveau ? Permissions.ClientCreer : Permissions.ClientModifier);
    public bool PeutFusionner => !EstNouveau && SessionApp.A(Permissions.ClientFusionner);

    public string Nom { get => _nom; set { if (SetProperty(ref _nom, value)) _ = VerifierDoublonsAsync(); } }
    public string Prenom { get => _prenom; set { if (SetProperty(ref _prenom, value)) _ = VerifierDoublonsAsync(); } }
    public string Telephone { get => _telephone; set { if (SetProperty(ref _telephone, value)) _ = VerifierDoublonsAsync(); } }
    public string Adresse { get => _adresse; set => SetProperty(ref _adresse, value); }
    public string Email { get => _email; set => SetProperty(ref _email, value); }
    public bool Consentement { get => _consentement; set => SetProperty(ref _consentement, value); }
    public string Observations { get => _observations; set => SetProperty(ref _observations, value); }
    public bool RegulierManuel { get => _regulierManuel; set => SetProperty(ref _regulierManuel, value); }

    public ObservableCollection<DoublonClient> Doublons { get; } = new();
    public bool ADoublons => Doublons.Count > 0;
    public bool ADoublonBloquant => Doublons.Any(d => d.EstBloquant);

    public RelayCommand EnregistrerCommand { get; }
    public RelayCommand AnnulerCommand { get; }
    public RelayCommand<DoublonClient> OuvrirDoublonCommand { get; }
    public RelayCommand<DoublonClient> FusionnerCommand { get; }

    public override async Task ChargerAsync()
    {
        if (_id is not { } id) return;
        await ExecuterAsync(async () =>
        {
            var fiche = await SessionApp.Clients.ObtenirAsync(id) ?? throw new OperationRefuseeException("Client introuvable.", false);
            _numero = fiche.Numero;
            _nom = fiche.Nom;
            _prenom = fiche.Prenom ?? "";
            _telephone = fiche.Telephone;
            _adresse = fiche.Adresse ?? "";
            _email = fiche.Email ?? "";
            _consentement = fiche.ConsentementEmail;
            _observations = fiche.Observations ?? "";
            _regulierManuel = fiche.RegulierManuel;
            foreach (var p in new[] { nameof(Nom), nameof(Prenom), nameof(Telephone), nameof(Adresse), nameof(Email),
                         nameof(Consentement), nameof(Observations), nameof(RegulierManuel), nameof(TitreFenetre), nameof(NumeroTexte) })
                OnPropertyChanged(p);
        });
        await VerifierDoublonsAsync();
    }

    /// <summary>Pendant la saisie : même téléphone (bloquant) ou nom très proche (simple alerte).</summary>
    private async Task VerifierDoublonsAsync()
    {
        _doublonsEnCours?.Cancel();
        var jeton = (_doublonsEnCours = new CancellationTokenSource()).Token;
        try
        {
            await Task.Delay(400, jeton);
            Doublons.Clear();
            if (Telephone.Trim().Length >= 6 || Nom.Trim().Length >= 3)
            {
                var liste = await SessionApp.Clients.VerifierDoublonsAsync(Telephone, Nom, Prenom, _id, jeton);
                if (jeton.IsCancellationRequested) return;
                foreach (var d in liste) Doublons.Add(d);
            }
            OnPropertyChanged(nameof(ADoublons));
            OnPropertyChanged(nameof(ADoublonBloquant));
        }
        catch (OperationCanceledException) { }
        catch (OperationRefuseeException) { /* droits insuffisants : pas de vérification affichée */ }
    }

    private async Task EnregistrerAsync()
    {
        if (string.IsNullOrWhiteSpace(Nom) || string.IsNullOrWhiteSpace(Telephone))
        {
            AfficherErreur("Le nom et le téléphone sont obligatoires.");
            return;
        }
        long id = 0;
        if (await ExecuterAsync(async () => id = await SessionApp.Clients.EnregistrerAsync(_id, Nom.Trim(), Vide(Prenom), Telephone.Trim(),
                Vide(Adresse), Vide(Email), Consentement, Vide(Observations), RegulierManuel)))
        {
            ClientResultat = id;
            FermetureDemandee?.Invoke(true);
        }
        else
        {
            await VerifierDoublonsAsync();
        }
    }

    private static string? Vide(string texte) => string.IsNullOrWhiteSpace(texte) ? null : texte.Trim();

    /// <summary>EF-33 : la fiche en double est fusionnée DANS la fiche modifiée (qui est conservée).</summary>
    private async Task FusionnerAsync(DoublonClient doublon)
    {
        if (_id is not { } garde) return;
        var motif = SaisieDialog.Demander("Fusion de fiches",
            $"La fiche {doublon.Numero} ({doublon.NomComplet}) sera désactivée ; ses commandes et sa fidélité passeront sur la fiche {_numero}.\n\nMotif de la fusion :");
        if (motif is null) return;
        if (await ExecuterAsync(() => SessionApp.Clients.FusionnerAsync(garde, doublon.Id, motif), $"Fiche {doublon.Numero} fusionnée dans {_numero}."))
        {
            var message = Info;
            await VerifierDoublonsAsync();
            Info = message;
        }
    }
}

using System.Collections.ObjectModel;
using PressingManager.App.Common;
using PressingManager.App.Services;
using PressingManager.App.Views;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Commandes;

namespace PressingManager.App.ViewModels;

public sealed record FiltreStatut(string? Code, string Libelle);

/// <summary>
/// Commandes de l'agence (CDC §4.6) : recherche, détail, lignes, historique des statuts, et actions autorisées
/// par la base selon le statut et les droits : traitement, prête, remise au client (EF-57), annulation (EF-55),
/// remise exceptionnelle (EF-54).
/// </summary>
public class CommandesViewModel : PageViewModel
{
    private readonly MainViewModel _main;
    private readonly long? _aOuvrir;
    private CancellationTokenSource? _rechercheEnCours;
    private string _recherche = "";
    private FiltreStatut _filtre;
    private CommandeResume? _selection;
    private CommandeDetail? _detail;
    private bool _enDetail;

    public CommandesViewModel(MainViewModel main, long? commandeAOuvrir)
    {
        _main = main;
        _aOuvrir = commandeAOuvrir;
        Filtres = new[]
        {
            new FiltreStatut(null, "Toutes"),
            new FiltreStatut("EN_ATTENTE", "En attente"),
            new FiltreStatut("EN_TRAITEMENT", "En traitement"),
            new FiltreStatut("TERMINEE", "Prêtes à récupérer"),
            new FiltreStatut("LIVREE", "Livrées"),
            new FiltreStatut("ANNULEE", "Annulées"),
            new FiltreStatut("ABANDONNEE", "Non réclamées"),
        };
        _filtre = Filtres[0];

        ActualiserCommand = new RelayCommand(RechercherMaintenantAsync);
        TraitementCommand = new RelayCommand(() => SurCommandeAsync(id => SessionApp.Commandes.MettreEnTraitementAsync(id), "Commande en traitement."),
            () => Statut == "EN_ATTENTE" && SessionApp.A(Permissions.ProductionMettreAJour));
        PreteCommand = new RelayCommand(() => SurCommandeAsync(id => SessionApp.Commandes.MarquerPreteAsync(id), "Commande prête : le client peut venir la chercher."),
            () => Statut == "EN_TRAITEMENT" && SessionApp.A(Permissions.ProductionMettreAJour));
        RemettreCommand = new RelayCommand(RemettreAsync, () => Statut == "TERMINEE" && SessionApp.A(Permissions.CommandeRemettre));
        AnnulerCommand = new RelayCommand(AnnulerAsync,
            () => (Statut == "EN_ATTENTE" && SessionApp.A(Permissions.CommandeAnnuler))
               || (Statut == "EN_TRAITEMENT" && SessionApp.A(Permissions.CommandeAnnulerEnTraitement)));
        RemiseCommand = new RelayCommand(RemiseAsync,
            () => Statut is "EN_ATTENTE" or "EN_TRAITEMENT" or "TERMINEE" && SessionApp.A(Permissions.RemiseExceptionnelle));
        RetourCommand = new RelayCommand(RetourAsync);
        VoirClientCommand = new RelayCommand(() => { if (Detail is { } d) _main.OuvrirClient(d.ClientId); }, () => Detail is not null);
        PayerCommand = new RelayCommand(() => { if (Detail is { } d) _main.OuvrirPaiement(d.Id); },
            () => Detail is { SoldeRestant: > 0 } && SessionApp.A(Permissions.PaiementEnregistrer));
        DemanderLivraisonCommand = new RelayCommand(() => { if (Detail is { } d) _main.OuvrirDemandeLivraison(d.Id); },
            () => Detail?.Statut == "TERMINEE" && SessionApp.A(Permissions.LivraisonDemander));
        NouvelleCommandeCommand = new RelayCommand(() => _main.OuvrirNouvelleCommande(EnDetail ? Detail?.ClientId : null),
            () => SessionApp.A(Permissions.CommandeCreer) && SessionApp.AgenceTravail is not null);
    }

    public FiltreStatut[] Filtres { get; }
    public ObservableCollection<CommandeResume> Resultats { get; } = new();
    public ObservableCollection<LigneCommande> Lignes { get; } = new();
    public ObservableCollection<ChangementStatut> Historique { get; } = new();

    public string Recherche
    {
        get => _recherche;
        set { if (SetProperty(ref _recherche, value)) _ = RechercherAsync(300); }
    }

    public FiltreStatut Filtre
    {
        get => _filtre;
        set { if (SetProperty(ref _filtre, value)) _ = RechercherAsync(0); }
    }

    public CommandeResume? Selection
    {
        get => _selection;
        set { if (SetProperty(ref _selection, value) && value is not null) _ = OuvrirDetailAsync(value.Id); }
    }

    /// <summary>Vrai : le détail d'une commande occupe la page ; faux : la liste des commandes.</summary>
    public bool EnDetail
    {
        get => _enDetail;
        private set { if (SetProperty(ref _enDetail, value)) OnPropertyChanged(nameof(EnListe)); }
    }
    public bool EnListe => !EnDetail;
    public string ResumeListe => $"{Resultats.Count} commande(s). Cliquez sur une commande pour voir son détail.";
    private string _clientTexte = "";
    public string ClientDetail { get => _clientTexte; private set => SetProperty(ref _clientTexte, value); }

    public CommandeDetail? Detail
    {
        get => _detail;
        private set
        {
            SetProperty(ref _detail, value);
            foreach (var p in new[] { nameof(ADetail), nameof(Statut), nameof(StatutLibelle), nameof(TotalTexte), nameof(PayeTexte),
                         nameof(ResteTexte), nameof(RemiseTexte), nameof(RetraitTexte), nameof(DepotTexte) })
                OnPropertyChanged(p);
        }
    }

    public bool ADetail => Detail is not null;
    public string? Statut => Detail?.Statut;
    public string StatutLibelle => Detail is null ? "" : CommandeDepot.LibelleStatut(Detail.Statut);
    public string TotalTexte => Detail is null ? "" : MoneyFormatter.Format(Detail.MontantTotal, Detail.Devise);
    public string PayeTexte => Detail is null ? "" : MoneyFormatter.Format(Detail.NetPaye, Detail.Devise);
    public string ResteTexte => Detail is null ? "" : MoneyFormatter.Format(Detail.SoldeRestant, Detail.Devise);
    public string RemiseTexte => Detail is null || Detail.MontantRemise == 0 ? "Aucune" :
        $"{MoneyFormatter.Format(Detail.MontantRemise, Detail.Devise)}{(Detail.RemiseMotif is null ? "" : " — " + Detail.RemiseMotif)}";
    public string RetraitTexte => DateCourte(Detail?.DateRetraitPrevue);
    public string DepotTexte => DateCourte(Detail?.DateDepot);

    public RelayCommand ActualiserCommand { get; }
    public RelayCommand TraitementCommand { get; }
    public RelayCommand PreteCommand { get; }
    public RelayCommand RemettreCommand { get; }
    public RelayCommand AnnulerCommand { get; }
    public RelayCommand RemiseCommand { get; }
    public RelayCommand NouvelleCommandeCommand { get; }
    public RelayCommand RetourCommand { get; }
    public RelayCommand VoirClientCommand { get; }
    public RelayCommand PayerCommand { get; }
    public RelayCommand DemanderLivraisonCommand { get; }

    public override async Task ChargerAsync()
    {
        await RechercherAsync(0);
        if (_aOuvrir is { } id) await OuvrirDetailAsync(id);
    }

    private async Task OuvrirDetailAsync(long id)
    {
        await ChargerDetailAsync(id);
        if (Detail is not null) EnDetail = true;
        // Libère la ligne choisie : un nouveau clic sur la même commande rouvrira son détail.
        _selection = null;
        OnPropertyChanged(nameof(Selection));
    }

    private async Task RetourAsync()
    {
        EnDetail = false;
        Detail = null;
        Lignes.Clear();
        Historique.Clear();
        Erreur = null;
        Info = null;
        await RechercherAsync(0);
    }

    private Task RechercherMaintenantAsync() => RechercherAsync(0);

    private async Task RechercherAsync(int delai)
    {
        _rechercheEnCours?.Cancel();
        var jeton = (_rechercheEnCours = new CancellationTokenSource()).Token;
        try
        {
            if (delai > 0) await Task.Delay(delai, jeton);
            var liste = await SessionApp.Commandes.RechercherAsync(Recherche.Trim(), Filtre.Code, 200, jeton);
            if (jeton.IsCancellationRequested) return;
            Resultats.Clear();
            foreach (var c in liste) Resultats.Add(c);
            OnPropertyChanged(nameof(ResumeListe));
        }
        catch (OperationCanceledException) { }
        catch (OperationRefuseeException e) { AfficherErreur(e.Message); }
    }

    private async Task ChargerDetailAsync(long id)
    {
        await ExecuterAsync(async () =>
        {
            Detail = await SessionApp.Commandes.ObtenirAsync(id);
            Lignes.Clear();
            Historique.Clear();
            if (Detail is null) return;
            var client = await SessionApp.Clients.ObtenirAsync(Detail.ClientId);
            ClientDetail = client is null ? "" :
                $"{client.Numero} · {(string.IsNullOrWhiteSpace(client.Prenom) ? client.Nom : client.Prenom + " " + client.Nom)} · {client.Telephone}";
            foreach (var l in await SessionApp.Commandes.LignesAsync(id)) Lignes.Add(l);
            foreach (var h in await SessionApp.Commandes.HistoriqueStatutsAsync(id)) Historique.Add(h);
        });
    }

    /// <summary>Exécute une action sur la commande affichée, puis recharge le détail et la liste.</summary>
    private async Task SurCommandeAsync(Func<long, Task> action, string messageSucces)
    {
        if (Detail is not { } d) return;
        if (await ExecuterAsync(() => action(d.Id), messageSucces))
        {
            var message = Info;
            await ChargerDetailAsync(d.Id);
            await RechercherAsync(0);
            Info = message;
        }
    }

    private async Task RemettreAsync()
    {
        if (Detail is not { } d) return;
        try
        {
            await SessionApp.Commandes.RemettreAsync(d.Id);
            await ApresAction(d.Id, $"Commande {d.Numero} remise au client.");
        }
        catch (OperationRefuseeException e) when (e.EstSoldeNonRegle)
        {
            if (!SessionApp.A(Permissions.CommandeRemettreAvecSolde))
            {
                AfficherErreur(e.Message + " Encaissez le solde avant la remise, ou demandez à un responsable.");
                return;
            }
            var motif = SaisieDialog.Demander("Remise avec solde",
                e.Message + "\n\nVous pouvez exceptionnellement remettre la commande. Motif (obligatoire) :");
            if (motif is null) return;
            await SurCommandeAsync(id => SessionApp.Commandes.RemettreAsync(id, true, motif), $"Commande {d.Numero} remise avec un solde impayé.");
        }
        catch (OperationRefuseeException e)
        {
            AfficherErreur(e.Message);
        }
    }

    private async Task ApresAction(long id, string message)
    {
        await ChargerDetailAsync(id);
        await RechercherAsync(0);
        AfficherInfo(message);
    }

    private async Task AnnulerAsync()
    {
        if (Detail is not { } d) return;
        var motif = SaisieDialog.Demander("Annulation", $"Annuler la commande {d.Numero} ?\n\nMotif de l'annulation (obligatoire) :");
        if (motif is null) return;
        await SurCommandeAsync(id => SessionApp.Commandes.AnnulerAsync(id, motif), $"Commande {d.Numero} annulée.");
    }

    private async Task RemiseAsync()
    {
        if (Detail is not { } d) return;
        var saisie = SaisieDialog.Demander("Remise exceptionnelle",
            "Montant de la remise (ex. 500) ou pourcentage (ex. 10 %). Laissez vide pour retirer la remise :", "", obligatoire: false);
        if (saisie is null) return;
        if (saisie.Length == 0)
        {
            await SurCommandeAsync(id => SessionApp.Commandes.RetirerRemiseAsync(id), "Remise retirée.");
            return;
        }
        var pourcentage = saisie.Contains('%');
        var valeur = LireNombre(saisie.Replace("%", ""));
        if (valeur is null or <= 0) { AfficherErreur("Remise invalide."); return; }
        var motif = SaisieDialog.Demander("Remise exceptionnelle", "Motif de la remise (obligatoire) :");
        if (motif is null) return;
        await SurCommandeAsync(id => SessionApp.Commandes.AppliquerRemiseAsync(id, valeur.Value, pourcentage, motif), "Remise appliquée.");
    }
}

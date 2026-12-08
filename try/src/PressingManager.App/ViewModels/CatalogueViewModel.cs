using System.Collections.ObjectModel;
using PressingManager.App.Common;
using PressingManager.App.Services;
using PressingManager.App.Views;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Catalogue;

namespace PressingManager.App.ViewModels;

/// <summary>
/// Catalogue et prix (CDC §4.5) : grille des prix en vigueur dans l'agence, changement de prix daté (l'ancien prix
/// est clôturé, jamais écrasé), prix propre à l'agence, ajout et désactivation d'articles, prestations et suppléments.
/// </summary>
public class CatalogueViewModel : PageViewModel
{
    private PrestationProposee? _selectionGrille;
    private Article? _articlePrix;
    private Prestation? _prestationPrix;
    private string _prix = "";
    private bool _prixAgence;
    private DateTime? _aPartirDu;

    private string _nouvelArticle = "";
    private Categorie? _categorieArticle;
    private Choix<string> _uniteArticle;
    private string _nouvellePrestation = "";
    private string _delaiPrestation = "";
    private string _nouveauSupplement = "";
    private Choix<string> _typeSupplement;
    private string _valeurSupplement = "";

    public CatalogueViewModel()
    {
        Unites = new[] { new Choix<string>("PIECE", "À la pièce"), new Choix<string>("M2", "Au m²"), new Choix<string>("KG", "Au kg") };
        TypesSupplement = new[] { new Choix<string>("FIXE", "Montant fixe par unité"), new Choix<string>("POURCENT", "Pourcentage du prix") };
        _uniteArticle = Unites[0];
        _typeSupplement = TypesSupplement[0];

        DefinirPrixCommand = new RelayCommand(DefinirPrixAsync, () => PeutGererPrix && ArticlePrix is not null && PrestationPrix is not null);
        RetirerPrixAgenceCommand = new RelayCommand(RetirerPrixAgenceAsync,
            () => PeutGererPrix && SelectionGrille is { Niveau: "AGENCE" });
        AjouterArticleCommand = new RelayCommand(AjouterArticleAsync, () => PeutGererCatalogue);
        AjouterPrestationCommand = new RelayCommand(AjouterPrestationAsync, () => PeutGererCatalogue);
        AjouterSupplementCommand = new RelayCommand(AjouterSupplementAsync, () => PeutGererCatalogue);
        RenommerArticleCommand = new RelayCommand<Article>(RenommerArticleAsync, _ => PeutGererCatalogue);
        BasculerArticleCommand = new RelayCommand<Article>(a => BasculerAsync(ElementCatalogue.Article, a.Id, !a.Actif, a.Nom), _ => PeutGererCatalogue);
        BasculerPrestationCommand = new RelayCommand<Prestation>(p => BasculerAsync(ElementCatalogue.Prestation, p.Id, !p.Actif, p.Nom), _ => PeutGererCatalogue);
        BasculerSupplementCommand = new RelayCommand<Supplement>(s => BasculerAsync(ElementCatalogue.Supplement, s.Id, !s.Actif, s.Nom), _ => PeutGererCatalogue);
    }

    public string Agence => SessionApp.AgenceLibelle;
    public bool PeutGererPrix => SessionApp.A(Permissions.TarifGerer);
    public bool PeutGererCatalogue => SessionApp.A(Permissions.CatalogueGerer);
    public bool AAgence => SessionApp.AgenceTravail is not null;

    public Choix<string>[] Unites { get; }
    public Choix<string>[] TypesSupplement { get; }

    public ObservableCollection<PrestationProposee> Grille { get; } = new();
    public ObservableCollection<TarifHistorique> HistoriquePrix { get; } = new();
    public ObservableCollection<Categorie> Categories { get; } = new();
    public ObservableCollection<Article> Articles { get; } = new();
    public ObservableCollection<Prestation> Prestations { get; } = new();
    public ObservableCollection<Supplement> Supplements { get; } = new();

    public PrestationProposee? SelectionGrille
    {
        get => _selectionGrille;
        set
        {
            if (!SetProperty(ref _selectionGrille, value) || value is null) return;
            ArticlePrix = Articles.FirstOrDefault(a => a.Id == value.ArticleId);
            PrestationPrix = Prestations.FirstOrDefault(p => p.Id == value.PrestationId);
            Prix = value.Prix.ToString("0.##");
            PrixAgence = value.Niveau == "AGENCE";
        }
    }

    public Article? ArticlePrix
    {
        get => _articlePrix;
        set { if (SetProperty(ref _articlePrix, value)) _ = ChargerHistoriqueAsync(); }
    }

    public Prestation? PrestationPrix
    {
        get => _prestationPrix;
        set { if (SetProperty(ref _prestationPrix, value)) _ = ChargerHistoriqueAsync(); }
    }

    public string Prix { get => _prix; set => SetProperty(ref _prix, value); }
    public bool PrixAgence { get => _prixAgence; set => SetProperty(ref _prixAgence, value); }
    public DateTime? APartirDu { get => _aPartirDu; set => SetProperty(ref _aPartirDu, value); }

    public string NouvelArticle { get => _nouvelArticle; set => SetProperty(ref _nouvelArticle, value); }
    public Categorie? CategorieArticle { get => _categorieArticle; set => SetProperty(ref _categorieArticle, value); }
    public Choix<string> UniteArticle { get => _uniteArticle; set => SetProperty(ref _uniteArticle, value); }
    public string NouvellePrestation { get => _nouvellePrestation; set => SetProperty(ref _nouvellePrestation, value); }
    public string DelaiPrestation { get => _delaiPrestation; set => SetProperty(ref _delaiPrestation, value); }
    public string NouveauSupplement { get => _nouveauSupplement; set => SetProperty(ref _nouveauSupplement, value); }
    public Choix<string> TypeSupplement { get => _typeSupplement; set => SetProperty(ref _typeSupplement, value); }
    public string ValeurSupplement { get => _valeurSupplement; set => SetProperty(ref _valeurSupplement, value); }

    public RelayCommand DefinirPrixCommand { get; }
    public RelayCommand RetirerPrixAgenceCommand { get; }
    public RelayCommand AjouterArticleCommand { get; }
    public RelayCommand AjouterPrestationCommand { get; }
    public RelayCommand AjouterSupplementCommand { get; }
    public RelayCommand<Article> RenommerArticleCommand { get; }
    public RelayCommand<Article> BasculerArticleCommand { get; }
    public RelayCommand<Prestation> BasculerPrestationCommand { get; }
    public RelayCommand<Supplement> BasculerSupplementCommand { get; }

    public override Task ChargerAsync() => ExecuterAsync(RechargerToutAsync);

    private async Task RechargerToutAsync()
    {
        var depot = SessionApp.Catalogue;
        Remplir(Grille, await depot.GrilleAsync());
        Remplir(Categories, await depot.CategoriesAsync());
        Remplir(Articles, await depot.ArticlesAsync());
        Remplir(Prestations, await depot.PrestationsAsync());
        Remplir(Supplements, await depot.SupplementsAsync(actifsSeulement: false));
    }

    private static void Remplir<T>(ObservableCollection<T> cible, IEnumerable<T> source)
    {
        cible.Clear();
        foreach (var e in source) cible.Add(e);
    }

    private async Task ChargerHistoriqueAsync()
    {
        HistoriquePrix.Clear();
        if (ArticlePrix is null || PrestationPrix is null) return;
        try
        {
            foreach (var h in await SessionApp.Catalogue.HistoriqueTarifsAsync(ArticlePrix.Id, PrestationPrix.Id)) HistoriquePrix.Add(h);
        }
        catch (OperationRefuseeException e) { AfficherErreur(e.Message); }
    }

    // ------------------------------------------------------------------ Prix

    private async Task DefinirPrixAsync()
    {
        if (ArticlePrix is not { } a || PrestationPrix is not { } p) return;
        var prix = LireNombre(Prix);
        if (prix is null or < 0) { AfficherErreur("Prix invalide."); return; }
        if (PrixAgence && SessionApp.AgenceTravail is null) { AfficherErreur("Choisissez d'abord une agence de travail pour lui donner un prix propre."); return; }

        var agenceId = PrixAgence ? SessionApp.AgenceTravail!.Id : (long?)null;
        DateOnly? date = APartirDu is { } d ? DateOnly.FromDateTime(d) : null;
        var portee = PrixAgence ? $"pour l'agence {SessionApp.AgenceTravail!.Code}" : "pour toute l'entreprise";
        var quand = date is null ? "dès aujourd'hui" : $"à partir du {date:dd/MM/yyyy}";

        if (await ExecuterAsync(async () =>
            {
                await SessionApp.Catalogue.DefinirPrixAsync(a.Id, p.Id, agenceId, prix.Value, date);
                await RechargerToutAsync();
            }))
        {
            await ChargerHistoriqueAsync();
            AfficherInfo($"Nouveau prix de « {a.Nom} – {p.Nom} » : {prix.Value:N0} {portee}, {quand}. " +
                         "Les commandes déjà enregistrées gardent leur ancien prix.");
        }
    }

    private async Task RetirerPrixAgenceAsync()
    {
        if (SelectionGrille is not { Niveau: "AGENCE" } g) return;
        if (!SaisieDialog.Confirmer("Prix de l'agence", $"Retirer le prix propre à l'agence pour « {g.Libelle} » ?\nLe prix de l'entreprise s'appliquera de nouveau."))
            return;
        if (await ExecuterAsync(async () =>
            {
                await SessionApp.Catalogue.CloturerPrixAsync(g.TarifId);
                await RechargerToutAsync();
            }))
            AfficherInfo($"Prix d'agence retiré pour « {g.Libelle} ».");
    }

    // ------------------------------------------------------------------ Éléments du catalogue

    private async Task AjouterArticleAsync()
    {
        if (string.IsNullOrWhiteSpace(NouvelArticle)) { AfficherErreur("Nom de l'article obligatoire."); return; }
        var nom = NouvelArticle.Trim();
        if (await ExecuterAsync(async () =>
            {
                await SessionApp.Catalogue.EnregistrerArticleAsync(null, nom, CategorieArticle?.Id, UniteArticle.Valeur);
                await RechargerToutAsync();
            }))
        {
            NouvelArticle = "";
            AfficherInfo($"Article « {nom} » ajouté. Définissez maintenant ses prix.");
        }
    }

    private async Task RenommerArticleAsync(Article a)
    {
        var nom = SaisieDialog.Demander("Renommer l'article", "Nouveau nom :", a.Nom);
        if (nom is null || nom == a.Nom) return;
        await ExecuterAsync(async () =>
        {
            await SessionApp.Catalogue.EnregistrerArticleAsync(a.Id, nom, a.CategorieId, a.Unite, a.Description, a.Ordre);
            await RechargerToutAsync();
        }, "Article renommé.");
    }

    private async Task AjouterPrestationAsync()
    {
        if (string.IsNullOrWhiteSpace(NouvellePrestation)) { AfficherErreur("Nom de la prestation obligatoire."); return; }
        int? delai = null;
        if (!string.IsNullOrWhiteSpace(DelaiPrestation))
        {
            if (!int.TryParse(DelaiPrestation.Trim(), out var j) || j < 0) { AfficherErreur("Délai en jours invalide."); return; }
            delai = j;
        }
        var nom = NouvellePrestation.Trim();
        if (await ExecuterAsync(async () =>
            {
                await SessionApp.Catalogue.EnregistrerPrestationAsync(null, nom, delai);
                await RechargerToutAsync();
            }))
        {
            NouvellePrestation = ""; DelaiPrestation = "";
            AfficherInfo($"Prestation « {nom} » ajoutée.");
        }
    }

    private async Task AjouterSupplementAsync()
    {
        if (string.IsNullOrWhiteSpace(NouveauSupplement)) { AfficherErreur("Nom du supplément obligatoire."); return; }
        var valeur = LireNombre(ValeurSupplement);
        if (valeur is null or < 0) { AfficherErreur("Valeur du supplément invalide."); return; }
        var nom = NouveauSupplement.Trim();
        if (await ExecuterAsync(async () =>
            {
                await SessionApp.Catalogue.EnregistrerSupplementAsync(null, nom, TypeSupplement.Valeur, valeur.Value);
                await RechargerToutAsync();
            }))
        {
            NouveauSupplement = ""; ValeurSupplement = "";
            AfficherInfo($"Supplément « {nom} » ajouté.");
        }
    }

    private async Task BasculerAsync(ElementCatalogue element, long id, bool activer, string nom)
    {
        if (!activer && !SaisieDialog.Confirmer("Désactiver",
                $"Désactiver « {nom} » ? Il ne sera plus proposé dans les nouvelles commandes, mais reste visible dans les anciennes."))
            return;
        await ExecuterAsync(async () =>
        {
            await SessionApp.Catalogue.ActiverAsync(element, id, activer);
            await RechargerToutAsync();
        }, activer ? $"« {nom} » réactivé." : $"« {nom} » désactivé.");
    }
}

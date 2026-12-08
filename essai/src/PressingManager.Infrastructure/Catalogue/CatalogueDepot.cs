using Npgsql;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Data;

namespace PressingManager.Infrastructure.Catalogue;

/// <summary>Couple article × prestation proposé à la saisie, avec son prix du jour.</summary>
public sealed record PrestationProposee(long ArticleId, string Article, string? Categorie, string Unite, long PrestationId,
    string Prestation, int? DelaiJours, long TarifId, decimal Prix, string Devise, string Niveau)
{
    public string Libelle => $"{Article} – {Prestation}";
    public bool AuMetreOuAuKilo => Unite != "PIECE";
}

public sealed record Categorie(long Id, string Nom, int Ordre, bool Actif);
public sealed record Article(long Id, string Nom, long? CategorieId, string? Categorie, string Unite, string? Description, int Ordre, bool Actif);
public sealed record Prestation(long Id, string Nom, int? DelaiJours, string? Description, int Ordre, bool Actif);
public sealed record Supplement(long Id, string Nom, string Type, decimal Valeur, int Ordre, bool Actif)
{
    public string Libelle => Type == "POURCENT" ? $"{Nom} (+{Valeur:0.##} %)" : $"{Nom} (+{Valeur:0.##})";
}

public sealed record TarifHistorique(long TarifId, string? Agence, DateOnly DateDebut, DateOnly? DateFin, decimal? AncienPrix,
    decimal Prix, string Devise, string? Auteur, DateTimeOffset CreeLe);

/// <summary>Types d'éléments activables (EF-41).</summary>
public enum ElementCatalogue { Article, Prestation, Categorie, Supplement }

/// <summary>
/// Catalogue (CDC §4.5). Lecture pour la saisie des commandes ; gestion réservée à CATALOGUE_GERER et TARIF_GERER,
/// contrôlés par la base. Un changement de prix crée un nouveau tarif daté (EF-43).
/// </summary>
public sealed class CatalogueDepot : DepotBase
{
    public CatalogueDepot(NpgsqlDataSource source, Func<ContexteSession?> contexte) : base(source, contexte) { }

    // ------------------------------------------------------------------ Lecture

    /// <summary>Ce qui peut être commandé aujourd'hui dans l'agence, avec le prix appliqué.</summary>
    public Task<List<PrestationProposee>> GrilleAsync(long? agenceId = null, CancellationToken ct = default) =>
        ListeAsync<PrestationProposee>("SELECT * FROM catalogue_grille(@a::bigint)", r => new PrestationProposee(
                r.GetInt64(0), r.GetString(1), Texte(r, "categorie"), r.GetString(3), r.GetInt64(4), r.GetString(5),
                r.IsDBNull(6) ? null : r.GetInt32(6), r.GetInt64(7), r.GetDecimal(8), r.GetString(9), r.GetString(10)),
            ct, ("a", agenceId));

    public Task<List<Categorie>> CategoriesAsync(CancellationToken ct = default) =>
        ListeAsync<Categorie>("SELECT id, nom, ordre, actif FROM categorie_article ORDER BY ordre, nom",
            r => new Categorie(r.GetInt64(0), r.GetString(1), r.GetInt32(2), r.GetBoolean(3)), ct);

    public Task<List<Article>> ArticlesAsync(CancellationToken ct = default) =>
        ListeAsync<Article>(
            "SELECT a.id, a.nom, a.categorie_id, c.nom AS categorie, a.unite, a.description, a.ordre_affichage, a.actif " +
            "FROM article a LEFT JOIN categorie_article c ON c.id = a.categorie_id ORDER BY c.ordre NULLS LAST, a.ordre_affichage, a.nom",
            r => new Article(r.GetInt64(0), r.GetString(1), Entier(r, "categorie_id"), Texte(r, "categorie"), r.GetString(4),
                Texte(r, "description"), r.GetInt32(6), r.GetBoolean(7)), ct);

    public Task<List<Prestation>> PrestationsAsync(CancellationToken ct = default) =>
        ListeAsync<Prestation>(
            "SELECT id, nom, delai_jours, description, ordre_affichage, actif FROM prestation ORDER BY ordre_affichage, nom",
            r => new Prestation(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetInt32(2), Texte(r, "description"),
                r.GetInt32(4), r.GetBoolean(5)), ct);

    public Task<List<Supplement>> SupplementsAsync(bool actifsSeulement = true, CancellationToken ct = default) =>
        ListeAsync<Supplement>(
            "SELECT id, nom, type_valeur, valeur, ordre, actif FROM supplement WHERE (NOT @a::boolean OR actif) ORDER BY ordre, nom",
            r => new Supplement(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetDecimal(3), r.GetInt32(4), r.GetBoolean(5)),
            ct, ("a", actifsSeulement));

    public Task<List<TarifHistorique>> HistoriqueTarifsAsync(long articleId, long prestationId, CancellationToken ct = default) =>
        ListeAsync<TarifHistorique>("SELECT * FROM tarif_historique(@a::bigint, @p::bigint)", r => new TarifHistorique(
                r.GetInt64(0), Texte(r, "agence_code"), r.GetFieldValue<DateOnly>(2),
                r.IsDBNull(3) ? null : r.GetFieldValue<DateOnly>(3), r.IsDBNull(4) ? null : r.GetDecimal(4), r.GetDecimal(5),
                r.GetString(6), Texte(r, "auteur"), r.GetFieldValue<DateTimeOffset>(8)),
            ct, ("a", articleId), ("p", prestationId));

    // ------------------------------------------------------------------ Gestion (CATALOGUE_GERER)

    public async Task<long> EnregistrerCategorieAsync(long? id, string nom, int ordre = 0, CancellationToken ct = default) =>
        await ValeurAsync<long>("SELECT categorie_enregistrer(@id::bigint, @nom::text, @o::integer)", ct,
            ("id", id), ("nom", nom), ("o", ordre));

    /// <param name="unite">PIECE, M2 ou KG.</param>
    public async Task<long> EnregistrerArticleAsync(long? id, string nom, long? categorieId, string unite = "PIECE",
        string? description = null, int ordre = 0, CancellationToken ct = default) =>
        await ValeurAsync<long>("SELECT article_enregistrer(@id::bigint, @nom::text, @cat::bigint, @u::text, @d::text, @o::integer)", ct,
            ("id", id), ("nom", nom), ("cat", categorieId), ("u", unite), ("d", description), ("o", ordre));

    /// <param name="delaiJours">Délai standard, utilisé pour proposer la date de retrait (EF-51).</param>
    public async Task<long> EnregistrerPrestationAsync(long? id, string nom, int? delaiJours, string? description = null,
        int ordre = 0, CancellationToken ct = default) =>
        await ValeurAsync<long>("SELECT prestation_enregistrer(@id::bigint, @nom::text, @dl::integer, @d::text, @o::integer)", ct,
            ("id", id), ("nom", nom), ("dl", delaiJours), ("d", description), ("o", ordre));

    /// <param name="type">FIXE (montant par unité) ou POURCENT (du prix de la ligne).</param>
    public async Task<long> EnregistrerSupplementAsync(long? id, string nom, string type, decimal valeur, int ordre = 0,
        CancellationToken ct = default) =>
        await ValeurAsync<long>("SELECT supplement_enregistrer(@id::bigint, @nom::text, @t::text, @v::numeric, @o::integer)", ct,
            ("id", id), ("nom", nom), ("t", type), ("v", valeur), ("o", ordre));

    /// <summary>Désactiver plutôt que supprimer : l'élément reste dans les anciennes commandes (EF-41).</summary>
    public Task ActiverAsync(ElementCatalogue element, long id, bool actif, CancellationToken ct = default) =>
        ExecuterAsync("SELECT catalogue_activer(@t::text, @id::bigint, @a::boolean)", ct,
            ("t", element.ToString().ToUpperInvariant()), ("id", id), ("a", actif));

    // ------------------------------------------------------------------ Tarifs (TARIF_GERER)

    /// <summary>
    /// Nouveau prix à partir d'une date (aujourd'hui par défaut). agenceId nul = prix de l'entreprise ;
    /// sinon prix propre à l'agence, prioritaire (EF-42). L'ancien prix est clôturé, jamais modifié (EF-43).
    /// </summary>
    public async Task<long> DefinirPrixAsync(long articleId, long prestationId, long? agenceId, decimal prix,
        DateOnly? aPartirDu = null, CancellationToken ct = default) =>
        await ValeurAsync<long>("SELECT tarif_definir(@a::bigint, @p::bigint, @ag::bigint, @prix::numeric, COALESCE(@d::date, CURRENT_DATE))",
            ct, ("a", articleId), ("p", prestationId), ("ag", agenceId), ("prix", prix), ("d", aPartirDu));

    /// <summary>Retire un prix d'agence : le prix de l'entreprise s'applique de nouveau.</summary>
    public Task CloturerPrixAsync(long tarifId, DateOnly? aPartirDu = null, CancellationToken ct = default) =>
        ExecuterAsync("SELECT tarif_cloturer(@t::bigint, COALESCE(@d::date, CURRENT_DATE))", ct, ("t", tarifId), ("d", aPartirDu));
}

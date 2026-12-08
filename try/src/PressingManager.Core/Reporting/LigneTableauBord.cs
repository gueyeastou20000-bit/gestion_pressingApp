namespace PressingManager.Core.Reporting;

/// <summary>Une ligne de la fonction SQL tableau_bord : une agence dans une devise.</summary>
public sealed record LigneTableauBord(
    long AgenceId,
    string? AgenceNom,
    string DeviseCode,
    int NbCommandesPeriode,
    int NbEnAttente,
    int NbEnTraitement,
    int NbTerminees,
    int NbEnRetard,
    decimal ChiffreAffaires,
    decimal EncaisseNet,
    decimal SoldeAPercevoir);

/// <summary>Totaux d'une devise (toutes agences visibles confondues).</summary>
public sealed record TotauxDevise(
    string DeviseCode,
    int NbCommandesPeriode,
    int NbEnAttente,
    int NbEnTraitement,
    int NbTerminees,
    int NbEnRetard,
    decimal ChiffreAffaires,
    decimal EncaisseNet,
    decimal SoldeAPercevoir)
{
    /// <summary>
    /// Les montants ne s'additionnent jamais entre devises : on regroupe par devise.
    /// </summary>
    public static IReadOnlyList<TotauxDevise> Regrouper(IEnumerable<LigneTableauBord> lignes) =>
        lignes.GroupBy(l => l.DeviseCode)
              .OrderBy(g => g.Key, StringComparer.Ordinal)
              .Select(g => new TotauxDevise(
                  g.Key,
                  g.Sum(l => l.NbCommandesPeriode),
                  g.Sum(l => l.NbEnAttente),
                  g.Sum(l => l.NbEnTraitement),
                  g.Sum(l => l.NbTerminees),
                  g.Sum(l => l.NbEnRetard),
                  g.Sum(l => l.ChiffreAffaires),
                  g.Sum(l => l.EncaisseNet),
                  g.Sum(l => l.SoldeAPercevoir)))
              .ToList();
}

namespace PressingManager.Core.Reporting;

public interface IRapportRepository
{
    /// <summary>Appelle tableau_bord(entreprise, début, fin exclue).</summary>
    Task<IReadOnlyList<LigneTableauBord>> ObtenirTableauBordAsync(
        long entrepriseId, PeriodeRapport periode, CancellationToken ct = default);
}

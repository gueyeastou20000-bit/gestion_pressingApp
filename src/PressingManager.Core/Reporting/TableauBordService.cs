namespace PressingManager.Core.Reporting;

public sealed record TableauBordResultat(
    PeriodeRapport Periode,
    IReadOnlyList<LigneTableauBord> Lignes,
    IReadOnlyList<TotauxDevise> TotauxParDevise);

public sealed class TableauBordService
{
    private readonly IRapportRepository _repo;
    private readonly TimeZoneInfo _fuseau;

    public TableauBordService(IRapportRepository repo, TimeZoneInfo? fuseau = null)
    {
        _repo = repo;
        _fuseau = fuseau ?? TimeZoneInfo.Local;
    }

    public Task<TableauBordResultat> DuJourAsync(long entrepriseId, CancellationToken ct = default) =>
        ChargerAsync(entrepriseId, PeriodeRapport.Jour(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, _fuseau).DateTime), _fuseau), ct);

    public async Task<TableauBordResultat> ChargerAsync(
        long entrepriseId, PeriodeRapport periode, CancellationToken ct = default)
    {
        var lignes = await _repo.ObtenirTableauBordAsync(entrepriseId, periode, ct);
        return new TableauBordResultat(periode, lignes, TotauxDevise.Regrouper(lignes));
    }
}

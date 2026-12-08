using PressingManager.Core.Reporting;
using Xunit;

namespace PressingManager.Tests;

public class PeriodeRapportTests
{
    private static readonly TimeZoneInfo Wat =
        TimeZoneInfo.CreateCustomTimeZone("wat", TimeSpan.FromHours(1), "WAT", "WAT");

    [Fact]
    public void Jour_couvre_minuit_a_minuit_dans_le_fuseau()
    {
        var p = PeriodeRapport.Jour(new DateOnly(2026, 11, 28), Wat);
        Assert.Equal(new DateTimeOffset(2026, 11, 28, 0, 0, 0, TimeSpan.FromHours(1)), p.Debut);
        Assert.Equal(new DateTimeOffset(2026, 11, 29, 0, 0, 0, TimeSpan.FromHours(1)), p.FinExclue);
    }

    [Fact]
    public void Semaine_commence_le_lundi_meme_depuis_un_dimanche()
    {
        var p = PeriodeRapport.Semaine(new DateOnly(2026, 11, 29), Wat); // dimanche
        Assert.Equal(new DateOnly(2026, 11, 23), DateOnly.FromDateTime(p.Debut.DateTime));
        Assert.Equal(new DateOnly(2026, 11, 30), DateOnly.FromDateTime(p.FinExclue.DateTime));
    }

    [Fact]
    public void Mois_de_decembre_se_termine_au_1er_janvier_exclu()
    {
        var p = PeriodeRapport.Mois(2026, 12, Wat);
        Assert.Equal(new DateOnly(2027, 1, 1), DateOnly.FromDateTime(p.FinExclue.DateTime));
    }

    [Fact]
    public void Personnalisee_inclut_le_dernier_jour()
    {
        var p = PeriodeRapport.Personnalisee(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), Wat);
        Assert.Equal(new DateOnly(2026, 12, 1), DateOnly.FromDateTime(p.FinExclue.DateTime));
    }

    [Fact]
    public void Personnalisee_refuse_une_fin_avant_le_debut()
    {
        Assert.Throws<ArgumentException>(() =>
            PeriodeRapport.Personnalisee(new DateOnly(2026, 11, 5), new DateOnly(2026, 11, 1), Wat));
    }
}

public class TotauxDeviseTests
{
    [Fact]
    public void Les_devises_ne_sont_jamais_additionnees_entre_elles()
    {
        var totaux = TotauxDevise.Regrouper(new[]
        {
            new LigneTableauBord(1, "A", "XAF", 2, 2, 1, 2, 1, 7000, 4500, 18500),
            new LigneTableauBord(2, "B", "XAF", 1, 0, 0, 0, 0, 1000, 1000, 0),
            new LigneTableauBord(3, "C", "EUR", 1, 0, 0, 0, 0, 10, 10, 0),
        });

        Assert.Equal(2, totaux.Count);
        var xaf = totaux.Single(t => t.DeviseCode == "XAF");
        Assert.Equal(8000m, xaf.ChiffreAffaires);
        Assert.Equal(18500m, xaf.SoldeAPercevoir);
        Assert.Equal(10m, totaux.Single(t => t.DeviseCode == "EUR").ChiffreAffaires);
    }

    [Fact]
    public void Liste_vide_donne_aucun_total()
    {
        Assert.Empty(TotauxDevise.Regrouper(Array.Empty<LigneTableauBord>()));
    }
}

public class TableauBordServiceTests
{
    private sealed class FauxDepot : IRapportRepository
    {
        public PeriodeRapport? Recue;
        public Task<IReadOnlyList<LigneTableauBord>> ObtenirTableauBordAsync(long e, PeriodeRapport p, CancellationToken ct = default)
        {
            Recue = p;
            return Task.FromResult<IReadOnlyList<LigneTableauBord>>(
                new[] { new LigneTableauBord(1, "CLEAN", "XAF", 2, 2, 1, 2, 1, 7000, 4500, 18500) });
        }
    }

    [Fact]
    public async Task Transmet_la_periode_et_regroupe_par_devise()
    {
        var depot = new FauxDepot();
        var service = new TableauBordService(depot, TimeZoneInfo.Utc);
        var p = PeriodeRapport.Jour(new DateOnly(2026, 11, 28), TimeZoneInfo.Utc);

        var r = await service.ChargerAsync(1, p);

        Assert.Same(p, depot.Recue);
        Assert.Equal(18500m, r.TotauxParDevise.Single().SoldeAPercevoir);
    }
}

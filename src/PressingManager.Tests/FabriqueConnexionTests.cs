using Npgsql;
using PressingManager.Infrastructure;
using Xunit;

namespace PressingManager.Tests;

public class FabriqueConnexionTests : IDisposable
{
    private readonly string? _originalEnv;
    private readonly string _tempDir;

    public FabriqueConnexionTests()
    {
        _originalEnv = Environment.GetEnvironmentVariable(FabriqueConnexion.VariableConnexion);
        _tempDir = Path.Combine(Path.GetTempPath(), "PressingTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        GestionnaireConfiguration.DossierConfigPersonnalise = _tempDir;
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(FabriqueConnexion.VariableConnexion, _originalEnv);
        GestionnaireConfiguration.DossierConfigPersonnalise = string.Empty;
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, true);
            }
        }
        catch { }
    }

    [Fact]
    public void Sans_variable_environnement_leve_ConfigurationConnexionException()
    {
        Environment.SetEnvironmentVariable(FabriqueConnexion.VariableConnexion, null);
        var fabrique = new FabriqueConnexion();

        var ex = Assert.Throws<ConfigurationConnexionException>(() => fabrique.ObtenirSource());
        Assert.Contains("PRESSING_CONNECTION", ex.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Variable_vide_leve_ConfigurationConnexionException(string valeur)
    {
        Environment.SetEnvironmentVariable(FabriqueConnexion.VariableConnexion, valeur);
        var fabrique = new FabriqueConnexion();

        var ex = Assert.Throws<ConfigurationConnexionException>(() => fabrique.ObtenirSource());
        Assert.Contains("PRESSING_CONNECTION", ex.Message);
    }

    [Fact]
    public void Source_definie_explicitement_est_renvoyee_par_ObtenirSource()
    {
        var fabrique = new FabriqueConnexion();
        var fakeSource = NpgsqlDataSource.Create("Host=localhost;Database=pressing;Username=test");

        fabrique.DefinirSource(fakeSource);

        Assert.Same(fakeSource, fabrique.ObtenirSource());
        fabrique.Dispose();
    }
}

using System;
using System.IO;
using Xunit;
using PressingManager.Infrastructure;

namespace PressingManager.Tests;

public class GestionnaireConfigurationTests
{
    [Fact]
    public void Chiffrement_et_dechiffrement_DPAPI_restituent_le_texte_initial()
    {
        var secret = "Host=localhost;Database=pressing;Password=SuperSecret123!";
        var protege = GestionnaireConfiguration.Proteger(secret);

        Assert.NotEmpty(protege);
        Assert.NotEqual(secret, protege);
        Assert.DoesNotContain("SuperSecret123!", protege);

        var clair = GestionnaireConfiguration.Deproteger(protege);
        Assert.Equal(secret, clair);
    }

    [Fact]
    public void Donnees_corrompues_ou_vides_renvoient_null_sans_exception()
    {
        Assert.Null(GestionnaireConfiguration.Deproteger(null));
        Assert.Null(GestionnaireConfiguration.Deproteger(""));
        Assert.Null(GestionnaireConfiguration.Deproteger("CeciNEstPasDuBase64Valide!!"));
        Assert.Null(GestionnaireConfiguration.Deproteger(Convert.ToBase64String(new byte[] { 1, 2, 3, 4, 5 })));
    }

    [Fact]
    public void Variable_environnement_est_prioritaire_sur_fichier_local()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "PressingTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        GestionnaireConfiguration.DossierConfigPersonnalise = tempDir;

        var variableNom = GestionnaireConfiguration.VariableConnexion;
        var valeurEnv = "Host=serveur-env;Database=pressing;Password=EnvPassword";
        var backup = Environment.GetEnvironmentVariable(variableNom);

        try
        {
            // Écrit un fichier local
            GestionnaireConfiguration.EnregistrerConfiguration("Host=serveur-fichier;Database=pressing;Password=FichierPassword");

            // Avec variable d'environnement : elle gagne
            Environment.SetEnvironmentVariable(variableNom, valeurEnv);
            var resAvecEnv = GestionnaireConfiguration.ObtenirChaineConnexion();
            Assert.Equal(valeurEnv, resAvecEnv);

            // Sans variable d'environnement (chaîne vide) : le fichier local gagne
            Environment.SetEnvironmentVariable(variableNom, "");
            var resSansEnv = GestionnaireConfiguration.ObtenirChaineConnexion();
            Assert.Equal("Host=serveur-fichier;Database=pressing;Password=FichierPassword", resSansEnv);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variableNom, backup);
            GestionnaireConfiguration.DossierConfigPersonnalise = string.Empty;
            try
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, true);
                }
            }
            catch { }
        }
    }
}

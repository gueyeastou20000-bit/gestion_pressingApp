using PressingManager.Core.Security;
using Xunit;

namespace PressingManager.Tests;

public class HacheurMotDePasseTests
{
    [Fact]
    public void Le_bon_mot_de_passe_est_accepte()
    {
        var hash = HacheurMotDePasse.Hacher("adminclean");

        Assert.True(HacheurMotDePasse.Verifier("adminclean", hash));
    }

    [Theory]
    [InlineData("Adminclean")]
    [InlineData("adminclean ")]
    [InlineData("")]
    [InlineData("autre")]
    public void Un_mauvais_mot_de_passe_est_refuse(string essai)
    {
        var hash = HacheurMotDePasse.Hacher("adminclean");

        Assert.False(HacheurMotDePasse.Verifier(essai, hash));
    }

    [Fact]
    public void Deux_hashs_du_meme_mot_de_passe_different_mais_tous_deux_valides()
    {
        var a = HacheurMotDePasse.Hacher("secret123");
        var b = HacheurMotDePasse.Hacher("secret123");

        Assert.NotEqual(a, b);
        Assert.True(HacheurMotDePasse.Verifier("secret123", a));
        Assert.True(HacheurMotDePasse.Verifier("secret123", b));
    }

    [Fact]
    public void Le_hash_ne_contient_pas_le_mot_de_passe()
    {
        var hash = HacheurMotDePasse.Hacher("adminclean");

        Assert.DoesNotContain("adminclean", hash);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("pas du base64 !!")]
    [InlineData("AAAA")]
    [InlineData("$2a$12$abcdefghijklmnopqrstuuABCDEFGHIJKLMNOPQRSTUVWXYZ012345")] // un hash bcrypt n'est pas accepté
    public void Un_hash_absent_ou_illisible_est_refuse_sans_exception(string? hash)
    {
        Assert.False(HacheurMotDePasse.Verifier("adminclean", hash));
    }

    [Fact]
    public void Un_mot_de_passe_nul_est_refuse()
    {
        var hash = HacheurMotDePasse.Hacher("adminclean");

        Assert.False(HacheurMotDePasse.Verifier(null, hash));
    }

    [Fact]
    public void Hacher_refuse_un_mot_de_passe_nul()
    {
        Assert.Throws<ArgumentNullException>(() => HacheurMotDePasse.Hacher(null!));
    }
}

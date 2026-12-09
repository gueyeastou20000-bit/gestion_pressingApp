using Npgsql;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Data;

namespace PressingManager.Infrastructure.Organisation;

public sealed record InfosEntreprise(string Nom, string? Telephone, string? Email, string? Adresse,
    string? NumeroFiscal, string DeviseCode, bool ALogo);

public sealed record DeviseChoix(string Code, string Nom, string Symbole)
{
    public override string ToString() => $"{Code} – {Nom}";
}

/// <summary>Clés des paramètres métier (table parametre) et leurs valeurs par défaut.</summary>
public static class ClesParametre
{
    public const string DelaiRetraitJours = "commande.delai_retrait_jours";
    public const string TauxTaxe = "commande.taux_taxe_pourcent";
    public const string PiedDeRecu = "recu.pied_de_page";
    public const string AfficherLogo = "recu.afficher_logo";
    public const string DelaiDecisionNonReclame = "non_reclame.delai_decision_jours";
    public const string DelaiDernierAvertissement = "delai_dernier_avertissement_jours";
    public const string ClientRegulierJours = "client.regulier_jours";
    public const string ClientRegulierCommandes = "client.regulier_nb_commandes";
    public const string IndicatifPays = "client.indicatif_pays";

    public static readonly IReadOnlyDictionary<string, string> Defauts = new Dictionary<string, string>
    {
        [DelaiRetraitJours] = "3",
        [TauxTaxe] = "0",
        [PiedDeRecu] = "Merci de votre confiance",
        [AfficherLogo] = "true",
        [DelaiDecisionNonReclame] = "30",
        [DelaiDernierAvertissement] = "15",
        [ClientRegulierJours] = "90",
        [ClientRegulierCommandes] = "5",
        [IndicatifPays] = "237"
    };
}

/// <summary>
/// Identité de l'entreprise et paramètres métier. Les contrôles (droit ENTREPRISE_PARAMETRER, valeurs valides)
/// sont faits par les fonctions de la migration 017 ; ce dépôt ne fait que les appeler.
/// </summary>
public sealed class ParametreDepot : DepotBase
{
    public ParametreDepot(NpgsqlDataSource source, Func<ContexteSession?> contexte) : base(source, contexte) { }

    public async Task<InfosEntreprise?> LireEntrepriseAsync(CancellationToken ct = default)
    {
        var liste = await ListeAsync(
            "SELECT nom, telephone, email, adresse, numero_fiscal, devise_code, (logo IS NOT NULL) AS a_logo " +
            "FROM entreprise WHERE id = @e::bigint",
            r => new InfosEntreprise(Texte(r, "nom") ?? "", Texte(r, "telephone"), Texte(r, "email"), Texte(r, "adresse"),
                Texte(r, "numero_fiscal"), Texte(r, "devise_code") ?? "XAF", Booleen(r, "a_logo")),
            ct, ("e", Session?.EntrepriseId));
        return liste.FirstOrDefault();
    }

    public Task<List<DeviseChoix>> ListerDevisesAsync(CancellationToken ct = default) =>
        ListeAsync("SELECT code, nom, symbole FROM devise WHERE actif ORDER BY code",
            r => new DeviseChoix(r.GetString(0), r.GetString(1), r.GetString(2)), ct);

    public Task EnregistrerEntrepriseAsync(string nom, string? telephone, string? email, string? adresse,
        string? numeroFiscal, string? devise, CancellationToken ct = default) =>
        ExecuterAsync(
            "SELECT entreprise_enregistrer(@nom::text, @tel::text, @email::text, @adresse::text, @fiscal::text, @devise::text)",
            ct, ("nom", nom), ("tel", telephone), ("email", email), ("adresse", adresse), ("fiscal", numeroFiscal),
            ("devise", devise));

    /// <summary>Définit le logo (PNG ou JPEG). Octets nuls : retire le logo.</summary>
    public Task DefinirLogoAsync(byte[]? contenu, CancellationToken ct = default) =>
        ExecuterAsync("SELECT entreprise_logo_definir(@logo::bytea)", ct, ("logo", contenu));

    /// <summary>Paramètres enregistrés complétés par les valeurs par défaut.</summary>
    public async Task<Dictionary<string, string>> LireParametresAsync(CancellationToken ct = default)
    {
        var resultat = new Dictionary<string, string>(ClesParametre.Defauts);
        var lignes = await ListeAsync("SELECT cle, valeur FROM parametres_lister()",
            r => (Cle: r.GetString(0), Valeur: Texte(r, "valeur")), ct);
        foreach (var (cle, valeur) in lignes)
            if (valeur is not null) resultat[cle] = valeur;
        return resultat;
    }

    public Task EnregistrerParametreAsync(string cle, string valeur, CancellationToken ct = default) =>
        ExecuterAsync("SELECT parametre_enregistrer(@cle::text, @valeur::text)", ct, ("cle", cle), ("valeur", valeur));
}
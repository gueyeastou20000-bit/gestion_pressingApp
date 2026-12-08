using System.Data;
using Npgsql;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Data;

namespace PressingManager.Infrastructure.Rapports;

/// <summary>Rapports du CDC §4.15 disponibles.</summary>
public enum TypeRapport
{
    ChiffreAffaires,
    Encaissements,
    ActiviteCommandes,
    Depenses,
    BeneficeEstime,
    SoldesClients,
    PerformanceAgences,
    PerformanceLivreurs
}

/// <summary>
/// Rapports de ventes et d'activité. Les droits (RAPPORT_AGENCE / RAPPORT_CONSOLIDE) et la limitation
/// du gérant à ses agences (EF-150) sont appliqués par la base.
/// Le résultat est une DataTable : affichage direct dans un DataGrid (ItemsSource = table.DefaultView)
/// et export PDF/Excel par le module concerné.
/// </summary>
public sealed class RapportDepot : DepotBase
{
    public RapportDepot(NpgsqlDataSource source, Func<ContexteSession?> contexte) : base(source, contexte) { }

    /// <summary>Titre affiché pour chaque rapport.</summary>
    public static string Titre(TypeRapport type) => type switch
    {
        TypeRapport.ChiffreAffaires => "Chiffre d'affaires",
        TypeRapport.Encaissements => "Encaissements par moyen de paiement",
        TypeRapport.ActiviteCommandes => "Activité des commandes",
        TypeRapport.Depenses => "Dépenses par catégorie",
        TypeRapport.BeneficeEstime => "Bénéfice estimé (indicatif)",
        TypeRapport.SoldesClients => "Soldes clients",
        TypeRapport.PerformanceAgences => "Performance des agences",
        TypeRapport.PerformanceLivreurs => "Performance des livreurs",
        _ => type.ToString()
    };

    /// <summary>
    /// Charge un rapport sur la période [debut ; fin[ (fin exclue).
    /// agenceId nul = toutes les agences autorisées (permission RAPPORT_CONSOLIDE nécessaire).
    /// </summary>
    public Task<DataTable> ChargerAsync(TypeRapport type, DateTimeOffset debut, DateTimeOffset fin, long? agenceId,
        long? caissierId = null, CancellationToken ct = default)
    {
        if (fin <= debut && type != TypeRapport.SoldesClients)
            throw new OperationRefuseeException("La date de fin doit être postérieure à la date de début.", estDroitManquant: false);

        var sql = type switch
        {
            TypeRapport.ChiffreAffaires =>
                "SELECT jour AS \"Jour\", agence_code AS \"Agence\", devise_code AS \"Devise\", nb_commandes AS \"Commandes\", " +
                "chiffre_affaires AS \"Chiffre d'affaires\", remises AS \"Remises\" " +
                "FROM rapport_chiffre_affaires(@d::timestamptz, @f::timestamptz, @a::bigint)",
            TypeRapport.Encaissements =>
                "SELECT agence_code AS \"Agence\", moyen_paiement AS \"Moyen de paiement\", devise_code AS \"Devise\", " +
                "nb_operations AS \"Opérations\", total_paye AS \"Payé\", total_rembourse AS \"Remboursé\", net AS \"Net\" " +
                "FROM rapport_encaissements(@d::timestamptz, @f::timestamptz, @a::bigint, @c::bigint)",
            TypeRapport.ActiviteCommandes =>
                "SELECT agence_code AS \"Agence\", deposees AS \"Déposées\", en_attente AS \"En attente\", " +
                "en_traitement AS \"En traitement\", terminees AS \"Prêtes\", livrees AS \"Livrées\", annulees AS \"Annulées\", " +
                "abandonnees AS \"Non réclamées\", " +
                "en_retard AS \"En retard\" FROM rapport_activite_commandes(@d::timestamptz, @f::timestamptz, @a::bigint)",
            TypeRapport.Depenses =>
                "SELECT agence_code AS \"Agence\", categorie AS \"Catégorie\", devise_code AS \"Devise\", " +
                "nb_depenses AS \"Nombre\", total AS \"Total\" FROM rapport_depenses(@d::timestamptz, @f::timestamptz, @a::bigint)",
            TypeRapport.BeneficeEstime =>
                "SELECT agence_code AS \"Agence\", devise_code AS \"Devise\", encaissements AS \"Encaissements\", " +
                "depenses AS \"Dépenses\", benefice_estime AS \"Bénéfice estimé\" " +
                "FROM rapport_benefice(@d::timestamptz, @f::timestamptz, @a::bigint)",
            TypeRapport.SoldesClients =>
                "SELECT numero AS \"Commande\", agence_code AS \"Agence\", client AS \"Client\", telephone AS \"Téléphone\", " +
                "statut_commande AS \"Statut\", date_depot AS \"Dépôt\", montant_total AS \"Total\", net_paye AS \"Payé\", " +
                "solde_restant AS \"Reste dû\", devise_code AS \"Devise\", anciennete_jours AS \"Ancienneté (jours)\" " +
                "FROM rapport_soldes_clients(@a::bigint, NULL::bigint)",
            TypeRapport.PerformanceAgences =>
                "SELECT agence_code AS \"Code\", agence_nom AS \"Agence\", devise_code AS \"Devise\", nb_commandes AS \"Commandes\", " +
                "chiffre_affaires AS \"Chiffre d'affaires\", panier_moyen AS \"Panier moyen\", nb_retards AS \"Retards\" " +
                "FROM rapport_performance_agences(@d::timestamptz, @f::timestamptz)",
            TypeRapport.PerformanceLivreurs =>
                "SELECT livreur AS \"Livreur\", effectuees AS \"Effectuées\", echecs AS \"Échecs\", " +
                "taux_reussite AS \"Réussite (%)\", delai_moyen_minutes AS \"Délai moyen (min)\" " +
                "FROM rapport_performance_livreurs(@d::timestamptz, @f::timestamptz, @a::bigint)",
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };

        // On ne transmet que les paramètres présents dans la requête.
        var parametres = new List<(string, object?)>();
        if (sql.Contains("@d::")) parametres.Add(("d", debut));
        if (sql.Contains("@f::")) parametres.Add(("f", fin));
        if (sql.Contains("@a::")) parametres.Add(("a", agenceId));
        if (sql.Contains("@c::")) parametres.Add(("c", caissierId));
        return TableAsync(sql, ct, parametres.ToArray());
    }

    /// <summary>Période d'une journée locale (fin exclue).</summary>
    public static (DateTimeOffset Debut, DateTimeOffset Fin) Jour(DateOnly jour)
    {
        var debut = new DateTimeOffset(jour.ToDateTime(TimeOnly.MinValue), TimeZoneInfo.Local.GetUtcOffset(jour.ToDateTime(TimeOnly.MinValue)));
        return (debut, debut.AddDays(1));
    }

    /// <summary>Période d'un mois local (fin exclue).</summary>
    public static (DateTimeOffset Debut, DateTimeOffset Fin) Mois(int annee, int mois)
    {
        var premier = new DateTime(annee, mois, 1);
        var debut = new DateTimeOffset(premier, TimeZoneInfo.Local.GetUtcOffset(premier));
        var suivant = premier.AddMonths(1);
        return (debut, new DateTimeOffset(suivant, TimeZoneInfo.Local.GetUtcOffset(suivant)));
    }
}

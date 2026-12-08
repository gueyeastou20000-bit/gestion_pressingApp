using System.Data;
using System.Globalization;
using System.Text;
using Npgsql;
using PressingManager.Core.IA;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Clients;
using PressingManager.Infrastructure.Commandes;
using PressingManager.Infrastructure.Email;
using PressingManager.Infrastructure.Licences;
using PressingManager.Infrastructure.Livraisons;
using PressingManager.Infrastructure.Organisation;
using PressingManager.Infrastructure.Rapports;

namespace PressingManager.Infrastructure.IA;

/// <summary>
/// Fournit au service RAG des documents compacts issus des données réelles de l'entreprise
/// (commandes, clients, chiffre d'affaires, livraisons, e-mails programmés, licence).
/// Chaque requête est filtrée par les permissions de l'utilisateur et par l'isolation RLS.
/// </summary>
public sealed class FournisseurDonneesRag
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    private readonly NpgsqlDataSource _source;
    private readonly Func<ContexteSession?> _contexte;
    private readonly Func<string, bool> _aPermission;

    public FournisseurDonneesRag(
        NpgsqlDataSource source,
        Func<ContexteSession?> contexte,
        Func<string, bool> aPermission)
    {
        _source = source;
        _contexte = contexte;
        _aPermission = aPermission;
    }

    public async Task<IReadOnlyList<DocumentRag>> CollecterContexteMetierAsync(
        string question,
        long? agenceId,
        CancellationToken ct = default)
    {
        var docs = new List<DocumentRag>();
        var q = question.ToLowerInvariant();
        var ctx = _contexte();
        if (ctx?.EntrepriseId is null) return docs;

        // 1. Statut licence & quotas (toujours léger et utile)
        try
        {
            var lic = await new LicenceDepot(_source, _contexte).LireStatutCourantAsync(ct);
            docs.Add(new DocumentRag(
                "live-licence",
                "Licence active",
                $"Plan {lic.TypeLicence} ({lic.Etat})",
                $"Plan: {lic.LibellePlan}. {lic.ResumeEmployes}. {lic.ResumeMessagesIa}. Contexte max autorisé: {lic.ContexteIaMax} tokens. " +
                $"IA en ligne Gemini: {(lic.IaEnLigneAutorisee ? "autorisée" : "non autorisée")}. Fiches PDF: {(lic.IaFichesAutorisees ? "oui" : "non")}. E-mails programmés: {(lic.IaEmailsProgrammesAutorises ? "oui" : "non")}.",
                new[] { "licence", "abonnement", "quota", "employe", "message", "credit", "plan", "free", "max", "premium" }));
        }
        catch { }

        // 2. Activité / Chiffre d'affaires / Rapports
        if ((Contient(q, "analyse", "ca", "chiffre", "vente", "benefice", "depense", "activite", "bilan", "rapport", "fiche", "performance", "mois", "semaine", "jour", "retard", "impaye", "solde")
            || docs.Count <= 1) && (_aPermission(Permissions.RapportAgence) || _aPermission(Permissions.RapportConsolide)))
        {
            try
            {
                var depot = new RapportDepot(_source, _contexte);
                var debut = new DateTimeOffset(DateTime.Today.AddDays(-30), TimeZoneInfo.Local.GetUtcOffset(DateTime.Today.AddDays(-30)));
                var fin = new DateTimeOffset(DateTime.Today.AddDays(1), TimeZoneInfo.Local.GetUtcOffset(DateTime.Today.AddDays(1)));

                var caTable = await depot.ChargerAsync(TypeRapport.ChiffreAffaires, debut, fin, agenceId, ct: ct);
                var actTable = await depot.ChargerAsync(TypeRapport.ActiviteCommandes, debut, fin, agenceId, ct: ct);
                var benTable = await depot.ChargerAsync(TypeRapport.BeneficeEstime, debut, fin, agenceId, ct: ct);

                var sb = new StringBuilder("Période 30 derniers jours : ");
                if (caTable.Rows.Count > 0)
                {
                    var totalCa = SommeColonne(caTable, "Chiffre d'affaires");
                    var totalCmd = SommeColonne(caTable, "Commandes");
                    sb.Append($"CA total={totalCa:N0}, Nb commandes={totalCmd:N0}. ");
                }
                if (actTable.Rows.Count > 0)
                {
                    var enAttente = SommeColonne(actTable, "En attente");
                    var enTrait = SommeColonne(actTable, "En traitement");
                    var pretes = SommeColonne(actTable, "Prêtes");
                    var enRetard = SommeColonne(actTable, "En retard");
                    sb.Append($"En attente={enAttente:N0}, En traitement={enTrait:N0}, Prêtes={pretes:N0}, En retard={enRetard:N0}. ");
                }
                if (benTable.Rows.Count > 0)
                {
                    var enc = SommeColonne(benTable, "Encaissements");
                    var dep = SommeColonne(benTable, "Dépenses");
                    var ben = SommeColonne(benTable, "Bénéfice estimé");
                    sb.Append($"Encaissements={enc:N0}, Dépenses={dep:N0}, Bénéfice estimé={ben:N0}.");
                }

                docs.Add(new DocumentRag(
                    "live-analyse-30j",
                    "Données 30 jours",
                    "Synthèse financière et activité (30 jours)",
                    sb.ToString(),
                    new[] { "analyse", "chiffre", "affaires", "benefice", "depense", "commande", "retard", "encaissement", "rapport", "fiche" }));
            }
            catch { }
        }

        // 3. Commandes récentes & impayées
        if (_aPermission(Permissions.CommandeConsulter) &&
            Contient(q, "commande", "cmd", "retard", "impaye", "solde", "prete", "retrait", "fiche", "suivi"))
        {
            try
            {
                var cmds = await new CommandeDepot(_source, _contexte).RechercherAsync(null, null, 15, ct);
                if (cmds.Count > 0)
                {
                    var resume = string.Join(" | ", cmds.Take(12).Select(c =>
                        $"{c.Numero} ({c.Client}, {c.Statut}, total={c.MontantTotal:N0} {c.Devise}, reste={c.SoldeRestant:N0}{(c.EnRetard ? ", RETARD" : "")})"));
                    docs.Add(new DocumentRag(
                        "live-commandes",
                        "Commandes récentes",
                        "Dernières commandes de l'agence",
                        resume,
                        new[] { "commande", "cmd", "retard", "solde", "client", "statut", "fiche" }));
                }
            }
            catch { }
        }

        // 4. Clients (utile pour e-mails programmés, fiches clients, fidélité)
        if (_aPermission(Permissions.ClientConsulter) &&
            Contient(q, "client", "mail", "email", "relance", "programme", "fiche", "fidelite", "regulier", "telephone"))
        {
            try
            {
                var clients = await new ClientDepot(_source, _contexte).ListerAsync(20, 0, ct);
                if (clients.Count > 0)
                {
                    var resume = string.Join(" | ", clients.Take(15).Select(c =>
                        $"ID={c.Id} {c.Numero} {c.NomComplet} (tél:{c.Telephone}, email:{c.Email ?? "aucun"}, consent:{(c.ConsentementEmail ? "oui" : "non")}, dû:{c.SoldeDu:N0})"));
                    docs.Add(new DocumentRag(
                        "live-clients",
                        "Clients",
                        "Clients actifs (avec e-mail et solde)",
                        resume,
                        new[] { "client", "email", "mail", "relance", "programme", "fiche", "solde" }));
                }
            }
            catch { }
        }

        // 5. Livraisons en cours
        if ((_aPermission(Permissions.LivraisonDemander) || _aPermission(Permissions.LivraisonAffecter) || _aPermission(Permissions.LivraisonExecuter))
            && Contient(q, "livraison", "livreur", "tournee", "qr", "colis", "zone"))
        {
            try
            {
                var livs = await new PostgresLivraisonRepository(_source, _contexte).ListerAsync(null, ct);
                if (livs.Count > 0)
                {
                    var resume = string.Join(" | ", livs.Take(10).Select(l =>
                        $"LIV#{l.Id} Cmd {l.NumeroCommande} ({l.Client}, {l.Zone}, {l.Statut}, livreur:{l.Livreur ?? "non affecté"})"));
                    docs.Add(new DocumentRag(
                        "live-livraisons",
                        "Livraisons",
                        "Livraisons récentes et en cours",
                        resume,
                        new[] { "livraison", "livreur", "tournee", "zone", "statut" }));
                }
            }
            catch { }
        }

        // 6. E-mails en attente / programmés
        if ((_aPermission(Permissions.EmailJournalConsulter) || _aPermission(Permissions.EmailParametrer))
            && Contient(q, "email", "mail", "programme", "envoi", "relance", "echec"))
        {
            try
            {
                var emails = await new PostgresJournalEmailRepository(_source, _contexte).ListerAsync("EN_ATTENTE", ct);
                if (emails.Count > 0)
                {
                    var resume = string.Join(" | ", emails.Take(8).Select(e =>
                        $"#{e.Id} {e.TypeEmail} -> {e.DestinataireEmail} prévu {e.ProchaineTentative.ToLocalTime():dd/MM HH:mm}"));
                    docs.Add(new DocumentRag(
                        "live-emails-attente",
                        "E-mails en attente",
                        "File d'attente et e-mails programmés",
                        resume,
                        new[] { "email", "mail", "programme", "envoi", "attente" }));
                }
            }
            catch { }
        }

        return docs;
    }

    private static bool Contient(string q, params string[] mots) =>
        mots.Any(m => q.Contains(m, StringComparison.OrdinalIgnoreCase));

    private static decimal SommeColonne(DataTable table, string nomColonne)
    {
        if (!table.Columns.Contains(nomColonne)) return 0m;
        decimal total = 0;
        foreach (DataRow row in table.Rows)
        {
            if (row[nomColonne] is DBNull) continue;
            if (decimal.TryParse(Convert.ToString(row[nomColonne], CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out var val))
                total += val;
        }
        return total;
    }
}

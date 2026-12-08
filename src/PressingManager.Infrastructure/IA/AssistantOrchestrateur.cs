using System.Data;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Npgsql;
using PressingManager.Core.Email;
using PressingManager.Core.IA;
using PressingManager.Core.Licences;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Clients;
using PressingManager.Infrastructure.Commandes;
using PressingManager.Infrastructure.Email;
using PressingManager.Infrastructure.Licences;
using PressingManager.Infrastructure.Organisation;
using PressingManager.Infrastructure.Rapports;

namespace PressingManager.Infrastructure.IA;

public sealed record ActionExecutee(
    string TypeAction,
    bool Succes,
    string Description,
    string? CheminFichier = null,
    long? EmailId = null);

public sealed record ReponseAssistant(
    string ReponseTexte,
    FournisseurIaActif Fournisseur,
    string Modele,
    TimeSpan Duree,
    int ContexteUtilise,
    IReadOnlyList<string> SourcesRag,
    IReadOnlyList<ActionExecutee> Actions,
    StatutLicence LicenceActualisee,
    bool ACompacteHistorique,
    bool CreditPayantUtilise);

/// <summary>
/// Orchestrateur principal de l'assistant IA :
/// 1. Vérifie les droits de licence (FREE / MAX / PREMIUM) et les quotas/crédits.
/// 2. Récupère uniquement le contexte pertinent via le service RAG (connaissance appli + SQL live).
/// 3. Prépare l'historique compacté (JSON GZip) dans la limite de contexte (25k–40k).
/// 4. Interroge le fournisseur choisi (Local Qwen 3.5 2B thinking OFF ou Gemini en ligne).
/// 5. Exécute les actions demandées (fiches PDF, e-mails programmés), compacte au fur et à mesure
///    et sauvegarde en JSON compressé.
/// </summary>
public sealed partial class AssistantOrchestrateur
{
    private readonly NpgsqlDataSource _source;
    private readonly Func<ContexteSession?> _contexte;
    private readonly Func<string, bool> _aPermission;
    private readonly ConfigurationIaDepot _configDepot;
    private readonly LicenceDepot _licenceDepot;
    private readonly IClientIa _localClient;
    private readonly IClientIa _geminiClient;
    private readonly ServiceRag _rag = new();
    private readonly ServiceCompactionConversation _compaction = new();
    private readonly GenerateurFichePdf _generateurPdf = new();

    public AssistantOrchestrateur(
        NpgsqlDataSource source,
        Func<ContexteSession?> contexte,
        Func<string, bool> aPermission,
        ISecretProtector protecteur,
        IClientIa? localClient = null,
        IClientIa? geminiClient = null)
    {
        _source = source;
        _contexte = contexte;
        _aPermission = aPermission;
        _configDepot = new ConfigurationIaDepot(source, protecteur, contexte);
        _licenceDepot = new LicenceDepot(source, contexte);
        _localClient = localClient ?? new ClientOllamaQwen();
        _geminiClient = geminiClient ?? new ClientGemini();
    }

    public Task<ConfigurationIa> ChargerConfigurationAsync(CancellationToken ct = default) =>
        _configDepot.LireConfigurationAsync(ct);

    public Task EnregistrerConfigurationAsync(ConfigurationIa config, CancellationToken ct = default) =>
        _configDepot.EnregistrerConfigurationAsync(config, ct);

    public Task<StatutLicence> ChargerLicenceAsync(CancellationToken ct = default) =>
        _licenceDepot.LireStatutCourantAsync(ct);

    public Task<FilConversationCompacte> ChargerConversationAsync(string cleFil = "principal", CancellationToken ct = default) =>
        _configDepot.ChargerConversationAsync(cleFil, ct);

    public async Task<bool> TesterOllamaAsync(string url, CancellationToken ct = default) =>
        await _localClient.EstDisponibleAsync(new ConfigurationIa(OllamaUrl: url), ct);

    public async Task<IReadOnlyList<string>> ListerModelesLocauxAsync(string url, CancellationToken ct = default) =>
        _localClient is ClientOllamaQwen ollama ? await ollama.ListerModelesAsync(url, ct) : Array.Empty<string>();

    public async Task<ReponseAssistant> EnvoyerMessageAsync(
        string question,
        FilConversationCompacte fil,
        ModeFournisseurIa? modeForce = null,
        long? agenceId = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(question))
            throw new ArgumentException("La question ne peut pas être vide.", nameof(question));

        var config = await _configDepot.LireConfigurationAsync(ct);
        if (modeForce is not null)
            config = config with { Mode = modeForce.Value };

        var licence = await _licenceDepot.LireStatutCourantAsync(ct);
        var client = await ChoisirClientAsync(config, licence, ct);
        var estGemini = client.Fournisseur == FournisseurIaActif.Gemini;

        // 1. Vérifier la licence avant l'appel modèle
        var verif = ReglesLicence.VerifierMessageIa(licence, estGemini);
        if (!verif.Autorise)
            throw new OperationRefuseeException(verif.Raison!, estDroitManquant: false);

        // 2. Appliquer la limite de contexte (25k à 40k, bornée par la licence et sans thinking par défaut)
        var ctxEffectif = ReglesLicence.ClamperContexte(config.ContexteBorne, licence);
        config = config with
        {
            LimiteContexte = ctxEffectif,
            ThinkingActif = false // Garantit la mise en OFF du mode thinking pour éviter les longues réflexions
        };

        // 3. RAG au bon moment : appli + données métier ciblées
        var fournisseurRag = new FournisseurDonneesRag(_source, _contexte, _aPermission);
        var docsMetier = await fournisseurRag.CollecterContexteMetierAsync(question, agenceId, ct);
        var rag = _rag.RechercherContexte(question, docsMetier, topK: 5, budgetTokens: 2800);

        // 4. Fenêtre compactée de l'historique
        var budgetHistorique = Math.Clamp((int)(ctxEffectif * 0.25), 2000, 7500);
        var historiquePrompt = ServiceCompactionConversation.ConstruireFenetrePrompt(fil, budgetHistorique);

        var promptSysteme = ConstruirePromptSysteme(rag.ContexteFormate, licence);

        // 5. Appel au modèle (Local Qwen 3.5 2B ou Gemini)
        var reponseIa = await client.GenererAsync(
            new RequeteIa(promptSysteme, historiquePrompt, question.Trim(), config, MaxTokensSortie: 1100), ct);

        // 6. Décompter le quota / crédit supplémentaire en base
        var tokensTotaux = reponseIa.TokensEntreeEstimes + reponseIa.TokensSortieEstimes;
        var conso = await _licenceDepot.ConsommerMessageIaAsync(client.Fournisseur, tokensTotaux, ct);

        // 7. Analyser et exécuter les actions éventuelles (fiches PDF, e-mails programmés)
        var (texteNettoye, actions) = await ExecuterActionsDepuisReponseAsync(reponseIa.Texte, licence, agenceId, ct);

        // 8. Sauvegarder les messages sous forme de JSON compressé + compacter progressivement
        var msgUser = new MessageIa(RoleMessageIa.Utilisateur, question.Trim(), DateTimeOffset.UtcNow);
        var resumeActions = actions.Count > 0
            ? string.Join("; ", actions.Select(a => $"{a.TypeAction}:{(a.Succes ? "OK" : "ERR")}"))
            : null;
        var msgBot = new MessageIa(
            RoleMessageIa.Assistant,
            texteNettoye,
            DateTimeOffset.UtcNow,
            resumeActions,
            reponseIa.TokensSortieEstimes);

        fil.Messages.Add(StockageConversationCompressee.VersEssentiel(msgUser));
        fil.Messages.Add(StockageConversationCompressee.VersEssentiel(msgBot));

        var aCompacte = await _compaction.CompacterSiNecessaireAsync(
            fil,
            ctxEffectif,
            resumeurIa: async (bloc, token) =>
            {
                // Compaction assistée par l'IA locale/active si rapide, sinon repli déterministe intégré
                if (bloc.Length > 4000) return null;
                try
                {
                    var r = await client.GenererAsync(new RequeteIa(
                        "Résume cet historique en français en 3 phrases courtes maximum, en conservant chiffres, noms de clients, numéros de commande et décisions.",
                        Array.Empty<MessageIa>(),
                        bloc,
                        config with { ThinkingActif = false },
                        MaxTokensSortie: 220), token);
                    return r.Texte;
                }
                catch { return null; }
            },
            ct: ct);

        await _configDepot.SauvegarderConversationAsync(fil, "principal", ct);

        var licenceActualisee = await _licenceDepot.LireStatutCourantAsync(ct);

        return new ReponseAssistant(
            texteNettoye,
            reponseIa.Fournisseur,
            reponseIa.ModeleUtilise,
            reponseIa.Duree,
            ctxEffectif,
            rag.ExtraitsSelectionnes.Select(d => d.Titre).ToList(),
            actions,
            licenceActualisee,
            aCompacte,
            conso.EstMessageSup);
    }

    public async Task<bool> CompacterManuellementAsync(FilConversationCompacte fil, CancellationToken ct = default)
    {
        var config = await _configDepot.LireConfigurationAsync(ct);
        var ok = await _compaction.CompacterSiNecessaireAsync(fil, config.ContexteBorne, forcer: true, ct: ct);
        await _configDepot.SauvegarderConversationAsync(fil, "principal", ct);
        return ok;
    }

    public async Task ReinitialiserConversationAsync(FilConversationCompacte fil, CancellationToken ct = default)
    {
        fil.Resume = null;
        fil.Messages.Clear();
        await _configDepot.SauvegarderConversationAsync(fil, "principal", ct);
    }

    public async Task<ActionExecutee> GenererFicheAnalyseDirecteAsync(int jours = 30, long? agenceId = null, string? commentaire = null, CancellationToken ct = default)
    {
        var licence = await _licenceDepot.LireStatutCourantAsync(ct);
        var verif = ReglesLicence.VerifierFiches(licence);
        if (!verif.Autorise)
            return new ActionExecutee("FICHE_ANALYSE", false, verif.Raison!);

        var ent = await new ParametreDepot(_source, _contexte).LireEntrepriseAsync(ct);
        var depot = new RapportDepot(_source, _contexte);
        var debut = new DateTimeOffset(DateTime.Today.AddDays(-jours), TimeZoneInfo.Local.GetUtcOffset(DateTime.Today.AddDays(-jours)));
        var fin = new DateTimeOffset(DateTime.Today.AddDays(1), TimeZoneInfo.Local.GetUtcOffset(DateTime.Today.AddDays(1)));

        var ca = await depot.ChargerAsync(TypeRapport.ChiffreAffaires, debut, fin, agenceId, ct: ct);
        ca.TableName = $"Chiffre d'affaires ({jours} derniers jours)";
        var act = await depot.ChargerAsync(TypeRapport.ActiviteCommandes, debut, fin, agenceId, ct: ct);
        var ben = await depot.ChargerAsync(TypeRapport.BeneficeEstime, debut, fin, agenceId, ct: ct);

        var kpis = new Dictionary<string, string>
        {
            ["Période analysée"] = $"{DateTime.Today.AddDays(-jours):dd/MM/yyyy} au {DateTime.Today:dd/MM/yyyy}",
            ["Chiffre d'affaires"] = $"{Somme(ca, "Chiffre d'affaires"):N0} {ent?.DeviseCode ?? "XAF"}",
            ["Commandes créées"] = $"{Somme(ca, "Commandes"):N0}",
            ["Commandes en attente / traitement"] = $"{Somme(act, "En attente") + Somme(act, "En traitement"):N0}",
            ["Commandes en retard"] = $"{Somme(act, "En retard"):N0}",
            ["Encaissements nets"] = $"{Somme(ben, "Encaissements"):N0} {ent?.DeviseCode ?? "XAF"}",
            ["Dépenses"] = $"{Somme(ben, "Dépenses"):N0} {ent?.DeviseCode ?? "XAF"}",
            ["Bénéfice estimé"] = $"{Somme(ben, "Bénéfice estimé"):N0} {ent?.DeviseCode ?? "XAF"}"
        };

        var chemin = _generateurPdf.GenererFicheAnalyse(ent, $"{jours} derniers jours", kpis, ca, commentaire);
        return new ActionExecutee("FICHE_ANALYSE", true, $"Fiche d'analyse générée ({Path.GetFileName(chemin)}).", chemin);
    }

    public async Task<ActionExecutee> GenererFicheClientDirecteAsync(string rechercheClient, CancellationToken ct = default)
    {
        var licence = await _licenceDepot.LireStatutCourantAsync(ct);
        var verif = ReglesLicence.VerifierFiches(licence);
        if (!verif.Autorise)
            return new ActionExecutee("FICHE_CLIENT", false, verif.Raison!);

        var clients = new ClientDepot(_source, _contexte);
        var trouves = string.IsNullOrWhiteSpace(rechercheClient)
            ? await clients.ListerAsync(5, 0, ct)
            : await clients.RechercherAsync(rechercheClient.Trim(), 5, ct);

        if (trouves.Count == 0 && long.TryParse(rechercheClient, out var idDirect))
        {
            var f = await clients.ObtenirAsync(idDirect, ct);
            if (f is not null)
            {
                var hist = await clients.HistoriqueAsync(f.Id, ct);
                var ent = await new ParametreDepot(_source, _contexte).LireEntrepriseAsync(ct);
                var path = _generateurPdf.GenererFicheClient(ent, f, hist);
                return new ActionExecutee("FICHE_CLIENT", true, $"Fiche client {f.Numero} générée.", path);
            }
        }

        if (trouves.Count == 0)
            return new ActionExecutee("FICHE_CLIENT", false, $"Aucun client trouvé pour « {rechercheClient} ».");

        var fiche = await clients.ObtenirAsync(trouves[0].Id, ct);
        if (fiche is null)
            return new ActionExecutee("FICHE_CLIENT", false, "Fiche client inaccessible.");

        var historique = await clients.HistoriqueAsync(fiche.Id, ct);
        var entreprise = await new ParametreDepot(_source, _contexte).LireEntrepriseAsync(ct);
        var chemin = _generateurPdf.GenererFicheClient(entreprise, fiche, historique);
        return new ActionExecutee("FICHE_CLIENT", true, $"Fiche client {fiche.Numero} ({trouves[0].NomComplet}) générée.", chemin);
    }

    public async Task<ActionExecutee> GenererFicheCommandeDirecteAsync(string numeroCommande, CancellationToken ct = default)
    {
        var licence = await _licenceDepot.LireStatutCourantAsync(ct);
        var verif = ReglesLicence.VerifierFiches(licence);
        if (!verif.Autorise)
            return new ActionExecutee("FICHE_COMMANDE", false, verif.Raison!);

        var commandes = new CommandeDepot(_source, _contexte);
        var resumes = await commandes.RechercherAsync(numeroCommande.Trim(), null, 5, ct);
        if (resumes.Count == 0)
            return new ActionExecutee("FICHE_COMMANDE", false, $"Aucune commande trouvée pour « {numeroCommande} ».");

        var r = resumes[0];
        var detail = await commandes.ObtenirAsync(r.Id, ct);
        if (detail is null)
            return new ActionExecutee("FICHE_COMMANDE", false, $"Détail introuvable pour {r.Numero}.");

        var lignes = await commandes.LignesAsync(r.Id, ct);
        var hist = await commandes.HistoriqueStatutsAsync(r.Id, ct);
        var ent = await new ParametreDepot(_source, _contexte).LireEntrepriseAsync(ct);
        var chemin = _generateurPdf.GenererFicheCommande(ent, detail, lignes, hist, r.Client);
        return new ActionExecutee("FICHE_COMMANDE", true, $"Fiche commande {detail.Numero} générée.", chemin);
    }

    public async Task<ActionExecutee> ProgrammerEmailDirectAsync(
        long clientId,
        DateTimeOffset dateEnvoi,
        string objet,
        string message,
        string typeEmail = TypesEmail.MessageAssistant,
        long? commandeId = null,
        CancellationToken ct = default)
    {
        var licence = await _licenceDepot.LireStatutCourantAsync(ct);
        var verif = ReglesLicence.VerifierEmailsProgrammes(licence);
        if (!verif.Autorise)
            return new ActionExecutee("EMAIL_PROGRAMME", false, verif.Raison!);

        var repo = new PostgresJournalEmailRepository(_source, _contexte);
        var id = await repo.ProgrammerAsync(clientId, dateEnvoi, objet, message, typeEmail, commandeId, ct);
        return new ActionExecutee(
            "EMAIL_PROGRAMME",
            true,
            $"E-mail #{id} programmé pour le {dateEnvoi.ToLocalTime():dd/MM/yyyy à HH:mm}.",
            EmailId: id);
    }

    private async Task<IClientIa> ChoisirClientAsync(ConfigurationIa config, StatutLicence licence, CancellationToken ct)
    {
        if (config.Mode == ModeFournisseurIa.Gemini)
        {
            if (!licence.IaEnLigneAutorisee)
                throw new OperationRefuseeException(
                    $"L'IA en ligne (Gemini) n'est pas autorisée avec votre licence {licence.TypeLicence}. Basculez en mode Local (Qwen 3.5 2B) ou passez à MAX / PREMIUM.",
                    estDroitManquant: false);
            if (!await _geminiClient.EstDisponibleAsync(config, ct))
                throw new InvalidOperationException("Mode Gemini sélectionné mais aucune clé API Gemini n'est configurée.");
            return _geminiClient;
        }

        if (config.Mode == ModeFournisseurIa.Local)
        {
            if (!await _localClient.EstDisponibleAsync(config, ct))
                throw new InvalidOperationException($"Ollama local est injoignable sur {config.OllamaUrl}. Vérifiez qu'Ollama est démarré avec le modèle {config.ModeleLocal}.");
            return _localClient;
        }

        // Mode AUTO : utilise Gemini si autorisé par la licence + clé configurée, sinon Ollama local Qwen 3.5 2B
        if (licence.IaEnLigneAutorisee && await _geminiClient.EstDisponibleAsync(config, ct))
            return _geminiClient;

        if (await _localClient.EstDisponibleAsync(config, ct))
            return _localClient;

        throw new InvalidOperationException(
            $"Aucun moteur IA disponible : Ollama ({config.OllamaUrl}) ne répond pas et aucune clé Gemini active n'est configurée.");
    }

    private static string ConstruirePromptSysteme(string contexteRag, StatutLicence licence)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Tu es l'Assistant IA officiel de KING PRESSING (application de gestion de pressing).");
        sb.AppendLine("Réponds toujours en français, de manière claire, précise, structurée et concise, sans inventer de données absentes du contexte.");
        sb.AppendLine($"Licence entreprise active : {licence.LibellePlan}.");
        sb.AppendLine();
        sb.AppendLine("CAPACITÉS ET ACTIONS :");
        sb.AppendLine("1. Analyses métier (CA, encaissements, retards, clients, livraisons) à partir des données fournies.");
        sb.AppendLine("2. Connaissance complète de l'application KING PRESSING (menus, rôles, QR livraisons PMLIV, caisse, SMTP).");
        if (licence.IaFichesAutorisees)
            sb.AppendLine("3. Génération de fiches PDF : si l'utilisateur demande explicitement de sortir/générer une fiche, ajoute une ligne exacte : [[ACTION:FICHE_ANALYSE|jours=30]] ou [[ACTION:FICHE_CLIENT|client=NOM_OU_NUMERO]] ou [[ACTION:FICHE_COMMANDE|numero=CMD-XXX]].");
        if (licence.IaEmailsProgrammesAutorises)
            sb.AppendLine("4. E-mails programmés : si l'utilisateur demande de programmer un e-mail à un client existant, ajoute une ligne exacte : [[ACTION:EMAIL_PROGRAMME|client=NOM_OU_ID|date=YYYY-MM-DD HH:mm|objet=Objet|message=Corps du message]].");
        sb.AppendLine();
        sb.AppendLine("CONTEXTE RAG SÉLECTIONNÉ :");
        sb.AppendLine(contexteRag);
        return sb.ToString();
    }

    private async Task<(string TextePropre, List<ActionExecutee> Actions)> ExecuterActionsDepuisReponseAsync(
        string texteBrut,
        StatutLicence licence,
        long? agenceId,
        CancellationToken ct)
    {
        var actions = new List<ActionExecutee>();
        var matches = BaliseAction().Matches(texteBrut);
        if (matches.Count == 0)
            return (texteBrut.Trim(), actions);

        foreach (Match m in matches)
        {
            var type = m.Groups["type"].Value.Trim().ToUpperInvariant();
            var args = ParserArgs(m.Groups["args"].Value);
            try
            {
                switch (type)
                {
                    case "FICHE_ANALYSE":
                        var jours = args.TryGetValue("jours", out var jStr) && int.TryParse(jStr, out var j) ? Math.Clamp(j, 1, 365) : 30;
                        actions.Add(await GenererFicheAnalyseDirecteAsync(jours, agenceId, BaliseAction().Replace(texteBrut, "").Trim(), ct));
                        break;
                    case "FICHE_CLIENT":
                        var critereClient = args.GetValueOrDefault("client") ?? "";
                        actions.Add(await GenererFicheClientDirecteAsync(critereClient, ct));
                        break;
                    case "FICHE_COMMANDE":
                        var numCmd = args.GetValueOrDefault("numero") ?? "";
                        actions.Add(await GenererFicheCommandeDirecteAsync(numCmd, ct));
                        break;
                    case "EMAIL_PROGRAMME":
                        actions.Add(await ExecuterActionEmailProgrammeAsync(args, licence, ct));
                        break;
                }
            }
            catch (Exception ex)
            {
                actions.Add(new ActionExecutee(type, false, ex.Message));
            }
        }

        var propre = BaliseAction().Replace(texteBrut, "").Trim();
        return (propre, actions);
    }

    private async Task<ActionExecutee> ExecuterActionEmailProgrammeAsync(
        Dictionary<string, string> args,
        StatutLicence licence,
        CancellationToken ct)
    {
        var verif = ReglesLicence.VerifierEmailsProgrammes(licence);
        if (!verif.Autorise)
            return new ActionExecutee("EMAIL_PROGRAMME", false, verif.Raison!);

        var cible = args.GetValueOrDefault("client") ?? "";
        var objet = args.GetValueOrDefault("objet") ?? "Message de votre pressing";
        var corps = args.GetValueOrDefault("message") ?? "";
        var dateBrute = args.GetValueOrDefault("date") ?? "";

        var dateEnvoi = DateTimeOffset.TryParse(dateBrute, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed)
            ? parsed
            : DateTimeOffset.Now.AddMinutes(5);

        long clientId;
        if (long.TryParse(cible, out var idNum))
        {
            clientId = idNum;
        }
        else
        {
            var clients = await new ClientDepot(_source, _contexte).RechercherAsync(cible, 3, ct);
            if (clients.Count == 0)
                return new ActionExecutee("EMAIL_PROGRAMME", false, $"Client introuvable pour l'e-mail programmé : « {cible} ».");
            clientId = clients[0].Id;
        }

        return await ProgrammerEmailDirectAsync(clientId, dateEnvoi, objet, corps, TypesEmail.MessageAssistant, null, ct);
    }

    private static Dictionary<string, string> ParserArgs(string raw)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in raw.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var idx = part.IndexOf('=');
            if (idx <= 0) continue;
            dict[part[..idx].Trim()] = part[(idx + 1)..].Trim();
        }
        return dict;
    }

    private static decimal Somme(DataTable table, string col)
    {
        if (!table.Columns.Contains(col)) return 0m;
        decimal s = 0;
        foreach (DataRow r in table.Rows)
        {
            if (r[col] is DBNull) continue;
            if (decimal.TryParse(Convert.ToString(r[col], CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out var v))
                s += v;
        }
        return s;
    }

    [GeneratedRegex(@"\[\[ACTION:(?<type>[A-Z0-9_]+)\|?(?<args>[^\]]*)\]\]", RegexOptions.IgnoreCase)]
    private static partial Regex BaliseAction();
}

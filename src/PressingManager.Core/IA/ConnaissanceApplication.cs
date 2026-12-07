namespace PressingManager.Core.IA;

public sealed record DocumentRag(
    string Id,
    string Categorie,
    string Titre,
    string Contenu,
    IReadOnlyList<string> MotsCles);

/// <summary>
/// Base de connaissances structurée de l'application KING PRESSING pour le RAG.
/// Permet à l'assistant de répondre avec exactitude sur tous les écrans, rôles et procédures.
/// </summary>
public static class ConnaissanceApplication
{
    public static IReadOnlyList<DocumentRag> Documents { get; } = new[]
    {
        new DocumentRag(
            "app-vue-ensemble",
            "Application",
            "Vue d'ensemble KING PRESSING et navigation",
            "KING PRESSING organise le pressing en modules accessibles selon les permissions de l'agence de travail : Tableau de bord, Clients, Nouvelle commande, Commandes, Articles non réclamés, Catalogue, Livraisons, Fidélité, E-mails, Alertes, Production, Paiements, Caisse, Rapports, Personnel, Paramètres et Assistant IA.",
            new[] { "menu", "module", "ecran", "navigation", "king pressing", "application", "comment", "fonctionne" }),

        new DocumentRag(
            "app-commandes-cycle",
            "Commandes",
            "Cycle de vie d'une commande et retrait",
            "Une commande est créée dans Nouvelle commande (client, articles, prestations, suppléments, date de retrait). Elle passe de EN_ATTENTE à EN_TRAITEMENT puis TERMINEE (prête). La remise au client exige un solde à 0 (sauf permission COMMANDE_REMETTRE_AVEC_SOLDE). Lorsque la commande devient TERMINEE, un e-mail COMMANDE_PRETE est mis en file.",
            new[] { "commande", "creer", "depot", "statut", "en_attente", "en_traitement", "terminee", "prete", "retrait", "remettre", "solde" }),

        new DocumentRag(
            "app-livraisons-qr",
            "Livraisons",
            "Parcours livraison, livreurs et confirmation QR code",
            "Dans Livraisons, on crée une demande de livraison uniquement pour une commande TERMINEE, en choisissant une zone et un tarif XAF. Après affectation d'un livreur, la base génère un code à 6 chiffres et un QR code au format PMLIV|id_livraison|code envoyés par e-mail au client. Le livreur confirme depuis sa tournée du jour avec ce code ou le QR.",
            new[] { "livraison", "livreur", "qr", "pmliv", "code", "zone", "tarif", "tournee", "confirmer" }),

        new DocumentRag(
            "app-caisse-paiements",
            "Finance",
            "Paiements, remboursements et session de caisse",
            "Une session de caisse doit être ouverte avant d'enregistrer un paiement en espèces (moyen_paiement.est_especes). Les paiements Mobile Money, carte ou virement n'impactent pas le solde espèces théorique de caisse. Les remboursements sont tracés séparément et génèrent un reçu PDF. La clôture compare le montant compté au solde théorique.",
            new[] { "caisse", "paiement", "especes", "mobile money", "carte", "virement", "session", "cloture", "remboursement", "recu" }),

        new DocumentRag(
            "app-emails-service",
            "E-mails",
            "Configuration SMTP, EmailService et e-mails programmés",
            "Les e-mails sortants passent par la table email_sortant et sont expédiés par PressingManager.EmailService (démarrable depuis le module E-mails via 'Lancer EmailService'). Le mot de passe SMTP est chiffré en AES-GCM. Les e-mails programmés utilisent prochaine_tentative : le worker les envoie automatiquement à l'heure prévue. Sans consentement_email, les promotions sont bloquées.",
            new[] { "email", "mail", "smtp", "gmail", "emailservice", "worker", "programme", "planifier", "envoyer", "relance", "echec" }),

        new DocumentRag(
            "app-clients-fidelite-nonreclames",
            "Clients",
            "Clients, doublons, fidélité et articles non réclamés",
            "Les fiches clients vérifient les doublons de téléphone (bloquant) et de nom proche (alerte). Un client devient régulier selon les règles de l'entreprise (paramètres client.regulier_jours et client.regulier_nb_commandes). Les points/récompenses sont gérés dans Fidélité. Les commandes terminées non retirées au-delà du délai passent dans Articles non réclamés avec génération de derniers avertissements.",
            new[] { "client", "doublon", "fidelite", "recompense", "points", "non reclame", "avertissement", "regulier" }),

        new DocumentRag(
            "app-rapports-fiches",
            "Rapports",
            "Rapports d'activité et génération de fiches PDF",
            "Le module Rapports fournit 8 états : Chiffre d'affaires, Encaissements, Activité des commandes, Dépenses, Bénéfice estimé, Soldes clients, Performance agences et Performance livreurs, avec export CSV. L'Assistant IA peut en plus générer des fiches PDF (Fiche Client, Fiche Commande, Fiche Analyse d'activité) enregistrées dans Documents/KingPressing/Fiches.",
            new[] { "rapport", "analyse", "chiffre", "affaires", "benefice", "depense", "statistique", "fiche", "pdf", "exporter" }),

        new DocumentRag(
            "app-personnel-roles",
            "Personnel",
            "Rôles, permissions et gestion du personnel",
            "Les rôles système sont ADMIN_PLATEFORME, PROPRIETAIRE, GERANT, RECEPTIONNISTE, AGENT_PRODUCTION, CAISSIER et LIVREUR. Seul le propriétaire peut créer ou administrer les comptes Gérants. Un gérant ne peut créer des employés que dans ses agences et avec des droits qu'il possède lui-même. Le nombre d'employés actifs est borné par la licence.",
            new[] { "personnel", "employe", "role", "permission", "proprietaire", "gerant", "mot de passe", "agence", "creer" }),

        new DocumentRag(
            "app-parametres-theme",
            "Paramètres",
            "Paramètres entreprise, thème clair/sombre et sécurité",
            "L'écran Paramètres regroupe : Identité entreprise (nom, devise, logo PDF/e-mail), Règles métier (délai retrait, taxe %, pied de reçu, seuils non-réclamés et fidélité), Agences, Employés, Apparence (thème Clair ou Sombre), Sécurité (verrouillage d'inactivité), Configuration IA et Licence d'abonnement.",
            new[] { "parametres", "theme", "sombre", "clair", "logo", "devise", "taxe", "regle", "securite", "inactivite" }),

        new DocumentRag(
            "app-licences-abonnements",
            "Licences",
            "Plans d'abonnement FREE, MAX et PREMIUM",
            "Trois abonnements existent : FREE (gratuit : max 3 employés, 1 agence, IA locale Qwen 3.5 2B uniquement, 15 messages/mois, contexte 25k, sans fiches PDF ni e-mails programmés IA), MAX (max 15 employés, 3 agences, 200 messages/mois, contexte 32k, IA locale + Gemini, fiches PDF et e-mails programmés, messages supplémentaires payés au compte via crédits), PREMIUM (tout illimité : employés, agences, messages IA, contexte jusqu'à 40k et toutes options IA).",
            new[] { "licence", "abonnement", "free", "max", "premium", "quota", "credit", "employe", "payer", "compte", "limite" }),

        new DocumentRag(
            "app-ia-rag",
            "Assistant IA",
            "IA locale Qwen 3.5 2B, IA en ligne Gemini, RAG et compaction",
            "L'assistant combine une IA locale (Ollama qwen3.5:2b-q4_K_M avec thinking désactivé et fenêtre de contexte bornée entre 25k et 40k pour éviter les temps de réflexion longs) et une IA en ligne (Google Gemini). Un service RAG sélectionne uniquement les extraits applicatifs et données métier utiles à la question, tandis que les conversations sont sauvegardées en JSON compressé (GZip) et compactées au fur et à mesure.",
            new[] { "ia", "assistant", "qwen", "ollama", "gemini", "thinking", "contexte", "rag", "compacter", "json", "local", "en ligne" })
    };
}

using PressingManager.Core.Auth;
using PressingManager.Core.Email;

namespace PressingManager.Core.Livraisons;

public sealed class ServiceLivraisons
{
    private readonly ILivraisonRepository _repo;
    private readonly ISessionService? _session;

    public ServiceLivraisons(ILivraisonRepository repo, DroitsLivraison droits)
    {
        _repo = repo;
        Droits = droits;
    }

    public ServiceLivraisons(ILivraisonRepository repo, DroitsLivraison droits, ISessionService session)
        : this(repo, droits)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
    }

    public DroitsLivraison Droits { get; }

    public Task<IReadOnlyList<LivraisonLigne>> ListerAsync(long entrepriseId, string? statut, CancellationToken ct = default) =>
        _repo.ListerAsync(entrepriseId, statut, ct);
    public Task<IReadOnlyList<CommandeLivrable>> CommandesLivrablesAsync(long entrepriseId, CancellationToken ct = default) =>
        _repo.CommandesLivrablesAsync(entrepriseId, ct);
    public Task<IReadOnlyList<ZoneChoix>> ZonesAsync(long entrepriseId, CancellationToken ct = default) =>
        _repo.ZonesAsync(entrepriseId, ct);
    public Task<IReadOnlyList<LivreurChoix>> LivreursAsync(long entrepriseId, CancellationToken ct = default) =>
        _repo.LivreursAsync(entrepriseId, ct);




    public async Task<long> DemanderAsync(long commandeId, long zoneId, string? adresse, CancellationToken ct = default)
    {
        _session?.Exiger("LIVRAISON_DEMANDER");
        if (!Droits.Demander) throw new UnauthorizedAccessException("Vous n'avez pas le droit de demander une livraison.");
        if (string.IsNullOrWhiteSpace(adresse)) throw new ArgumentException("L'adresse de livraison est obligatoire.");
        return await _repo.DemanderAsync(commandeId, zoneId, adresse.Trim(), ct);
    }

    public async Task<ResultatAssignation> AssignerAsync(long livraisonId, long livreurId, CancellationToken ct = default)
    {
        _session?.Exiger("LIVRAISON_AFFECTER");
        if (!Droits.Affecter) throw new UnauthorizedAccessException("Vous n'avez pas le droit d'affecter un livreur.");
        // ... reste inchangé
        var code = await _repo.AssignerAsync(livraisonId, livreurId, ct);
        return code is null
            ? new ResultatAssignation(null, "Livreur affecté. Le code et le QR sont mis en file d'attente pour le client.")
            : new ResultatAssignation(code, "Livreur affecté. Le client ne peut pas recevoir d'e-mail (adresse ou consentement manquant) : " +
                                            $"communiquez-lui ce code par téléphone : {code}");
    }

    /// <summary>Confirmation par saisie du code ou signature (EF-104).</summary>
    public async Task<ResultatConfirmation> ConfirmerAsync(
        long livraisonId, string? code, byte[]? signature, string? receptionnaire, bool autoriserSolde, string? motif, CancellationToken ct = default)
    {
        _session?.Exiger("LIVRAISON_EXECUTER");
        if (!Droits.Confirmer) return Refus("DROIT_MANQUANT", "Vous n'avez pas le droit de confirmer une livraison.");
        if (string.IsNullOrWhiteSpace(receptionnaire)) return Refus("RECEPTIONNAIRE_REQUIS", Message("RECEPTIONNAIRE_REQUIS"));

        bool hasCode = code != null;
        bool hasSignature = signature != null && signature.Length > 0;

        if (!hasCode && !hasSignature)
        {
            return Refus("CODE_FORMAT", "Le code de confirmation contient exactement 6 chiffres.");
        }

        if (hasCode && !LivraisonQr.CodeValide(code?.Trim()))
        {
            return Refus("CODE_FORMAT", "Le code de confirmation contient exactement 6 chiffres.");
        }

        if (autoriserSolde)
        {
            _session?.Exiger("COMMANDE_REMETTRE_AVEC_SOLDE");
            if (!Droits.RemettreAvecSolde) return Refus("DROIT_MANQUANT", "Vous n'avez pas le droit de remettre une commande avec un solde impayé.");
            if (string.IsNullOrWhiteSpace(motif)) return Refus("MOTIF_REQUIS", "Un motif est obligatoire pour remettre une commande avec un solde impayé.");
        }

        var code_bd = await _repo.ConfirmerAsync(
            livraisonId,
            hasCode ? code!.Trim() : null,
            hasSignature ? signature : null,
            receptionnaire.Trim(),
            autoriserSolde,
            autoriserSolde ? motif!.Trim() : null,
            ct);

        return new ResultatConfirmation(code_bd, code_bd == "OK", Message(code_bd), code_bd == "SOLDE_NON_REGLE" && Droits.RemettreAvecSolde);
    }

    /// <summary>Surcharge de commodité (code seul) pour rétrocompatibilité des tests existants.</summary>
    public Task<ResultatConfirmation> ConfirmerAsync(
        long livraisonId, string? code, string? receptionnaire, bool autoriserSolde, string? motif, CancellationToken ct = default) =>
        ConfirmerAsync(livraisonId, code, null, receptionnaire, autoriserSolde, motif, ct);

    public async Task AnnulerAsync(long livraisonId, string motif, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(motif))
        {
            throw new ArgumentException("Le motif d'annulation est obligatoire.", nameof(motif));
        }

        await _repo.AnnulerAsync(livraisonId, motif.Trim(), ct);
    }

    /// <summary>Contenu d'un scan « PMLIV|numéro|code » : renvoie l'identifiant et le code, ou null si le contenu est invalide.</summary>
    public static (long LivraisonId, string Code)? AnalyserScan(string? contenu) =>
        LivraisonQr.TryAnalyser(contenu, out var id, out var code) ? (id, code) : null;

    public static string Message(string codeBd) => codeBd switch
    {
        "OK" => "Livraison confirmée.",
        "INTROUVABLE" => "Livraison introuvable.",
        "DEJA_LIVREE" => "Cette livraison est déjà confirmée.",
        "NON_CONFIRMABLE" => "Cette livraison ne peut pas être confirmée : elle n'est pas affectée à un livreur.",
        "EXPIREE" => "Cette livraison a expiré. Faites réaffecter un livreur pour générer un nouveau code.",
        "BLOQUEE" => "Trop de codes erronés : la livraison est bloquée. Faites réaffecter un livreur pour générer un nouveau code.",
        "CODE_INCORRECT" => "Code incorrect.",
        "RECEPTIONNAIRE_REQUIS" => "Le nom de la personne qui réceptionne est obligatoire.",
        "PREUVE_REQUISE" => "Il faut le code de confirmation ou une signature.",
        "COMMANDE_NON_PRETE" => "La commande n'est pas encore prête : elle ne peut pas être remise.",
        "SOLDE_NON_REGLE" => "Il reste un solde à payer. Enregistrez le paiement avant de confirmer, ou faites autoriser la remise avec solde (motif obligatoire).",
        _ => $"Résultat inattendu de la base : {codeBd}",
    };

    private static ResultatConfirmation Refus(string code, string message) => new(code, false, message, false);
}

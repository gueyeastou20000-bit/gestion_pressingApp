using System.Text.RegularExpressions;

namespace PressingManager.Core.Livraisons;

public sealed class ServiceLivraisons
{
    private static readonly Regex Code = new("^[0-9]{6}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private readonly ILivraisonRepository _repo;

    public ServiceLivraisons(ILivraisonRepository repo) => _repo = repo ?? throw new ArgumentNullException(nameof(repo));

    public Task<IReadOnlyList<LivraisonLigne>> ListerAsync(string? statut, CancellationToken ct = default) => _repo.ListerAsync(statut, ct);
    public Task<IReadOnlyList<CommandeLivrable>> CommandesLivrablesAsync(CancellationToken ct = default) => _repo.CommandesLivrablesAsync(ct);
    public Task<IReadOnlyList<ZoneChoix>> ZonesAsync(CancellationToken ct = default) => _repo.ZonesAsync(ct);
    public Task<IReadOnlyList<LivreurChoix>> LivreursAsync(CancellationToken ct = default) => _repo.LivreursAsync(ct);
    public Task<IReadOnlyList<LivraisonTournee>> TourneeDuJourAsync(CancellationToken ct = default) => _repo.TourneeDuJourAsync(ct);
    public Task<IReadOnlyList<LivraisonHistorique>> HistoriqueLivreurAsync(CancellationToken ct = default) => _repo.HistoriqueLivreurAsync(ct);

    public Task<long> DemanderAsync(long commandeId, long zoneId, string? adresse, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(adresse)) throw new ArgumentException("L'adresse de livraison est obligatoire.", nameof(adresse));
        return _repo.DemanderAsync(commandeId, zoneId, adresse.Trim(), ct);
    }

    public async Task<ResultatAssignation> AssignerAsync(long livraisonId, long livreurId, CancellationToken ct = default)
    {
        var code = await _repo.AssignerAsync(livraisonId, livreurId, ct);
        return code is null
            ? new ResultatAssignation(null, "Livreur affecté. Le code et le QR sont envoyés au client si son consentement e-mail le permet.")
            : new ResultatAssignation(code, $"Le client ne peut pas recevoir d'e-mail : communiquez-lui ce code par téléphone : {code}");
    }

    public async Task<ResultatConfirmation> ConfirmerAsync(long livraisonId, string? code, byte[]? signature,
        string? receptionnaire, bool autoriserSolde, string? motif, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(receptionnaire)) return Refus("RECEPTIONNAIRE_REQUIS");
        var codeNet = string.IsNullOrWhiteSpace(code) ? null : code.Trim();
        var signaturePresente = signature is { Length: > 0 };
        if (codeNet is null && !signaturePresente) return Refus("PREUVE_REQUISE");
        if (codeNet is not null && !Code.IsMatch(codeNet)) return Refus("CODE_FORMAT");
        if (autoriserSolde && string.IsNullOrWhiteSpace(motif)) return Refus("MOTIF_REQUIS");

        var resultat = await _repo.ConfirmerAsync(livraisonId, codeNet, signaturePresente ? signature : null,
            receptionnaire.Trim(), autoriserSolde, autoriserSolde ? motif!.Trim() : null, ct);
        return new ResultatConfirmation(resultat, resultat == "OK", Message(resultat), resultat == "SOLDE_NON_REGLE");
    }

    public async Task AnnulerAsync(long livraisonId, string? motif, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(motif)) throw new ArgumentException("Le motif d'annulation est obligatoire.", nameof(motif));
        await _repo.AnnulerAsync(livraisonId, motif.Trim(), ct);
    }

    public static (long LivraisonId, string Code)? AnalyserScan(string? contenu)
    {
        if (string.IsNullOrWhiteSpace(contenu)) return null;
        var morceaux = contenu.Trim().Split('|');
        return morceaux.Length == 3 && morceaux[0] == "PMLIV" && long.TryParse(morceaux[1], out var id) && Code.IsMatch(morceaux[2])
            ? (id, morceaux[2]) : null;
    }

    public static string Message(string code) => code switch
    {
        "OK" => "Livraison confirmée.",
        "INTROUVABLE" => "Livraison introuvable.",
        "DEJA_LIVREE" => "Cette livraison est déjà confirmée.",
        "NON_CONFIRMABLE" => "Cette livraison ne peut pas être confirmée.",
        "EXPIREE" => "Cette livraison a expiré.",
        "BLOQUEE" => "Trop de codes erronés : la livraison est bloquée.",
        "CODE_INCORRECT" => "Code incorrect.",
        "RECEPTIONNAIRE_REQUIS" => "Le nom de la personne qui réceptionne est obligatoire.",
        "PREUVE_REQUISE" => "Il faut le code de confirmation ou une signature.",
        "COMMANDE_NON_PRETE" => "La commande n'est pas encore prête.",
        "SOLDE_NON_REGLE" => "Le solde doit être réglé avant la remise, sauf autorisation avec motif.",
        "CODE_FORMAT" => "Le code de confirmation contient exactement 6 chiffres.",
        "MOTIF_REQUIS" => "Un motif est obligatoire pour remettre une commande avec un solde impayé.",
        _ => $"Résultat inattendu de la base : {code}"
    };

    private static ResultatConfirmation Refus(string code) => new(code, false, Message(code), false);
}

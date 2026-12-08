namespace PressingManager.Core.IA;

public enum ModeFournisseurIa
{
    Auto,
    Local,
    Gemini
}

public enum FournisseurIaActif
{
    LocalQwen,
    Gemini
}

/// <summary>
/// Configuration de l'assistant IA :
/// - Local : Qwen 3.5 2B via Ollama avec thinking OFF et fenêtre de contexte bornée (25k–40k, défaut 25k).
/// - En ligne : Google Gemini via API REST.
/// </summary>
public sealed record ConfigurationIa(
    ModeFournisseurIa Mode = ModeFournisseurIa.Auto,
    string OllamaUrl = "http://localhost:11434",
    string ModeleLocal = "qwen3.5:2b-q4_K_M",
    string ModeleGemini = "gemini-3.5-flash-lite",
    string? CleApiGemini = null,
    bool ThinkingActif = false,
    int LimiteContexte = 25000,
    double Temperature = 0.25)
{
    public const string ModeleGeminiDefaut = "gemini-3.5-flash-lite";
    public int ContexteBorne => Math.Clamp(LimiteContexte, 25000, 40000);
}

public enum RoleMessageIa
{
    Systeme,
    Utilisateur,
    Assistant
}

public sealed record MessageIa(
    RoleMessageIa Role,
    string Contenu,
    DateTimeOffset Horodatage,
    string? ActionResume = null,
    int TokensEstimes = 0);

public sealed record RequeteIa(
    string PromptSysteme,
    IReadOnlyList<MessageIa> Historique,
    string QuestionUtilisateur,
    ConfigurationIa Configuration,
    int MaxTokensSortie = 1024);

public sealed record ReponseIa(
    string Texte,
    FournisseurIaActif Fournisseur,
    string ModeleUtilise,
    int TokensEntreeEstimes,
    int TokensSortieEstimes,
    TimeSpan Duree);

public interface IClientIa
{
    FournisseurIaActif Fournisseur { get; }
    Task<bool> EstDisponibleAsync(ConfigurationIa configuration, CancellationToken ct = default);
    Task<ReponseIa> GenererAsync(RequeteIa requete, CancellationToken ct = default);
}

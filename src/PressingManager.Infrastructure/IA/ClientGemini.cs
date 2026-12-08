using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PressingManager.Core.IA;

namespace PressingManager.Infrastructure.IA;

/// <summary>
/// Client IA en ligne Google Gemini (API Generative Language v1beta).
/// Désactive par défaut le budget de réflexion (thinkingBudget = 0) lorsque ThinkingActif = false
/// pour des réponses rapides et économiques.
/// </summary>
public sealed class ClientGemini : IClientIa
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _http;

    public ClientGemini(HttpClient? httpClient = null)
    {
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
    }

    public FournisseurIaActif Fournisseur => FournisseurIaActif.Gemini;

    public Task<bool> EstDisponibleAsync(ConfigurationIa configuration, CancellationToken ct = default) =>
        Task.FromResult(!string.IsNullOrWhiteSpace(configuration.CleApiGemini));

    public async Task<ReponseIa> GenererAsync(RequeteIa requete, CancellationToken ct = default)
    {
        var cle = requete.Configuration.CleApiGemini?.Trim();
        if (string.IsNullOrWhiteSpace(cle))
            throw new InvalidOperationException("Clé API Google Gemini manquante. Configurez-la dans Paramètres > Assistant IA.");

        var chrono = Stopwatch.StartNew();
        var modele = string.IsNullOrWhiteSpace(requete.Configuration.ModeleGemini)
            || requete.Configuration.ModeleGemini.Trim().Contains("gemini-2.5-flash", StringComparison.OrdinalIgnoreCase)
            ? ConfigurationIa.ModeleGeminiDefaut
            : requete.Configuration.ModeleGemini.Trim();

        var endpoint = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(modele)}:generateContent";

        var contents = new List<GeminiContent>();
        foreach (var msg in requete.Historique)
        {
            if (msg.Role == RoleMessageIa.Systeme)
            {
                contents.Add(new GeminiContent("user", new[] { new GeminiPart("[Contexte] " + msg.Contenu) }));
                continue;
            }
            var role = msg.Role == RoleMessageIa.Assistant ? "model" : "user";
            contents.Add(new GeminiContent(role, new[] { new GeminiPart(msg.Contenu) }));
        }
        contents.Add(new GeminiContent("user", new[] { new GeminiPart(requete.QuestionUtilisateur) }));

        var thinkingCfg = !requete.Configuration.ThinkingActif
            && modele.Contains("flash", StringComparison.OrdinalIgnoreCase)
            ? new GeminiThinkingConfig(0)
            : null;

        var payload = new GeminiRequete(
            SystemInstruction: new GeminiContent("user", new[] { new GeminiPart(requete.PromptSysteme) }),
            Contents: contents,
            GenerationConfig: new GeminiGenerationConfig(
                Temperature: requete.Configuration.Temperature,
                MaxOutputTokens: Math.Clamp(requete.MaxTokensSortie, 256, 4096),
                ThinkingConfig: thinkingCfg));

        var (ok, corps, code) = await EnvoyerAsync(endpoint, cle, payload, ct);
        if (!ok && thinkingCfg is not null && code == 400)
        {
            // Repli si le modèle Gemini choisi n'accepte pas thinkingConfig.
            payload = payload with
            {
                GenerationConfig = payload.GenerationConfig with { ThinkingConfig = null }
            };
            (ok, corps, code) = await EnvoyerAsync(endpoint, cle, payload, ct);
        }

        if (!ok)
            throw new InvalidOperationException($"Gemini ({modele}) a répondu {code} : {corps}");

        using var doc = JsonDocument.Parse(corps);
        var root = doc.RootElement;
        var texte = ExtraireTexte(root);

        var tokensIn = StockageConversationCompressee.EstimerTokens(requete.PromptSysteme + requete.QuestionUtilisateur);
        var tokensOut = StockageConversationCompressee.EstimerTokens(texte);
        if (root.TryGetProperty("usageMetadata", out var usage))
        {
            if (usage.TryGetProperty("promptTokenCount", out var pt) && pt.TryGetInt32(out var pi)) tokensIn = pi;
            if (usage.TryGetProperty("candidatesTokenCount", out var ctOut) && ctOut.TryGetInt32(out var po)) tokensOut = po;
        }

        chrono.Stop();
        return new ReponseIa(texte, FournisseurIaActif.Gemini, modele, tokensIn, tokensOut, chrono.Elapsed);
    }

    private async Task<(bool Ok, string Corps, int Code)> EnvoyerAsync(
        string endpoint, string cle, GeminiRequete payload, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint);
        req.Headers.Add("x-goog-api-key", cle);
        req.Content = new StringContent(JsonSerializer.Serialize(payload, JsonOpts), Encoding.UTF8, "application/json");
        using var rep = await _http.SendAsync(req, ct);
        var corps = await rep.Content.ReadAsStringAsync(ct);
        return (rep.IsSuccessStatusCode, corps, (int)rep.StatusCode);
    }

    private static string ExtraireTexte(JsonElement root)
    {
        if (!root.TryGetProperty("candidates", out var cands) || cands.ValueKind != JsonValueKind.Array || cands.GetArrayLength() == 0)
            return "";
        var first = cands[0];
        if (!first.TryGetProperty("content", out var content) || !content.TryGetProperty("parts", out var parts))
            return "";
        var sb = new StringBuilder();
        foreach (var p in parts.EnumerateArray())
        {
            if (p.TryGetProperty("text", out var t) && t.GetString() is { } s)
                sb.Append(s);
        }
        return sb.ToString().Trim();
    }

    private sealed record GeminiPart([property: JsonPropertyName("text")] string Text);
    private sealed record GeminiContent([property: JsonPropertyName("role")] string Role, [property: JsonPropertyName("parts")] IReadOnlyList<GeminiPart> Parts);
    private sealed record GeminiThinkingConfig([property: JsonPropertyName("thinkingBudget")] int ThinkingBudget);
    private sealed record GeminiGenerationConfig(
        [property: JsonPropertyName("temperature")] double Temperature,
        [property: JsonPropertyName("maxOutputTokens")] int MaxOutputTokens,
        [property: JsonPropertyName("thinkingConfig")] GeminiThinkingConfig? ThinkingConfig);
    private sealed record GeminiRequete(
        [property: JsonPropertyName("systemInstruction")] GeminiContent SystemInstruction,
        [property: JsonPropertyName("contents")] IReadOnlyList<GeminiContent> Contents,
        [property: JsonPropertyName("generationConfig")] GeminiGenerationConfig GenerationConfig);
}

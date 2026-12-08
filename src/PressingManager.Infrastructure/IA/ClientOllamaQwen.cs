using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using PressingManager.Core.IA;

namespace PressingManager.Infrastructure.IA;

/// <summary>
/// Client IA locale pour Ollama (Qwen 3.5 2B par défaut).
/// Désactive explicitement le mode thinking ("think": false) et borne num_ctx entre 25k et 40k
/// pour éviter que le modèle ne s'attarde en réflexion.
/// </summary>
public sealed partial class ClientOllamaQwen : IClientIa
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _http;

    public ClientOllamaQwen(HttpClient? httpClient = null)
    {
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
    }

    public FournisseurIaActif Fournisseur => FournisseurIaActif.LocalQwen;

    public async Task<bool> EstDisponibleAsync(ConfigurationIa configuration, CancellationToken ct = default)
    {
        try
        {
            var baseUrl = NormaliserUrl(configuration.OllamaUrl);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            using var rep = await _http.GetAsync($"{baseUrl}/api/tags", cts.Token);
            return rep.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public async Task<IReadOnlyList<string>> ListerModelesAsync(string ollamaUrl, CancellationToken ct = default)
    {
        try
        {
            var baseUrl = NormaliserUrl(ollamaUrl);
            using var rep = await _http.GetAsync($"{baseUrl}/api/tags", ct);
            if (!rep.IsSuccessStatusCode) return Array.Empty<string>();
            using var doc = JsonDocument.Parse(await rep.Content.ReadAsStringAsync(ct));
            if (!doc.RootElement.TryGetProperty("models", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return Array.Empty<string>();
            var noms = new List<string>();
            foreach (var m in arr.EnumerateArray())
            {
                if (m.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } nom)
                    noms.Add(nom);
            }
            return noms;
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    public async Task<ReponseIa> GenererAsync(RequeteIa requete, CancellationToken ct = default)
    {
        var chrono = Stopwatch.StartNew();
        var baseUrl = NormaliserUrl(requete.Configuration.OllamaUrl);
        var modele = string.IsNullOrWhiteSpace(requete.Configuration.ModeleLocal)
            ? "qwen3.5:2b-q4_K_M"
            : requete.Configuration.ModeleLocal.Trim();

        var messages = new List<OllamaMessage>
        {
            new("system", requete.PromptSysteme)
        };

        foreach (var m in requete.Historique)
        {
            var role = m.Role switch
            {
                RoleMessageIa.Utilisateur => "user",
                RoleMessageIa.Assistant => "assistant",
                _ => "system"
            };
            messages.Add(new OllamaMessage(role, m.Contenu));
        }

        var question = requete.Configuration.ThinkingActif
            ? requete.QuestionUtilisateur
            : requete.QuestionUtilisateur;

        messages.Add(new OllamaMessage("user", question));

        var payload = new OllamaChatRequete(
            Model: modele,
            Messages: messages,
            Stream: false,
            Think: requete.Configuration.ThinkingActif,
            Options: new OllamaOptions(
                NumCtx: requete.Configuration.ContexteBorne,
                Temperature: requete.Configuration.Temperature,
                NumPredict: Math.Clamp(requete.MaxTokensSortie, 256, 2048)));

        using var contenuHttp = new StringContent(JsonSerializer.Serialize(payload, JsonOpts), Encoding.UTF8, "application/json");
        using var rep = await _http.PostAsync($"{baseUrl}/api/chat", contenuHttp, ct);
        var corps = await rep.Content.ReadAsStringAsync(ct);

        if (!rep.IsSuccessStatusCode)
            throw new InvalidOperationException($"Ollama ({modele}) a répondu {(int)rep.StatusCode} : {corps}");

        using var doc = JsonDocument.Parse(corps);
        var root = doc.RootElement;
        var texteBrut = root.TryGetProperty("message", out var msgObj) && msgObj.TryGetProperty("content", out var c)
            ? c.GetString() ?? ""
            : "";

        var texteNettoye = NettoyerReponse(texteBrut);
        var tokensIn = root.TryGetProperty("prompt_eval_count", out var pe) && pe.TryGetInt32(out var pin)
            ? pin
            : StockageConversationCompressee.EstimerTokens(requete.PromptSysteme + requete.QuestionUtilisateur);
        var tokensOut = root.TryGetProperty("eval_count", out var ec) && ec.TryGetInt32(out var pout)
            ? pout
            : StockageConversationCompressee.EstimerTokens(texteNettoye);

        chrono.Stop();
        return new ReponseIa(texteNettoye, FournisseurIaActif.LocalQwen, modele, tokensIn, tokensOut, chrono.Elapsed);
    }

    public static string NettoyerReponse(string texte)
    {
        if (string.IsNullOrWhiteSpace(texte)) return "";
        return BaliseThink().Replace(texte, "").Trim();
    }

    private static string NormaliserUrl(string? url) =>
        string.IsNullOrWhiteSpace(url) ? "http://localhost:11434" : url.Trim().TrimEnd('/');

    [GeneratedRegex(@"<think>[\s\S]*?</think>", RegexOptions.IgnoreCase)]
    private static partial Regex BaliseThink();

    private sealed record OllamaMessage(string Role, string Content);

    private sealed record OllamaOptions(
        [property: JsonPropertyName("num_ctx")] int NumCtx,
        [property: JsonPropertyName("temperature")] double Temperature,
        [property: JsonPropertyName("num_predict")] int NumPredict);

    private sealed record OllamaChatRequete(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("messages")] IReadOnlyList<OllamaMessage> Messages,
        [property: JsonPropertyName("stream")] bool Stream,
        [property: JsonPropertyName("think")] bool Think,
        [property: JsonPropertyName("options")] OllamaOptions Options);
}

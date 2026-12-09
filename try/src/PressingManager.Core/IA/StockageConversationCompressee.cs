using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PressingManager.Core.IA;

/// <summary>
/// Format JSON minimaliste ne conservant que l'essentiel d'un message (clés courtes)
/// afin de réduire la taille avant compression GZip et d'économiser le contexte.
/// </summary>
public sealed class MessageEssentielJson
{
    [JsonPropertyName("r")]
    public string Role { get; set; } = "u";

    [JsonPropertyName("t")]
    public long TimestampUnix { get; set; }

    [JsonPropertyName("c")]
    public string ContenuEssentiel { get; set; } = "";

    [JsonPropertyName("a")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Action { get; set; }

    [JsonPropertyName("k")]
    public int Tokens { get; set; }
}

/// <summary>Résumé incrémental issu de la compaction progressive de l'historique.</summary>
public sealed class ResumeCompactJson
{
    [JsonPropertyName("s")]
    public string Synthese { get; set; } = "";

    [JsonPropertyName("fa")]
    public List<string> FaitsCles { get; set; } = new();

    [JsonPropertyName("ent")]
    public List<string> Entites { get; set; } = new();

    [JsonPropertyName("nb")]
    public int NbMessagesCompactes { get; set; }

    [JsonPropertyName("maj")]
    public long MisAJourUnix { get; set; }
}

/// <summary>Enveloppe persistée en JSON compressé (GZip UTF-8).</summary>
public sealed class FilConversationCompacte
{
    [JsonPropertyName("v")]
    public int Version { get; set; } = 1;

    [JsonPropertyName("sum")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ResumeCompactJson? Resume { get; set; }

    [JsonPropertyName("m")]
    public List<MessageEssentielJson> Messages { get; set; } = new();
}

/// <summary>
/// Sérialise les conversations en JSON minimaliste puis les compresse avec GZip,
/// et compacte progressivement les anciens tours pour respecter le budget de contexte (25k–40k).
/// </summary>
public static partial class StockageConversationCompressee
{
    private static readonly JsonSerializerOptions JsonCompact = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static int EstimerTokens(string? texte) =>
        string.IsNullOrEmpty(texte) ? 0 : Math.Max(1, (texte.Length + 3) / 4);

    public static string EpurerPourEssentiel(string texte, int maxCaracteres = 900)
    {
        if (string.IsNullOrWhiteSpace(texte)) return "";
        var sansThinking = SupprimerBalisesThink().Replace(texte, " ");
        var normalise = EspacesMultiples().Replace(sansThinking.Trim(), " ");
        if (normalise.Length <= maxCaracteres) return normalise;
        return normalise[..(maxCaracteres - 1)].TrimEnd() + "…";
    }

    public static MessageEssentielJson VersEssentiel(MessageIa msg)
    {
        var essentiel = EpurerPourEssentiel(msg.Contenu, msg.Role == RoleMessageIa.Utilisateur ? 600 : 950);
        return new MessageEssentielJson
        {
            Role = msg.Role switch
            {
                RoleMessageIa.Utilisateur => "u",
                RoleMessageIa.Assistant => "a",
                _ => "s"
            },
            TimestampUnix = msg.Horodatage.ToUnixTimeSeconds(),
            ContenuEssentiel = essentiel,
            Action = string.IsNullOrWhiteSpace(msg.ActionResume) ? null : EpurerPourEssentiel(msg.ActionResume, 180),
            Tokens = msg.TokensEstimes > 0 ? msg.TokensEstimes : EstimerTokens(essentiel)
        };
    }

    public static MessageIa DepuisEssentiel(MessageEssentielJson m) => new(
        m.Role switch
        {
            "u" => RoleMessageIa.Utilisateur,
            "a" => RoleMessageIa.Assistant,
            _ => RoleMessageIa.Systeme
        },
        m.ContenuEssentiel,
        DateTimeOffset.FromUnixTimeSeconds(m.TimestampUnix),
        m.Action,
        m.Tokens);

    public static byte[] Compresser(FilConversationCompacte fil)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(fil, JsonCompact);
        using var sortie = new MemoryStream();
        using (var gzip = new GZipStream(sortie, CompressionLevel.Optimal, leaveOpen: true))
            gzip.Write(json, 0, json.Length);
        return sortie.ToArray();
    }

    public static FilConversationCompacte Decompresser(byte[] octetsCompresses)
    {
        if (octetsCompresses is null || octetsCompresses.Length == 0)
            return new FilConversationCompacte();

        using var entree = new MemoryStream(octetsCompresses);
        using var gzip = new GZipStream(entree, CompressionMode.Decompress);
        using var sortie = new MemoryStream();
        gzip.CopyTo(sortie);
        return JsonSerializer.Deserialize<FilConversationCompacte>(sortie.ToArray(), JsonCompact)
               ?? new FilConversationCompacte();
    }

    public static void SauvegarderFichier(string chemin, FilConversationCompacte fil)
    {
        var dossier = Path.GetDirectoryName(chemin);
        if (!string.IsNullOrWhiteSpace(dossier)) Directory.CreateDirectory(dossier);
        File.WriteAllBytes(chemin, Compresser(fil));
    }

    public static FilConversationCompacte ChargerFichier(string chemin)
    {
        if (!File.Exists(chemin)) return new FilConversationCompacte();
        try { return Decompresser(File.ReadAllBytes(chemin)); }
        catch { return new FilConversationCompacte(); }
    }

    [GeneratedRegex(@"<think>[\s\S]*?</think>", RegexOptions.IgnoreCase)]
    private static partial Regex SupprimerBalisesThink();

    [GeneratedRegex(@"\s+")]
    private static partial Regex EspacesMultiples();
}

/// <summary>
/// Compacte progressivement la conversation au fur et à mesure des échanges :
/// garde les tours récents intacts et condense les anciens tours en un résumé structuré.
/// </summary>
public sealed partial class ServiceCompactionConversation
{
    public const int SeuilMessagesDefaut = 8;
    public const int MessagesRecentsAConserver = 4;

    public async Task<bool> CompacterSiNecessaireAsync(
        FilConversationCompacte fil,
        int limiteContexteTokens,
        Func<string, CancellationToken, Task<string?>>? resumeurIa = null,
        bool forcer = false,
        CancellationToken ct = default)
    {
        var tokensActifs = fil.Messages.Sum(m => m.Tokens > 0 ? m.Tokens : StockageConversationCompressee.EstimerTokens(m.ContenuEssentiel));
        var budgetHistorique = Math.Max(1800, (int)(limiteContexteTokens * 0.35));

        var doitCompacter = forcer
            ? fil.Messages.Count > 2
            : fil.Messages.Count > SeuilMessagesDefaut || (tokensActifs > budgetHistorique && fil.Messages.Count > MessagesRecentsAConserver);

        if (!doitCompacter) return false;

        var aConserver = Math.Min(MessagesRecentsAConserver, Math.Max(2, fil.Messages.Count / 2));
        if (forcer && fil.Messages.Count <= aConserver)
            aConserver = Math.Max(1, fil.Messages.Count - 2);

        var nbACompacter = fil.Messages.Count - aConserver;
        if (nbACompacter <= 0) return false;

        var anciens = fil.Messages.Take(nbACompacter).ToList();
        var recents = fil.Messages.Skip(nbACompacter).ToList();

        var texteACondenser = ConstruireBlocACondenser(fil.Resume, anciens);
        string? syntheseIa = null;
        if (resumeurIa is not null)
        {
            try { syntheseIa = await resumeurIa(texteACondenser, ct); }
            catch { syntheseIa = null; }
        }

        var nouveauResume = ConstruireResumeCompact(fil.Resume, anciens, syntheseIa);
        fil.Resume = nouveauResume;
        fil.Messages = recents;
        return true;
    }

    public static IReadOnlyList<MessageIa> ConstruireFenetrePrompt(FilConversationCompacte fil, int maxTokensHistorique = 6000)
    {
        var resultat = new List<MessageIa>();
        var tokens = 0;

        if (fil.Resume is not null && !string.IsNullOrWhiteSpace(fil.Resume.Synthese))
        {
            var blocResume = new StringBuilder("[Mémoire compactée des échanges précédents] ");
            blocResume.Append(fil.Resume.Synthese);
            if (fil.Resume.FaitsCles.Count > 0)
                blocResume.Append(" | Faits: ").Append(string.Join(" ; ", fil.Resume.FaitsCles.Take(6)));
            if (fil.Resume.Entites.Count > 0)
                blocResume.Append(" | Références: ").Append(string.Join(", ", fil.Resume.Entites.Take(8)));
            var contenu = blocResume.ToString();
            tokens += StockageConversationCompressee.EstimerTokens(contenu);
            resultat.Add(new MessageIa(RoleMessageIa.Systeme, contenu, DateTimeOffset.FromUnixTimeSeconds(fil.Resume.MisAJourUnix)));
        }

        // Prendre les messages les plus récents dans la limite du budget alloué à l'historique.
        var pile = new Stack<MessageIa>();
        for (var i = fil.Messages.Count - 1; i >= 0; i--)
        {
            var m = StockageConversationCompressee.DepuisEssentiel(fil.Messages[i]);
            var t = m.TokensEstimes > 0 ? m.TokensEstimes : StockageConversationCompressee.EstimerTokens(m.Contenu);
            if (tokens + t > maxTokensHistorique && pile.Count >= 2) break;
            tokens += t;
            pile.Push(m);
        }

        while (pile.Count > 0)
            resultat.Add(pile.Pop());

        return resultat;
    }

    private static string ConstruireBlocACondenser(ResumeCompactJson? precedent, IReadOnlyList<MessageEssentielJson> anciens)
    {
        var sb = new StringBuilder();
        if (precedent is not null && !string.IsNullOrWhiteSpace(precedent.Synthese))
            sb.AppendLine("Résumé précédent : " + precedent.Synthese);
        foreach (var m in anciens)
        {
            var qui = m.Role == "u" ? "Utilisateur" : "Assistant";
            sb.Append(qui).Append(": ").AppendLine(m.ContenuEssentiel);
            if (!string.IsNullOrWhiteSpace(m.Action))
                sb.Append("  [Action: ").Append(m.Action).AppendLine("]");
        }
        return sb.ToString();
    }

    private static ResumeCompactJson ConstruireResumeCompact(
        ResumeCompactJson? precedent,
        IReadOnlyList<MessageEssentielJson> anciens,
        string? syntheseIa)
    {
        var faits = precedent?.FaitsCles.ToList() ?? new List<string>();
        var entites = new HashSet<string>(precedent?.Entites ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);

        foreach (var m in anciens)
        {
            if (!string.IsNullOrWhiteSpace(m.Action))
                faits.Add(StockageConversationCompressee.EpurerPourEssentiel(m.Action, 120));

            if (m.Role == "u")
                faits.Add("Demande: " + StockageConversationCompressee.EpurerPourEssentiel(m.ContenuEssentiel, 110));

            foreach (Match match in ReferencesMetier().Matches(m.ContenuEssentiel))
                entites.Add(match.Value);
        }

        // Garder au plus 8 faits essentiels et 12 entités pour éviter toute dérive de taille.
        if (faits.Count > 8)
            faits = faits.Skip(faits.Count - 8).ToList();

        string synthese;
        if (!string.IsNullOrWhiteSpace(syntheseIa))
        {
            synthese = StockageConversationCompressee.EpurerPourEssentiel(syntheseIa, 700);
        }
        else
        {
            var points = anciens
                .Select(m => $"{(m.Role == "u" ? "Q" : "R")}: {StockageConversationCompressee.EpurerPourEssentiel(m.ContenuEssentiel, 140)}")
                .TakeLast(4);
            var prefix = precedent is { Synthese.Length: > 0 }
                ? StockageConversationCompressee.EpurerPourEssentiel(precedent.Synthese, 260) + " | "
                : "";
            synthese = StockageConversationCompressee.EpurerPourEssentiel(prefix + string.Join(" ; ", points), 700);
        }

        return new ResumeCompactJson
        {
            Synthese = synthese,
            FaitsCles = faits,
            Entites = entites.Take(12).ToList(),
            NbMessagesCompactes = (precedent?.NbMessagesCompactes ?? 0) + anciens.Count,
            MisAJourUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        };
    }

    [GeneratedRegex(@"\b(?:CMD|CL|LIV|AG|REC)[-_ ]?\d{1,8}\b|\bPMLIV\|\d+\|\d{6}\b", RegexOptions.IgnoreCase)]
    private static partial Regex ReferencesMetier();
}

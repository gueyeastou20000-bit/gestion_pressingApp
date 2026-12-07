using System.Globalization;
using System.Text;

namespace PressingManager.Core.IA;

public sealed record ResultatRag(
    IReadOnlyList<DocumentRag> ExtraitsSelectionnes,
    string ContexteFormate,
    int TokensEstimes);

/// <summary>
/// Service RAG léger et rapide : indexe les connaissances de l'application et les données
/// métier en direct, puis n'injecte que les extraits pertinents pour la requête courante
/// afin de garder le prompt compact (25k–40k max).
/// </summary>
public sealed class ServiceRag
{
    private static readonly HashSet<string> MotsVides = new(StringComparer.Ordinal)
    {
        "le", "la", "les", "un", "une", "des", "du", "de", "d", "l", "et", "ou", "a", "au", "aux",
        "en", "dans", "par", "pour", "sur", "avec", "sans", "ce", "cet", "cette", "ces", "mon", "ma", "mes",
        "ton", "ta", "tes", "son", "sa", "ses", "nos", "vos", "leur", "leurs", "qui", "que", "quoi", "dont",
        "est", "sont", "etre", "avoir", "fait", "faire", "comment", "pourquoi", "quel", "quelle", "quels", "quelles",
        "je", "tu", "il", "elle", "nous", "vous", "ils", "elles", "on", "me", "te", "se", "y", "ne", "pas", "plus",
        "moi", "stp", "svp", "merci", "bonjour", "salut", "peux", "pouvez", "veux", "voudrais", "faut"
    };

    public ResultatRag RechercherContexte(
        string question,
        IEnumerable<DocumentRag>? documentsMetier = null,
        int topK = 5,
        int budgetTokens = 3200)
    {
        var corpus = new List<DocumentRag>(ConnaissanceApplication.Documents);
        if (documentsMetier is not null)
            corpus.AddRange(documentsMetier);

        var tokensRequete = Tokeniser(question);
        if (tokensRequete.Count == 0)
        {
            var defauts = corpus.Where(d => d.Categorie != "Application").Take(3).ToList();
            return Formater(defauts, budgetTokens);
        }

        // Calcul IDF sur le corpus courant
        var docTokens = corpus.Select(d => (Doc: d, Tokens: Tokeniser($"{d.Titre} {string.Join(' ', d.MotsCles)} {d.Contenu}"))).ToList();
        var nbDocs = Math.Max(1, docTokens.Count);
        var df = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in docTokens)
        {
            foreach (var terme in item.Tokens.Distinct(StringComparer.Ordinal))
                df[terme] = df.GetValueOrDefault(terme) + 1;
        }

        var scores = new List<(DocumentRag Doc, double Score)>();
        foreach (var item in docTokens)
        {
            double score = 0;
            var freq = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var t in item.Tokens)
                freq[t] = freq.GetValueOrDefault(t) + 1;

            var titreMots = Tokeniser(item.Doc.Titre + " " + string.Join(' ', item.Doc.MotsCles)).ToHashSet(StringComparer.Ordinal);

            foreach (var q in tokensRequete)
            {
                if (freq.TryGetValue(q, out var tf))
                {
                    var idf = Math.Log(1.0 + (double)nbDocs / (1.0 + df.GetValueOrDefault(q)));
                    var boostTitre = titreMots.Contains(q) ? 1.8 : 1.0;
                    score += (1.0 + Math.Log(tf)) * idf * boostTitre;
                }
                else
                {
                    // Correspondance partielle (préfixe >= 4 caractères) pour les variantes françaises
                    if (q.Length >= 4 && freq.Keys.Any(k => k.StartsWith(q, StringComparison.Ordinal) || q.StartsWith(k, StringComparison.Ordinal)))
                        score += 0.45;
                }
            }

            // Légère priorité aux données métier en direct si le score est non nul
            if (score > 0 && item.Doc.Categorie != "Application")
                score *= 1.15;

            if (score > 0)
                scores.Add((item.Doc, score));
        }

        var selection = scores
            .OrderByDescending(x => x.Score)
            .Take(Math.Max(1, topK))
            .Select(x => x.Doc)
            .ToList();

        if (selection.Count == 0)
            selection = corpus.Where(d => d.Categorie != "Application").Take(2).Concat(ConnaissanceApplication.Documents.Take(2)).ToList();

        return Formater(selection, budgetTokens);
    }

    private static ResultatRag Formater(IReadOnlyList<DocumentRag> docs, int budgetTokens)
    {
        var retenus = new List<DocumentRag>();
        var sb = new StringBuilder();
        var tokens = 0;

        foreach (var doc in docs)
        {
            var bloc = $"[{doc.Categorie} — {doc.Titre}]\n{doc.Contenu}\n";
            var t = StockageConversationCompressee.EstimerTokens(bloc);
            if (tokens + t > budgetTokens && retenus.Count > 0) break;
            sb.AppendLine(bloc);
            tokens += t;
            retenus.Add(doc);
        }

        return new ResultatRag(retenus, sb.ToString().Trim(), tokens);
    }

    public static List<string> Tokeniser(string? texte)
    {
        if (string.IsNullOrWhiteSpace(texte)) return new List<string>();
        var norm = EnleverAccents(texte).ToLowerInvariant();
        var resultat = new List<string>();
        var courant = new StringBuilder();

        foreach (var ch in norm)
        {
            if (char.IsLetterOrDigit(ch))
            {
                courant.Append(ch);
            }
            else if (courant.Length > 0)
            {
                var mot = courant.ToString();
                if (mot.Length >= 2 && !MotsVides.Contains(mot))
                    resultat.Add(mot);
                courant.Clear();
            }
        }
        if (courant.Length > 0)
        {
            var mot = courant.ToString();
            if (mot.Length >= 2 && !MotsVides.Contains(mot))
                resultat.Add(mot);
        }
        return resultat;
    }

    private static string EnleverAccents(string texte)
    {
        var formD = texte.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(formD.Length);
        foreach (var c in formD)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }
}

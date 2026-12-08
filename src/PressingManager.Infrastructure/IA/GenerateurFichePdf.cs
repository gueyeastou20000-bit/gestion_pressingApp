using System.Data;
using System.Globalization;
using PressingManager.Infrastructure.Clients;
using PressingManager.Infrastructure.Commandes;
using PressingManager.Infrastructure.Organisation;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PressingManager.Infrastructure.IA;

/// <summary>
/// Génère des fiches PDF structurées (Client, Commande, Analyse d'activité)
/// à la demande de l'assistant IA ou depuis les actions rapides.
/// </summary>
public sealed class GenerateurFichePdf
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    private const string Navy = "12264F";
    private const string Orange = "F97316";

    public GenerateurFichePdf() => QuestPDF.Settings.License = LicenseType.Community;

    public static string DossierParDefaut => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "KingPressing", "Fiches");

    public string GenererFicheClient(
        InfosEntreprise? entreprise,
        FicheClient client,
        IReadOnlyList<CommandeDuClient> historique,
        string? dossierSortie = null)
    {
        var dossier = dossierSortie ?? DossierParDefaut;
        Directory.CreateDirectory(dossier);
        var nomFichier = $"Fiche_Client_{NettoyerNom(client.Numero)}_{DateTime.Now:yyyyMMdd_HHmmss}.pdf";
        var chemin = Path.Combine(dossier, nomFichier);

        var totalDu = historique.Sum(h => h.SoldeRestant);
        var totalDepense = historique.Sum(h => h.MontantTotal);
        var devise = historique.FirstOrDefault()?.Devise ?? entreprise?.DeviseCode ?? "XAF";

        Document.Create(doc => doc.Page(page =>
        {
            ConfigurerPage(page, entreprise, "FICHE CLIENT", client.Numero);
            page.Content().PaddingTop(14).Column(col =>
            {
                col.Spacing(12);
                col.Item().Border(1).BorderColor("E2E8F0").Background("F8FAFC").Padding(12).Column(info =>
                {
                    info.Spacing(4);
                    info.Item().Text($"{client.Prenom} {client.Nom}".Trim()).FontSize(14).Bold().FontColor(Couleur(Navy));
                    info.Item().Text($"Téléphone : {client.Telephone}   |   E-mail : {client.Email ?? "Non renseigné"}");
                    info.Item().Text($"Adresse : {client.Adresse ?? "Non renseignée"}");
                    info.Item().Text($"Statut : {(client.EstRegulier ? "Client régulier" : "Client standard")}   |   Consentement e-mail : {(client.ConsentementEmail ? "Oui" : "Non")}");
                    if (!string.IsNullOrWhiteSpace(client.Observations))
                        info.Item().Text($"Observations : {client.Observations}").Italic();
                });

                col.Item().Row(row =>
                {
                    CarteKpi(row.RelativeItem(), "Commandes", historique.Count.ToString(Fr));
                    row.ConstantItem(10);
                    CarteKpi(row.RelativeItem(), "Total facturé", $"{totalDepense:N0} {devise}");
                    row.ConstantItem(10);
                    CarteKpi(row.RelativeItem(), "Solde restant dû", $"{totalDu:N0} {devise}", totalDu > 0);
                });

                col.Item().Text("Historique des commandes").FontSize(11).Bold().FontColor(Couleur(Navy));
                if (historique.Count == 0)
                {
                    col.Item().Text("Aucune commande enregistrée pour ce client.").Italic().FontColor(Colors.Grey.Darken1);
                }
                else
                {
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(c =>
                        {
                            c.RelativeColumn(1.4f);
                            c.RelativeColumn(1.2f);
                            c.RelativeColumn(1.3f);
                            c.RelativeColumn(1.2f);
                            c.RelativeColumn(1.2f);
                        });
                        table.Header(h =>
                        {
                            Cellule(h.Cell(), "Commande", true);
                            Cellule(h.Cell(), "Dépôt", true);
                            Cellule(h.Cell(), "Statut", true);
                            Cellule(h.Cell(), "Total", true, true);
                            Cellule(h.Cell(), "Reste dû", true, true);
                        });
                        for (var i = 0; i < historique.Count; i++)
                        {
                            var cmd = historique[i];
                            var bg = i % 2 == 0 ? "FFFFFF" : "F8FAFC";
                            Cellule(table.Cell(), cmd.Numero, false, false, bg);
                            Cellule(table.Cell(), cmd.DateDepot.ToLocalTime().ToString("dd/MM/yyyy", Fr), false, false, bg);
                            Cellule(table.Cell(), CommandeDepot.LibelleStatut(cmd.Statut), false, false, bg);
                            Cellule(table.Cell(), $"{cmd.MontantTotal:N0} {cmd.Devise}", false, true, bg);
                            Cellule(table.Cell(), $"{cmd.SoldeRestant:N0} {cmd.Devise}", false, true, bg);
                        }
                    });
                }
            });
        })).GeneratePdf(chemin);

        return chemin;
    }

    public string GenererFicheCommande(
        InfosEntreprise? entreprise,
        CommandeDetail commande,
        IReadOnlyList<LigneCommande> lignes,
        IReadOnlyList<ChangementStatut> historique,
        string? clientNom = null,
        string? dossierSortie = null)
    {
        var dossier = dossierSortie ?? DossierParDefaut;
        Directory.CreateDirectory(dossier);
        var nomFichier = $"Fiche_Commande_{NettoyerNom(commande.Numero)}_{DateTime.Now:yyyyMMdd_HHmmss}.pdf";
        var chemin = Path.Combine(dossier, nomFichier);

        Document.Create(doc => doc.Page(page =>
        {
            ConfigurerPage(page, entreprise, "FICHE DE SUIVI COMMANDE", commande.Numero);
            page.Content().PaddingTop(14).Column(col =>
            {
                col.Spacing(12);
                col.Item().Border(1).BorderColor("E2E8F0").Background("F8FAFC").Padding(12).Column(info =>
                {
                    info.Spacing(4);
                    info.Item().Text($"Statut actuel : {CommandeDepot.LibelleStatut(commande.Statut)}").FontSize(12).Bold().FontColor(Couleur(Navy));
                    if (!string.IsNullOrWhiteSpace(clientNom))
                        info.Item().Text($"Client : {clientNom}");
                    info.Item().Text($"Dépôt : {commande.DateDepot.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Fr)}   |   Retrait prévu : {(commande.DateRetraitPrevue?.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Fr) ?? "Non défini")}");
                    if (!string.IsNullOrWhiteSpace(commande.Observations))
                        info.Item().Text($"Observations : {commande.Observations}").Italic();
                });

                col.Item().Text("Articles et prestations").FontSize(11).Bold().FontColor(Couleur(Navy));
                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        c.RelativeColumn(1.2f);
                        c.RelativeColumn(2.4f);
                        c.RelativeColumn(0.8f);
                        c.RelativeColumn(1.2f);
                        c.RelativeColumn(1.2f);
                    });
                    table.Header(h =>
                    {
                        Cellule(h.Cell(), "Étiquette", true);
                        Cellule(h.Cell(), "Article / Prestation", true);
                        Cellule(h.Cell(), "Qté", true, true);
                        Cellule(h.Cell(), "P.U.", true, true);
                        Cellule(h.Cell(), "Total", true, true);
                    });
                    for (var i = 0; i < lignes.Count; i++)
                    {
                        var l = lignes[i];
                        var bg = i % 2 == 0 ? "FFFFFF" : "F8FAFC";
                        Cellule(table.Cell(), l.Etiquette, false, false, bg);
                        Cellule(table.Cell(), $"{l.Article} — {l.Prestation}", false, false, bg);
                        Cellule(table.Cell(), l.Quantite.ToString("0.##", Fr), false, true, bg);
                        Cellule(table.Cell(), $"{l.PrixUnitaire:N0}", false, true, bg);
                        Cellule(table.Cell(), $"{l.TotalLigne:N0}", false, true, bg);
                    }
                });

                col.Item().Row(row =>
                {
                    CarteKpi(row.RelativeItem(), "Total TTC", $"{commande.MontantTotal:N0} {commande.Devise}");
                    row.ConstantItem(10);
                    CarteKpi(row.RelativeItem(), "Net payé", $"{commande.NetPaye:N0} {commande.Devise}");
                    row.ConstantItem(10);
                    CarteKpi(row.RelativeItem(), "Solde restant", $"{commande.SoldeRestant:N0} {commande.Devise}", commande.SoldeRestant > 0);
                });

                if (historique.Count > 0)
                {
                    col.Item().Text("Journal des statuts").FontSize(11).Bold().FontColor(Couleur(Navy));
                    foreach (var h in historique.Take(10))
                    {
                        col.Item().Text($"• {h.DateHeure.ToLocalTime():dd/MM/yyyy HH:mm} — {h.Nouveau} {(string.IsNullOrWhiteSpace(h.Utilisateur) ? "" : $"({h.Utilisateur})")} {(string.IsNullOrWhiteSpace(h.Commentaire) ? "" : $": {h.Commentaire}")}");
                    }
                }
            });
        })).GeneratePdf(chemin);

        return chemin;
    }

    public string GenererFicheAnalyse(
        InfosEntreprise? entreprise,
        string titrePeriode,
        IReadOnlyDictionary<string, string> indicateurs,
        DataTable? tableDetail = null,
        string? commentaireAnalyse = null,
        string? dossierSortie = null)
    {
        var dossier = dossierSortie ?? DossierParDefaut;
        Directory.CreateDirectory(dossier);
        var nomFichier = $"Fiche_Analyse_{DateTime.Now:yyyyMMdd_HHmmss}.pdf";
        var chemin = Path.Combine(dossier, nomFichier);

        Document.Create(doc => doc.Page(page =>
        {
            ConfigurerPage(page, entreprise, "FICHE D'ANALYSE D'ACTIVITÉ", titrePeriode);
            page.Content().PaddingTop(14).Column(col =>
            {
                col.Spacing(12);

                col.Item().Border(1).BorderColor("E2E8F0").Background("F8FAFC").Padding(12).Column(kpis =>
                {
                    kpis.Spacing(5);
                    kpis.Item().Text("Indicateurs clés").FontSize(11).Bold().FontColor(Couleur(Navy));
                    foreach (var kv in indicateurs)
                        kpis.Item().Text($"• {kv.Key} : {kv.Value}");
                });

                if (!string.IsNullOrWhiteSpace(commentaireAnalyse))
                {
                    col.Item().Border(1).BorderColor(Couleur(Orange)).Background("FFF7ED").Padding(12).Column(ana =>
                    {
                        ana.Item().Text("Synthèse & Recommandations IA").FontSize(11).Bold().FontColor(Couleur(Navy));
                        ana.Item().PaddingTop(4).Text(commentaireAnalyse);
                    });
                }

                if (tableDetail is not null && tableDetail.Rows.Count > 0)
                {
                    var nbCols = Math.Min(6, tableDetail.Columns.Count);
                    col.Item().Text(string.IsNullOrWhiteSpace(tableDetail.TableName) ? "Détail chiffré" : tableDetail.TableName)
                        .FontSize(11).Bold().FontColor(Couleur(Navy));
                    col.Item().Table(t =>
                    {
                        t.ColumnsDefinition(c =>
                        {
                            for (var i = 0; i < nbCols; i++) c.RelativeColumn();
                        });
                        t.Header(h =>
                        {
                            for (var i = 0; i < nbCols; i++)
                                Cellule(h.Cell(), tableDetail.Columns[i].ColumnName, true);
                        });
                        var maxLignes = Math.Min(35, tableDetail.Rows.Count);
                        for (var r = 0; r < maxLignes; r++)
                        {
                            var bg = r % 2 == 0 ? "FFFFFF" : "F8FAFC";
                            for (var c = 0; c < nbCols; c++)
                                Cellule(t.Cell(), Convert.ToString(tableDetail.Rows[r][c], Fr) ?? "", false, false, bg);
                        }
                    });
                }
            });
        })).GeneratePdf(chemin);

        return chemin;
    }

    private static void ConfigurerPage(PageDescriptor page, InfosEntreprise? entreprise, string titre, string sousTitre)
    {
        page.Size(PageSizes.A4);
        page.Margin(32);
        page.PageColor(Colors.White);
        page.DefaultTextStyle(x => x.FontFamily("Lato").FontSize(9.5f).FontColor(Colors.Grey.Darken4));

        page.Header().Column(header =>
        {
            header.Item().Row(row =>
            {
                row.RelativeItem().Column(c =>
                {
                    c.Item().Text(entreprise?.Nom ?? "KING PRESSING").FontSize(16).Bold().FontColor(Couleur(Navy));
                    if (!string.IsNullOrWhiteSpace(entreprise?.Adresse)) c.Item().Text(entreprise.Adresse).FontSize(8.5f);
                    if (!string.IsNullOrWhiteSpace(entreprise?.Telephone)) c.Item().Text($"Tél : {entreprise.Telephone}").FontSize(8.5f);
                });
                row.ConstantItem(220).AlignRight().Column(r =>
                {
                    r.Item().AlignRight().Text(titre).FontSize(13).Bold().FontColor(Couleur(Navy));
                    r.Item().AlignRight().PaddingTop(3).Background(Couleur(Orange)).PaddingHorizontal(8).PaddingVertical(3)
                        .Text(sousTitre).FontSize(8.5f).Bold().FontColor(Couleur(Navy));
                    r.Item().AlignRight().PaddingTop(3).Text($"Éditée le {DateTime.Now:dd/MM/yyyy HH:mm}").FontSize(8).FontColor(Colors.Grey.Darken1);
                });
            });
            header.Item().PaddingTop(8).LineHorizontal(1.5f).LineColor(Couleur(Navy));
        });

        page.Footer().AlignCenter().Text(x =>
        {
            x.Span("KING PRESSING — Document généré par l'Assistant IA · Page ");
            x.CurrentPageNumber();
            x.Span(" / ");
            x.TotalPages();
        });
    }

    private static void CarteKpi(IContainer container, string label, string valeur, bool alerte = false)
    {
        container.Border(1).BorderColor(alerte ? "FCA5A5" : "E2E8F0")
            .Background(alerte ? "FEF2F2" : "FFFFFF").Padding(10).Column(c =>
            {
                c.Item().Text(label).FontSize(8).FontColor(Colors.Grey.Darken1);
                c.Item().Text(valeur).FontSize(12).Bold().FontColor(alerte ? Colors.Red.Darken2 : Couleur(Navy));
            });
    }

    private static void Cellule(IContainer c, string texte, bool entete, bool droite = false, string bg = "FFFFFF")
    {
        var cell = c.Background(entete ? Navy : bg).PaddingVertical(5).PaddingHorizontal(6);
        if (droite) cell = cell.AlignRight();
        var span = cell.Text(texte).FontSize(8.5f);
        if (entete) span.Bold().FontColor(Colors.White);
    }

    private static QuestPDF.Infrastructure.Color Couleur(string hex) => QuestPDF.Infrastructure.Color.FromHex(hex);

    private static string NettoyerNom(string? valeur)
    {
        if (string.IsNullOrWhiteSpace(valeur)) return "doc";
        var invalides = Path.GetInvalidFileNameChars();
        return new string(valeur.Select(c => invalides.Contains(c) ? '_' : c).ToArray());
    }
}

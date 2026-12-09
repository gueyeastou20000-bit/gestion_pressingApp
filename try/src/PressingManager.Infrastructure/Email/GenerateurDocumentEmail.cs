using System.Globalization;
using System.Text.Json;
using PressingManager.Core.Email;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PressingManager.Infrastructure.Email;

/// <summary>Génère localement les factures et reçus joints aux messages de transaction.</summary>
public sealed class GenerateurDocumentEmail : IGenerateurDocumentEmail
{
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("fr-FR");
    private const string Navy = "12264F";
    private const string Orange = "F97316";

    public GenerateurDocumentEmail() => QuestPDF.Settings.License = LicenseType.Community;

    public PieceJointeEmail Generer(EmailSortant email) => Generer(email, null, null);

    public PieceJointeEmail Generer(EmailSortant email, byte[]? logo, string? logoMime)
    {
        using var document = JsonDocument.Parse(email.DonneesJson);
        var root = document.RootElement;
        var type = email.TypeEmail;
        var libelle = type switch
        {
            TypesEmail.PaiementRecu => "REÇU DE PAIEMENT",
            TypesEmail.Remboursement => "REÇU DE REMBOURSEMENT",
            TypesEmail.LivraisonConfirmee => "REÇU FINAL DE LIVRAISON",
            TypesEmail.RapportCommande => "RÉCAPITULATIF DE COMMANDE",
            TypesEmail.DemandePaiement => "FACTURE — DEMANDE DE PAIEMENT",
            _ => "FACTURE / NOTE DE COMMANDE"
        };
        var numero = Lire(root, "numero_recu") ?? Lire(root, "numero") ?? email.Id.ToString(Culture);
        var nom = NomFichier(type, numero);
        var lignes = LireLignes(root);
        var paiements = LirePaiements(root);

        var pdf = Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(36);
            page.PageColor(Colors.White);
            page.DefaultTextStyle(x => x.FontFamily("Lato").FontSize(9).FontColor(Colors.Grey.Darken4));
            page.Header().Column(header =>
            {
                header.Item().Row(row =>
                {
                    row.RelativeItem().Column(company =>
                    {
                        if (logo is { Length: > 0 } && logoMime is "image/png" or "image/jpeg")
                            company.Item().Height(44).Image(logo).FitArea();
                        company.Item().Text(Lire(root, "entreprise") ?? "Pressing Manager").FontSize(17).Bold().FontColor(Color(Navy));
                        company.Item().Text(Lire(root, "agence") ?? "Agence").FontSize(10).FontColor(Colors.Grey.Darken1);
                        company.Item().Text(Join(Lire(root, "agence_adresse"), Lire(root, "agence_telephone"), Lire(root, "agence_email")));
                    });
                    row.ConstantItem(210).AlignRight().Column(title =>
                    {
                        title.Item().AlignRight().Text(libelle).FontSize(14).Bold().FontColor(Color(Navy));
                        title.Item().AlignRight().Text($"N° {numero}").FontSize(10).SemiBold();
                        title.Item().AlignRight().Text(Lire(root, "date_document") ?? Lire(root, "date_paiement") ?? DateTimeOffset.Now.ToString("dd/MM/yyyy HH:mm", Culture));
                        title.Item().AlignRight().PaddingTop(4).Background(Color(Orange)).PaddingHorizontal(8).PaddingVertical(4)
                            .Text(Lire(root, "statut_document") ?? Statut(type)).FontSize(8).Bold().FontColor(Color(Navy));
                    });
                });
                header.Item().PaddingTop(12).LineHorizontal(1.5f).LineColor(Color(Navy));
            });

            page.Content().PaddingTop(18).Column(content =>
            {
                content.Spacing(14);
                content.Item().Row(row =>
                {
                    row.RelativeItem().Element(Block).Column(c =>
                    {
                        c.Item().Text("CLIENT").FontSize(8).Bold().FontColor(Colors.Grey.Darken1);
                        c.Item().Text(Lire(root, "client") ?? email.DestinataireNom ?? "Client").Bold();
                        AddOptional(c, Lire(root, "client_telephone"));
                        AddOptional(c, Lire(root, "client_email") ?? email.DestinataireEmail);
                    });
                    row.ConstantItem(12);
                    row.RelativeItem().Element(Block).Column(c =>
                    {
                        c.Item().Text("COMMANDE").FontSize(8).Bold().FontColor(Colors.Grey.Darken1);
                        c.Item().Text(Lire(root, "numero") ?? numero).Bold();
                        AddOptional(c, Lire(root, "date_depot"), "Dépôt : ");
                        AddOptional(c, Lire(root, "date_retrait_prevue"), "Retrait prévu : ");
                    });
                });

                if (lignes.Count > 0)
                {
                    content.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.RelativeColumn(4);
                            columns.ConstantColumn(40);
                            columns.RelativeColumn(1.4f);
                            columns.RelativeColumn(1.4f);
                        });
                        table.Header(header =>
                        {
                            Cell(header.Cell(), "DÉSIGNATION", true);
                            Cell(header.Cell(), "QTÉ", true, true);
                            Cell(header.Cell(), "PRIX UNIT.", true, true);
                            Cell(header.Cell(), "TOTAL", true, true);
                        });
                        foreach (var line in lignes)
                        {
                            var background = lignes.IndexOf(line) % 2 == 0 ? "F4F6FA" : "FFFFFF";
                            Cell(table.Cell(), line.Designation, false, false, background);
                            Cell(table.Cell(), line.Quantite.ToString("0.##", Culture), false, true, background);
                            Cell(table.Cell(), Montant(line.Prix), false, true, background);
                            Cell(table.Cell(), Montant(line.Total), false, true, background);
                        }
                    });
                }
                else
                    content.Item().Text("Détail des articles : voir le récapitulatif de commande enregistré.").FontColor(Colors.Grey.Darken1);

                content.Item().AlignRight().Width(260).Column(totals =>
                {
                    Total(totals, "Sous-total", LireNombre(root, "sous_total"));
                    Total(totals, "Remise", LireNombre(root, "remise"));
                    Total(totals, "Livraison", LireNombre(root, "frais_livraison"));
                    totals.Item().PaddingTop(4).LineHorizontal(1).LineColor(Color(Navy));
                    Total(totals, "TOTAL", LireNombre(root, "total"), true);
                    Total(totals, "Déjà payé", LireNombre(root, "deja_paye") ?? LireNombre(root, "total_paye"));
                    Total(totals, "Reste à payer", LireNombre(root, "solde_restant"), true);
                });

                if (paiements.Count > 0)
                {
                    content.Item().Text("HISTORIQUE DES PAIEMENTS").FontSize(9).Bold().FontColor(Color(Navy));
                    content.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns => { columns.RelativeColumn(1.4f); columns.RelativeColumn(1.2f); columns.RelativeColumn(2); columns.RelativeColumn(1.2f); });
                        table.Header(header => { Cell(header.Cell(), "DATE", true); Cell(header.Cell(), "MODE", true); Cell(header.Cell(), "RÉFÉRENCE", true); Cell(header.Cell(), "MONTANT", true, true); });
                        foreach (var payment in paiements)
                        {
                            Cell(table.Cell(), payment.Date); Cell(table.Cell(), payment.Moyen); Cell(table.Cell(), payment.Reference); Cell(table.Cell(), Montant(payment.Montant), false, true);
                        }
                    });
                }

                if (type == TypesEmail.Remboursement)
                {
                    content.Item().Element(Block).Column(c =>
                    {
                        c.Item().Text("REMBOURSEMENT").FontSize(9).Bold().FontColor(Color(Navy));
                        c.Item().Text($"Motif : {Lire(root, "motif") ?? "—"}");
                        c.Item().Text($"Montant : {Montant(LireNombre(root, "montant_paiement") ?? 0)} {Lire(root, "devise") ?? ""}").Bold();
                    });
                }
                content.Item().PaddingTop(8).Text(Lire(root, "conditions") ?? "Document généré automatiquement. Merci de votre confiance.")
                    .FontSize(8).FontColor(Colors.Grey.Darken1);
            });

            page.Footer().PaddingTop(8).Row(row =>
            {
                row.RelativeItem().Text("Document généré automatiquement").FontSize(8).FontColor(Colors.Grey.Darken1);
                row.ConstantItem(110).AlignRight().Text(text =>
                {
                    text.Span("Page ");
                    text.CurrentPageNumber();
                    text.Span(" / ");
                    text.TotalPages();
                });
            });
        })).GeneratePdf();

        return new PieceJointeEmail(nom, "application/pdf", pdf);
    }

    private static void Cell(IContainer descriptor, string value, bool header = false, bool right = false, string? background = null)
    {
        var cell = descriptor.PaddingVertical(7).PaddingHorizontal(6);
        if (header) cell = cell.Background(Color(Navy));
        else if (background is not null) cell = cell.Background(Color(background));
        var text = cell.Text(value);
        if (header) text.FontColor(Colors.White).Bold().FontSize(7);
        if (right) text.AlignRight();
    }

    private static IContainer Block(IContainer container) => container.Background(Color("F4F6FA")).Padding(10);

    private static void Total(ColumnDescriptor column, string label, decimal? amount, bool strong = false)
    {
        if (amount is null) return;
        column.Item().PaddingVertical(2).Row(row =>
        {
            var labelText = row.RelativeItem().Text(label).FontSize(strong ? 9 : 8);
            var amountText = row.ConstantItem(105).AlignRight().Text(Montant(amount.Value)).FontSize(strong ? 9 : 8);
            if (strong) { labelText.Bold(); amountText.Bold(); }
            else { labelText.SemiBold(); amountText.SemiBold(); }
        });
    }

    private static void AddOptional(ColumnDescriptor column, string? value, string prefix = "")
    {
        if (!string.IsNullOrWhiteSpace(value)) column.Item().Text(prefix + value).FontSize(8);
    }

    private static string Statut(string type) => type switch
    {
        TypesEmail.PaiementRecu => "PAYÉ",
        TypesEmail.Remboursement => "REMBOURSÉ",
        TypesEmail.DemandePaiement => "À PAYER",
        _ => "ENREGISTRÉ"
    };

    private static string NomFichier(string type, string numero)
    {
        var prefixe = type switch
        {
            TypesEmail.PaiementRecu => "Recu",
            TypesEmail.Remboursement => "Remboursement",
            TypesEmail.DemandePaiement => "Facture",
            TypesEmail.LivraisonConfirmee => "Recu_final",
            TypesEmail.LivraisonQrClient => "Facture_actualisee",
            TypesEmail.RapportCommande => "Rapport_commande",
            _ => "Commande"
        };
        var sur = new string(numero.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').ToArray());
        return $"{prefixe}_{(string.IsNullOrEmpty(sur) ? "document" : sur)}.pdf";
    }

    private static string? Lire(JsonElement root, string cle)
    {
        if (!root.TryGetProperty(cle, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
    }

    private static decimal? LireNombre(JsonElement root, string cle) =>
        decimal.TryParse(Lire(root, cle), NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static List<LigneDocument> LireLignes(JsonElement root)
    {
        var result = new List<LigneDocument>();
        if (!root.TryGetProperty("lignes", out var array) || array.ValueKind != JsonValueKind.Array) return result;
        foreach (var item in array.EnumerateArray())
        {
            var quantity = LireNombre(item, "quantite") ?? 1;
            var price = LireNombre(item, "prix_unitaire") ?? 0;
            result.Add(new LigneDocument(Lire(item, "designation") ?? "Article", quantity, price,
                LireNombre(item, "total") ?? LireNombre(item, "total_ligne") ?? quantity * price));
        }
        return result;
    }

    private static List<PaiementDocument> LirePaiements(JsonElement root)
    {
        var result = new List<PaiementDocument>();
        if (!root.TryGetProperty("paiements", out var array) || array.ValueKind != JsonValueKind.Array) return result;
        foreach (var item in array.EnumerateArray())
            result.Add(new PaiementDocument(Lire(item, "date") ?? "", Lire(item, "moyen") ?? "",
                Lire(item, "reference") ?? "", LireNombre(item, "montant") ?? 0));
        return result;
    }

    private static string Montant(decimal value) => value.ToString("N0", Culture);
    private static string Join(params string?[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
    private static QuestPDF.Infrastructure.Color Color(string hex) => QuestPDF.Infrastructure.Color.FromHex(hex);

    private sealed record LigneDocument(string Designation, decimal Quantite, decimal Prix, decimal Total);
    private sealed record PaiementDocument(string Date, string Moyen, string Reference, decimal Montant);
}

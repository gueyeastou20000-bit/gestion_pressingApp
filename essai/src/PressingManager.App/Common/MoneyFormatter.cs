using System.Globalization;

namespace PressingManager.App.Common;

/// <summary>Affiche un montant avec la bonne devise (ex : 245 000 FCFA, 12,50 €).</summary>
public static class MoneyFormatter
{
    private static readonly CultureInfo Fr = new("fr-FR");

    public static string Format(decimal amount, string currencyCode)
    {
        var isCfa = currencyCode is "XAF" or "XOF";
        var symbol = currencyCode switch
        {
            "XAF" or "XOF" => "FCFA",
            "EUR" => "€",
            "USD" => "$",
            _ => currencyCode
        };
        return amount.ToString(isCfa ? "N0" : "N2", Fr) + " " + symbol;
    }

    public static string Number(long value) => value.ToString("N0", Fr);
}

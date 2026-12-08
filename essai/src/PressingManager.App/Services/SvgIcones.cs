using System.Windows.Media;
using System.IO;
using System.Xml.Linq;

namespace PressingManager.App.Services;

/// <summary>Charge les tracés SVG d'interface et les remet à WPF comme géométries vectorielles.</summary>
public static class SvgIcones
{
    private const string NamespaceSvg = "http://www.w3.org/2000/svg";
    private static readonly Lazy<IReadOnlyDictionary<string, Geometry>> Cache = new(Charger);

    public static Geometry Obtenir(string nom) => Cache.Value.TryGetValue(nom, out var geometrie)
        ? geometrie
        : Geometry.Parse("M4,4 H20 V20 H4 Z");

    private static IReadOnlyDictionary<string, Geometry> Charger()
    {
        var chemin = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Icons", "interface.svg");
        var document = XDocument.Load(chemin);
        var geometries = new Dictionary<string, Geometry>(StringComparer.Ordinal);
        foreach (var symbole in document.Descendants(XName.Get("symbol", NamespaceSvg)))
        {
            var nom = (string?)symbole.Attribute("id");
            var data = symbole.Element(XName.Get("path", NamespaceSvg))?.Attribute("d")?.Value;
            if (string.IsNullOrWhiteSpace(nom) || string.IsNullOrWhiteSpace(data)) continue;
            var geometry = Geometry.Parse(data);
            geometry.Freeze();
            geometries[nom] = geometry;
        }
        return geometries;
    }
}

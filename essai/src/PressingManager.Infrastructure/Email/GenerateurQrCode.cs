using PressingManager.Core.Email;
using QRCoder;

namespace PressingManager.Infrastructure.Email;

/// <summary>Génère le PNG du QR code (paquet QRCoder, sans dépendance à Windows).</summary>
public sealed class GenerateurQrCode : IGenerateurQr
{
    public byte[] GenererPng(string contenu)
    {
        using var generateur = new QRCodeGenerator();
        using var donnees = generateur.CreateQrCode(contenu, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(donnees);
        return png.GetGraphic(8);
    }
}

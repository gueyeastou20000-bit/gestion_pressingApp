using System.IO;
using System.Net.Sockets;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using PressingManager.Core.Email;

namespace PressingManager.Infrastructure.Email;

/// <summary>
/// Envoi SMTP avec MailKit. Le certificat du serveur est vérifié.
/// Deviennent ReseauIndisponibleException (l'e-mail sera reporté, sans compter d'essai) :
/// DNS, hôte injoignable, délai dépassé, et connexion coupée pendant la connexion ou la négociation TLS.
/// Un refus d'authentification ou un certificat invalide reste une vraie erreur.
/// Variable facultative PRESSING_SMTP_SANS_REVOCATION=1 : ne pas vérifier la révocation du certificat
/// (utile sur un réseau qui bloque OCSP/CRL ; le certificat reste vérifié).
/// </summary>
public sealed class ExpediteurMailKit : IExpediteurEmail
{
    public async Task EnvoyerAsync(ConfigurationSmtp configuration, MessageEmail message, CancellationToken ct = default)
    {
        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(configuration.NomExpediteur, configuration.AdresseExpediteur));
        if (!string.IsNullOrWhiteSpace(configuration.AdresseReponse))
            mime.ReplyTo.Add(MailboxAddress.Parse(configuration.AdresseReponse));
        mime.To.Add(new MailboxAddress(message.DestinataireNom ?? string.Empty, message.DestinataireEmail));
        mime.Subject = message.Objet;

        var corps = new BodyBuilder { HtmlBody = message.CorpsHtml, TextBody = message.CorpsTexte };
        foreach (var image in message.Images)
        {
            var extension = image.TypeMime == "image/jpeg" ? ".jpg" : ".png";
            var ressource = corps.LinkedResources.Add(image.ContentId + extension, image.Contenu, ContentType.Parse(image.TypeMime));
            ressource.ContentId = image.ContentId;
        }
        foreach (var piece in message.PiecesJointes ?? Array.Empty<PieceJointeEmail>())
            corps.Attachments.Add(piece.NomFichier, piece.Contenu, ContentType.Parse(piece.TypeMime));
        mime.Body = corps.ToMessageBody();

        using var client = new SmtpClient { Timeout = 30_000 };
        if (Environment.GetEnvironmentVariable("PRESSING_SMTP_SANS_REVOCATION") is "1" or "true")
            client.CheckCertificateRevocation = false;

        var options = configuration.Securite == SecuriteSmtp.SslTls
            ? SecureSocketOptions.SslOnConnect
            : SecureSocketOptions.StartTls;

        try
        {
            await client.ConnectAsync(configuration.Hote, configuration.Port, options, ct);
        }
        catch (Exception ex) when (ex is SocketException or TimeoutException or IOException or SmtpProtocolException)
        {
            throw new ReseauIndisponibleException(
                $"Connexion impossible à {configuration.Hote}:{configuration.Port} ({ex.GetType().Name} : {ex.Message}).", ex);
        }

        await client.AuthenticateAsync(configuration.Identifiant, configuration.MotDePasse, ct);
        await client.SendAsync(mime, ct);
        await client.DisconnectAsync(true, ct);
    }
}

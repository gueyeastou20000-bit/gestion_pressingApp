namespace PressingManager.Core.Email;

/// <summary>
/// Un cycle d'envoi : réserve les e-mails dus un par un, les envoie avec le SMTP de leur entreprise (RG-76)
/// et enregistre le résultat. Garanties :
///  - une coupure réseau ne compte pas comme tentative et n'est jamais bloquante (RG-75) ;
///  - une configuration SMTP absente ou illisible reporte l'e-mail sans l'user (c'est un problème de réglage) ;
///  - un message impossible à construire ou refusé par le serveur passe par email_marquer_echec ;
///  - aucun mot de passe ni code n'est écrit dans le journal.
/// Limite connue : si l'envoi réussit mais que l'enregistrement en base échoue, l'e-mail sera renvoyé (au moins une fois).
/// </summary>
public sealed class ServiceEnvoiEmails
{
    public static readonly TimeSpan DelaiReseau = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan DelaiConfiguration = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan DelaiLimiteHoraire = TimeSpan.FromMinutes(10);

    private enum Issue { Envoye, Echec, Reporte, ReseauCoupe }

    private readonly IFileEmailRepository _file;
    private readonly IConfigurationSmtpRepository _configurations;
    private readonly IExpediteurEmail _expediteur;
    private readonly ConstructeurMessages _constructeur;
    private readonly Action<string>? _journal;
    private readonly int _maxParCycle;

    public ServiceEnvoiEmails(
        IFileEmailRepository file,
        IConfigurationSmtpRepository configurations,
        IExpediteurEmail expediteur,
        IGenerateurQr generateurQr,
        Action<string>? journal = null,
        int maxParCycle = 50,
        IGenerateurDocumentEmail? generateurDocuments = null)
    {
        _file = file;
        _configurations = configurations;
        _expediteur = expediteur;
        _constructeur = new ConstructeurMessages(generateurQr, generateurDocuments);
        _journal = journal;
        _maxParCycle = maxParCycle;
    }

    public async Task<ResumeCycle> ExecuterCycleAsync(CancellationToken ct = default)
    {
        int envoyes = 0, echecs = 0, reportes = 0;

        for (int i = 0; i < _maxParCycle; i++)
        {
            ct.ThrowIfCancellationRequested();
            await using var reservation = await _file.ReserverProchainAsync(ct);
            if (reservation is null) break;

            var issue = await TraiterAsync(reservation, ct);
            switch (issue)
            {
                case Issue.Envoye: envoyes++; break;
                case Issue.Echec: echecs++; break;
                default: reportes++; break;
            }
            if (issue == Issue.ReseauCoupe) break;   // inutile d'insister : les autres restent dus
        }
        return new ResumeCycle(envoyes, echecs, reportes);
    }

    /// <summary>Envoie une entrée précise de la file, sans consommer les messages plus anciens.</summary>
    public async Task<ResumeCycle?> EnvoyerImmediatementAsync(long emailId, CancellationToken ct = default)
    {
        if (_file is not IFileEmailCiblable ciblable)
            throw new NotSupportedException("Le dépôt d'e-mails ne permet pas la réservation ciblée.");
        await using var reservation = await ciblable.ReserverAsync(emailId, ct);
        if (reservation is null) return null;
        var issue = await TraiterAsync(reservation, ct);
        return issue switch
        {
            Issue.Envoye => new ResumeCycle(1, 0, 0),
            Issue.Echec => new ResumeCycle(0, 1, 0),
            _ => new ResumeCycle(0, 0, 1)
        };
    }

    /// <summary>Bouton « e-mail de test » (CDC §4.14.2) : envoie un message simple avec la configuration de l'entreprise.</summary>
    public async Task EnvoyerTestAsync(long entrepriseId, string destinataire, CancellationToken ct = default)
    {
        var config = await _configurations.ObtenirAsync(entrepriseId, ct)
            ?? throw new InvalidOperationException("Aucune configuration SMTP active pour cette entreprise.");
        var logoOk = config.Logo is { Length: > 0 } && config.LogoMime is "image/png" or "image/jpeg";
        var corpsHtml = "<html><body style=\"font-family:Arial,sans-serif;color:#0F172A\"><div style=\"background:#0B1B3A;color:#fff;padding:20px\">" +
            (logoOk ? "<img src=\"cid:logo-entreprise@pressing.local\" alt=\"Logo\" style=\"max-width:180px;max-height:64px\">" : "Pressing Manager") +
            "</div><p>Ceci est un e-mail de test. La configuration SMTP fonctionne.</p></body></html>";
        var images = logoOk
            ? new[] { new ImageInline("logo-entreprise@pressing.local", config.LogoMime!, config.Logo!) }
            : Array.Empty<ImageInline>();
        var message = new MessageEmail(destinataire, null, "Pressing Manager : e-mail de test",
            corpsHtml, "Ceci est un e-mail de test. La configuration SMTP fonctionne.\n", images);
        await _expediteur.EnvoyerAsync(config, message, ct);
    }

    private async Task<Issue> TraiterAsync(IReservationEmail r, CancellationToken ct)
    {
        var email = r.Email;

        ConfigurationSmtp? config;
        try
        {
            config = await _configurations.ObtenirAsync(email.EntrepriseId, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            await r.ReporterAsync(DelaiConfiguration, "Configuration SMTP illisible : " + Court(ex.Message), ct);
            Journaliser($"E-mail {email.Id} reporté : configuration SMTP illisible.");
            return Issue.Reporte;
        }

        if (config is null)
        {
            await r.ReporterAsync(DelaiConfiguration, "Aucune configuration SMTP active pour cette entreprise.", ct);
            Journaliser($"E-mail {email.Id} reporté : pas de configuration SMTP (entreprise {email.EntrepriseId}).");
            return Issue.Reporte;
        }

        if (config.LimiteParHeure > 0 &&
            await _configurations.CompterEnvoyesDerniereHeureAsync(email.EntrepriseId, ct) >= config.LimiteParHeure)
        {
            await r.ReporterAsync(DelaiLimiteHoraire, "Limite horaire d’envoi atteinte.", ct);
            Journaliser($"E-mail {email.Id} reporté : limite horaire atteinte (entreprise {email.EntrepriseId}).");
            return Issue.Reporte;
        }

        MessageEmail message;
        try
        {
            message = _constructeur.Construire(email, config.Logo, config.LogoMime);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await r.MarquerEchecAsync("Message impossible à construire : " + Court(ex.Message), ct);
            Journaliser($"E-mail {email.Id} ({email.TypeEmail}) en échec : message invalide.");
            return Issue.Echec;
        }

        try
        {
            await _expediteur.EnvoyerAsync(config, message, ct);
        }
        catch (ReseauIndisponibleException ex)
        {
            await r.ReporterAsync(DelaiReseau, "Réseau indisponible : " + Court(ex.Message), ct);
            Journaliser($"Réseau indisponible, l'envoi reprendra au prochain cycle : {Court(ex.Message)}");
            return Issue.ReseauCoupe;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            await r.MarquerEchecAsync(Court(ex.Message), ct);
            Journaliser($"E-mail {email.Id} ({email.TypeEmail}) en échec : {ex.GetType().Name} : {Court(ex.Message)}");
            return Issue.Echec;
        }

        await r.MarquerEnvoyeAsync(ct);
        Journaliser($"E-mail {email.Id} ({email.TypeEmail}) envoyé.");
        return Issue.Envoye;
    }

    private void Journaliser(string message) => _journal?.Invoke(message);

    private static string Court(string s) => s.Length <= 500 ? s : s[..500];
}

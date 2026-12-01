// Service d'envoi des e-mails (Membre 5).
//   dotnet run -- generer-cle          affiche une clé de chiffrement à mettre dans PRESSING_CLE_SECRETS
//   dotnet run -- configurer           enregistre la configuration SMTP de l'entreprise (mot de passe chiffré)
//   dotnet run -- test moi@exemple.com envoie un e-mail de test avec cette configuration
//   dotnet run                         lance le service (Ctrl+C pour l'arrêter)
// Variables d'environnement : PRESSING_CONNECTION, PRESSING_CLE_SECRETS, PRESSING_ENTREPRISE (1 par défaut).
using PressingManager.Core.Email;
using PressingManager.Infrastructure.Data;
using PressingManager.Infrastructure.Email;

if (args.Length > 0 && args[0] == "generer-cle")
{
    Console.WriteLine(ProtecteurSecretAesGcm.GenererCleBase64());
    Console.WriteLine("Mettez cette valeur dans la variable d'environnement PRESSING_CLE_SECRETS et gardez-la : sans elle, les mots de passe enregistrés sont perdus.");
    return 0;
}

var cle = Environment.GetEnvironmentVariable("PRESSING_CLE_SECRETS");
if (string.IsNullOrWhiteSpace(cle))
{
    try { cle = CoffreSecretsEmail.ChargerCleBase64(); }
    catch (Exception ex) { Console.Error.WriteLine("Coffre de secrets e-mail illisible : " + ex.Message); return 1; }
}
if (string.IsNullOrWhiteSpace(cle)) { Console.Error.WriteLine("Clé des secrets e-mail absente. Configurez l'e-mail depuis Paramètres ou utilisez la commande generer-cle."); return 1; }

var entrepriseId = long.TryParse(Environment.GetEnvironmentVariable("PRESSING_ENTREPRISE"), out var e) ? e : 1;
void Journal(string m) => Console.WriteLine($"{DateTime.Now:HH:mm:ss}  {m}");

await using var source = BaseDeDonnees.CreerSource();
var protecteur = ProtecteurSecretAesGcm.DepuisBase64(cle);
var configurations = new PostgresConfigurationSmtpRepository(source, protecteur);
var service = new ServiceEnvoiEmails(
    new PostgresFileEmailRepository(source), configurations, new ExpediteurMailKit(), new GenerateurQrCode(), Journal,
    generateurDocuments: new GenerateurDocumentEmail());

try
{
    if (args.Length > 0 && args[0] == "configurer")
    {
        string Lire(string question, string? defaut = null)
        {
            Console.Write(defaut is null ? $"{question} : " : $"{question} [{defaut}] : ");
            var s = Console.ReadLine();
            return string.IsNullOrWhiteSpace(s) ? defaut ?? "" : s.Trim();
        }
        var hote = Lire("Serveur SMTP", "smtp.gmail.com");
        var port = int.Parse(Lire("Port", "587"));
        var securite = Lire("Sécurité (StartTls ou SslTls)", port == 465 ? "SslTls" : "StartTls");
        var identifiant = Lire("Identifiant (adresse Gmail complète)");
        Console.Write("Mot de passe d'application (saisie masquée) : ");
        var mdp = LireMasque();
        var expediteur = Lire("Adresse d'expéditeur", identifiant);
        var nom = Lire("Nom affiché de l'expéditeur", "Pressing");
        var limite = int.Parse(Lire("Limite d'envois par heure", "100"));

        await configurations.EnregistrerAsync(entrepriseId, new ConfigurationSmtp(
            hote, port, securite.Equals("SslTls", StringComparison.OrdinalIgnoreCase) ? SecuriteSmtp.SslTls : SecuriteSmtp.StartTls,
            identifiant, mdp, expediteur, nom, null, limite));
        Console.WriteLine($"Configuration enregistrée pour l'entreprise {entrepriseId}. Testez avec : dotnet run -- test votre@adresse");
        return 0;
    }

    if (args.Length > 1 && args[0] == "test")
    {
        await service.EnvoyerTestAsync(entrepriseId, args[1]);
        Console.WriteLine($"E-mail de test envoyé à {args[1]}.");
        return 0;
    }

    using var arret = new CancellationTokenSource();
    Console.CancelKeyPress += (_, ev) => { ev.Cancel = true; arret.Cancel(); };
    Journal("Service d'envoi démarré (cycle toutes les 30 s). Ctrl+C pour arrêter.");
    await new BoucleEnvoiEmails(service, new PostgresMaintenanceMetier(source), Journal).ExecuterAsync(arret.Token);
    Journal("Service arrêté.");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine("Erreur : " + ex.Message);
    return 1;
}

static string LireMasque()
{
    var sb = new System.Text.StringBuilder();
    ConsoleKeyInfo k;
    while ((k = Console.ReadKey(true)).Key != ConsoleKey.Enter)
    {
        if (k.Key == ConsoleKey.Backspace) { if (sb.Length > 0) sb.Length--; }
        else if (!char.IsControl(k.KeyChar)) sb.Append(k.KeyChar);
    }
    Console.WriteLine();
    return sb.ToString();
}

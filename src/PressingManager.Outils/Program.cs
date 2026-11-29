using System;
using System.Threading.Tasks;
using Npgsql;
using PressingManager.Core.Security;
using PressingManager.Infrastructure;

namespace PressingManager.Outils;

/// <summary>
/// Outil CLI de démonstration / administration.
///  - creer-admin   [login]  : crée ou réinitialise un compte administrateur plateforme (PBKDF2).
///  - creer-gerant  [login]  : crée un gérant, l'affecte aux agences de SON entreprise, rôle GERANT.
///  - creer-livreur [login]  : crée un livreur (fiche + livreur_agence), rôle LIVREUR, liaison utilisateur.
///  - hacher        &lt;mdp&gt;   : affiche un hash PBKDF2 (sans jamais le stocker en clair).
/// Aucune écriture de schéma ici : uniquement des données de démonstration sur les tables existantes.
/// </summary>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0) return Aide();
        try
        {
            return args[0].ToLowerInvariant() switch
            {
                "creer-admin" => await CreerAdminAsync(args.Length > 1 ? args[1] : "adminclean"),
                "creer-gerant" => await CreerGerantAsync(args.Length > 1 ? args[1] : "gerant1"),
                "creer-livreur" => await CreerLivreurAsync(args.Length > 1 ? args[1] : "livreur1"),
                "hacher" => Hacher(args.Length > 1 ? args[1] : null),
                "-h" or "--help" => Aide(),
                _ => Inconnu(args[0])
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Erreur : {ex.Message}");
            return 2;
        }
    }

    // ------------------------------------------------------------------
    // creer-admin
    // ------------------------------------------------------------------
    private static async Task<int> CreerAdminAsync(string login)
    {
        var mdp = LireMotDePasseMasque("Mot de passe administrateur : ");
        var hash = HacheurMotDePasse.Hacher(mdp);

        await using var conn = FabriqueConnexion.Instance.ObtenirSource().CreateConnection();
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO utilisateur (entreprise_id, nom_utilisateur, mot_de_passe_hash, nom,
                                     est_admin_plateforme, doit_changer_mot_de_passe, actif)
            VALUES (NULL, @login, @hash, @nom, true, true, true)
            ON CONFLICT (nom_utilisateur)
            DO UPDATE SET mot_de_passe_hash = EXCLUDED.mot_de_passe_hash,
                          doit_changer_mot_de_passe = true, actif = true, est_admin_plateforme = true
            RETURNING id
        """;
        cmd.Parameters.AddWithValue("login", login);
        cmd.Parameters.AddWithValue("hash", hash);
        cmd.Parameters.AddWithValue("nom", login);
        var id = (long)(await cmd.ExecuteScalarAsync())!;

        Console.WriteLine($"[OK] Administrateur '{login}' (id={id}) prêt. Changement de mot de passe obligatoire à la 1re connexion.");
        return 0;
    }

    // ------------------------------------------------------------------
    // creer-gerant
    // ------------------------------------------------------------------
    private static async Task<int> CreerGerantAsync(string login)
    {
        var mdp = LireMotDePasseMasque("Mot de passe gérant : ");
        var hash = HacheurMotDePasse.Hacher(mdp);

        await using var conn = FabriqueConnexion.Instance.ObtenirSource().CreateConnection();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        var uid = await CreerUtilisateurAsync(conn, tx, login, hash, "GERANT");

        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO utilisateur_agence (utilisateur_id, agence_id)
                SELECT @uid, a.id FROM agence a
                JOIN utilisateur u ON u.id = @uid AND u.entreprise_id = a.entreprise_id
                WHERE a.actif
                ON CONFLICT DO NOTHING
            """;
            cmd.Parameters.AddWithValue("uid", uid);
            await cmd.ExecuteNonQueryAsync();
        }

        await AttribuerRoleAsync(conn, tx, uid, "GERANT");
        await tx.CommitAsync();
        Console.WriteLine($"[OK] Gérant '{login}' (id={uid}) prêt : rôle GERANT, agences de son entreprise.");
        return 0;
    }

    // ------------------------------------------------------------------
    // creer-livreur  (colonnes réelles de livreur : entreprise_id, nom, email NOT NULL, telephone,
    //                 moyen_transport, actif, utilisateur_id ; PAS de prenom)
    // ------------------------------------------------------------------
    private static async Task<int> CreerLivreurAsync(string login)
    {
        var mdp = LireMotDePasseMasque("Mot de passe livreur : ");
        var hash = HacheurMotDePasse.Hacher(mdp);

        await using var conn = FabriqueConnexion.Instance.ObtenirSource().CreateConnection();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        var uid = await CreerUtilisateurAsync(conn, tx, login, hash, "LIVREUR");

        // 2) Fiche livreur — colonnes réelles confirmées par \d. Idempotent.
        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO livreur (entreprise_id, nom, email, telephone, moyen_transport, actif, utilisateur_id)
                SELECT u.entreprise_id,
                       COALESCE(NULLIF(btrim(u.nom_complet), ''), u.nom_utilisateur),
                       lower(u.nom_utilisateur) || '@livreur.local',
                       '+237600000000', 'MOTO', true, u.id
                FROM utilisateur u
                WHERE u.id = @uid
                  AND NOT EXISTS (SELECT 1 FROM livreur l WHERE l.utilisateur_id = u.id)
            """;
            cmd.Parameters.AddWithValue("uid", uid);
            await cmd.ExecuteNonQueryAsync();
        }

        // 3) Affectation aux agences de SON entreprise (RG-57). Idempotent.
        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO livreur_agence (livreur_id, agence_id)
                SELECT l.id, a.id
                FROM livreur l JOIN agence a ON a.entreprise_id = l.entreprise_id
                WHERE l.utilisateur_id = @uid
                ON CONFLICT DO NOTHING
            """;
            cmd.Parameters.AddWithValue("uid", uid);
            await cmd.ExecuteNonQueryAsync();
        }

        await AttribuerRoleAsync(conn, tx, uid, "LIVREUR");

        // 5) Vérification : fiche + au moins une agence.
        long livreurId; long entId; int nbAg;
        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                SELECT l.id, l.entreprise_id,
                       (SELECT count(*) FROM livreur_agence la WHERE la.livreur_id = l.id)
                FROM livreur l WHERE l.utilisateur_id = @uid
            """;
            cmd.Parameters.AddWithValue("uid", uid);
            await using var r = await cmd.ExecuteReaderAsync();
            if (!await r.ReadAsync())
                throw new InvalidOperationException("La fiche livreur n'a pas été créée.");
            livreurId = r.GetInt64(0);
            entId = r.GetInt64(1);
            nbAg = r.GetInt32(2);
        }

        await tx.CommitAsync();
        Console.WriteLine($"[OK] Livreur '{login}' (utilisateur id={uid}, livreur id={livreurId}, entreprise={entId}) " +
                          $"affecté à {nbAg} agence(s).");
        return 0;
    }

    // ------------------------------------------------------------------
    // hacher
    // ------------------------------------------------------------------
    private static int Hacher(string? mdp)
    {
        if (string.IsNullOrEmpty(mdp))
        {
            Console.Error.WriteLine("Usage : hacher <mot_de_passe>");
            return 1;
        }
        Console.WriteLine(HacheurMotDePasse.Hacher(mdp));
        return 0;
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------
    private static async Task<long> CreerUtilisateurAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, string login, string hash, string nomTechnique)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO utilisateur (entreprise_id, nom_utilisateur, mot_de_passe_hash, nom,
                                     est_admin_plateforme, doit_changer_mot_de_passe, actif)
            VALUES ((SELECT id FROM entreprise ORDER BY id LIMIT 1),
                    @login, @hash, @nom, false, true, true)
            ON CONFLICT (nom_utilisateur)
            DO UPDATE SET mot_de_passe_hash = EXCLUDED.mot_de_passe_hash,
                          doit_changer_mot_de_passe = true, actif = true
            RETURNING id
        """;
        cmd.Parameters.AddWithValue("login", login);
        cmd.Parameters.AddWithValue("hash", hash);
        cmd.Parameters.AddWithValue("nom", nomTechnique);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private static async Task AttribuerRoleAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long uid, string roleCode)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO utilisateur_role (utilisateur_id, role_id)
            SELECT @uid, r.id
            FROM role r
            JOIN utilisateur u ON u.id = @uid
            WHERE r.code = @code
              AND (r.entreprise_id IS NULL OR r.entreprise_id = u.entreprise_id)
              AND NOT EXISTS (SELECT 1 FROM utilisateur_role ur
                              WHERE ur.utilisateur_id = @uid AND ur.role_id = r.id)
        """;
        cmd.Parameters.AddWithValue("uid", uid);
        cmd.Parameters.AddWithValue("code", roleCode);
        var n = await cmd.ExecuteNonQueryAsync();
        if (n == 0)
            Console.WriteLine($"[info] Rôle {roleCode} déjà attribué (ou introuvable en base).");
    }

    private static string LireMotDePasseMasque(string invite)
    {
        Console.Write(invite);
        var sb = new System.Text.StringBuilder();
        ConsoleKeyInfo k;
        while ((k = Console.ReadKey(intercept: true)).Key != ConsoleKey.Enter)
        {
            if (k.Key == ConsoleKey.Backspace && sb.Length > 0) { sb.Length--; Console.Write("\b \b"); }
            else if (!char.IsControl(k.KeyChar)) { sb.Append(k.KeyChar); Console.Write('*'); }
        }
        Console.WriteLine();
        return sb.ToString();
    }

    // ← CHANGEMENT : retourne int (0) au lieu de void
    private static int Aide()
    {
        Console.WriteLine("Usage :");
        Console.WriteLine("  creer-admin   [login]   (défaut : adminclean)");
        Console.WriteLine("  creer-gerant  [login]   (défaut : gerant1)");
        Console.WriteLine("  creer-livreur [login]   (défaut : livreur1)");
        Console.WriteLine("  hacher <mot_de_passe>");
        return 0;
    }

    private static int Inconnu(string cmd)
    {
        Console.Error.WriteLine($"Commande inconnue : {cmd}");
        Aide();          // ← OK : la valeur de retour int est simplement ignorée
        return 1;
    }
}
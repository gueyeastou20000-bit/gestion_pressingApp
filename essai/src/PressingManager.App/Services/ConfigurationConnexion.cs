using System;
using System.IO;                                  // ← ajout : Path, File, Directory
using System.Runtime.InteropServices;
using System.Security.Cryptography;               // ← ajout : CryptographicException
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using PressingManager.Infrastructure.Data;

namespace PressingManager.App.Services;

public sealed record ParametresConnexion(string Hote, int Port, string Base, string Utilisateur, string MotDePasse);

/// <summary>Configuration locale de la connexion PostgreSQL, protégée par DPAPI Windows.</summary>
public static class ConfigurationConnexion
{
    private static readonly string Dossier = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PressingManager");
    private static readonly string Fichier = Path.Combine(Dossier, "connexion.json");

    public static bool Existe => File.Exists(Fichier);

    public static ParametresConnexion? Charger()
    {
        try
        {
            if (!File.Exists(Fichier)) return null;
            var document = JsonSerializer.Deserialize<FormatStockage>(File.ReadAllText(Fichier));
            if (document is null || string.IsNullOrWhiteSpace(document.MotDePasseProtege)) return null;
            var motDePasse = Encoding.UTF8.GetString(Deproteger(Convert.FromBase64String(document.MotDePasseProtege)));
            return new ParametresConnexion(document.Hote, document.Port, document.Base, document.Utilisateur, motDePasse);
        }
        catch
        {
            return null;
        }
    }

    public static void Enregistrer(ParametresConnexion parametres)
    {
        Directory.CreateDirectory(Dossier);
        var format = new FormatStockage(
            parametres.Hote.Trim(), parametres.Port, parametres.Base.Trim(), parametres.Utilisateur.Trim(),
            Convert.ToBase64String(Proteger(Encoding.UTF8.GetBytes(parametres.MotDePasse))));
        File.WriteAllText(Fichier, JsonSerializer.Serialize(format, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static string ConstruireChaine(ParametresConnexion p) => new NpgsqlConnectionStringBuilder
    {
        Host = p.Hote.Trim(),
        Port = p.Port,
        Database = p.Base.Trim(),
        Username = p.Utilisateur.Trim(),
        Password = p.MotDePasse,
        ApplicationName = "PressingManager"
    }.ConnectionString;

    public static async Task TesterAsync(ParametresConnexion parametres, CancellationToken ct = default)
    {
        var chaine = ConstruireChaine(parametres);
        await using var source = BaseDeDonnees.CreerSource(chaine);
        await using var connexion = await source.OpenConnectionAsync(ct);
        await using var commande = new NpgsqlCommand("SELECT 1", connexion);
        await commande.ExecuteScalarAsync(ct);
    }

    public static void Activer(ParametresConnexion parametres) =>
        Environment.SetEnvironmentVariable(BaseDeDonnees.VariableConnexion, ConstruireChaine(parametres));

    private sealed record FormatStockage(string Hote, int Port, string Base, string Utilisateur, string MotDePasseProtege);

    private static byte[] Proteger(byte[] donnees) => Dpapi.Protect(donnees);
    private static byte[] Deproteger(byte[] donnees) => Dpapi.Unprotect(donnees);

    // ------------------------------------------------------------------------------------
    // DPAPI Windows : CryptProtectData / CryptUnprotectData n'ont pas la même signature
    // (le 2e paramètre est String pour Protect, IntPtr pour Unprotect). Deux délégués distincts.
    // ------------------------------------------------------------------------------------
    private static class Dpapi
    {
        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptProtectData(
            ref Blob dataIn, string? description, IntPtr entropy, IntPtr reserved,
            IntPtr prompt, int flags, ref Blob dataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptUnprotectData(
            ref Blob dataIn, IntPtr description, IntPtr entropy, IntPtr reserved,
            IntPtr prompt, int flags, ref Blob dataOut);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr LocalFree(IntPtr handle);

        [StructLayout(LayoutKind.Sequential)]
        private struct Blob { public int Length; public IntPtr Data; }

        public static byte[] Protect(byte[] value)
        {
            var input = new Blob { Length = value.Length, Data = Marshal.AllocHGlobal(value.Length) };
            var output = new Blob();
            try
            {
                Marshal.Copy(value, 0, input.Data, value.Length);
                if (!CryptProtectData(ref input, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref output))
                    throw new CryptographicException(Marshal.GetLastWin32Error());
                return Copier(output);
            }
            finally
            {
                if (input.Data != IntPtr.Zero) Marshal.FreeHGlobal(input.Data);
                if (output.Data != IntPtr.Zero) LocalFree(output.Data);
            }
        }

        public static byte[] Unprotect(byte[] value)
        {
            var input = new Blob { Length = value.Length, Data = Marshal.AllocHGlobal(value.Length) };
            var output = new Blob();
            try
            {
                Marshal.Copy(value, 0, input.Data, value.Length);
                if (!CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref output))
                    throw new CryptographicException(Marshal.GetLastWin32Error());
                return Copier(output);
            }
            finally
            {
                if (input.Data != IntPtr.Zero) Marshal.FreeHGlobal(input.Data);
                if (output.Data != IntPtr.Zero) LocalFree(output.Data);
            }
        }

        private static byte[] Copier(Blob output)
        {
            var result = new byte[output.Length];
            Marshal.Copy(output.Data, result, 0, output.Length);
            return result;
        }
    }
}
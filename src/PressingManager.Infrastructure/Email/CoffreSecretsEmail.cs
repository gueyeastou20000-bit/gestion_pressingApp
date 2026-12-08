using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace PressingManager.Infrastructure.Email;

/// <summary>Conserve la clé SMTP chiffrée par DPAPI pour le compte Windows qui lance l'application et le worker.</summary>
public static class CoffreSecretsEmail
{
    private static readonly string Chemin = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PressingManager", "email-secrets.env.dpapi");

    public static string ObtenirOuCreerCleBase64()
    {
        if (File.Exists(Chemin)) return Convert.ToBase64String(Deproteger(File.ReadAllBytes(Chemin)));
        var cle = RandomNumberGenerator.GetBytes(32);
        EnregistrerCleBase64(Convert.ToBase64String(cle));
        return Convert.ToBase64String(cle);
    }

    public static void EnregistrerCleBase64(string cleBase64)
    {
        var cle = Convert.FromBase64String(cleBase64.Trim());
        if (cle.Length != 32) throw new ArgumentException("La clé SMTP doit faire 32 octets.", nameof(cleBase64));
        Directory.CreateDirectory(Path.GetDirectoryName(Chemin)!);
        File.WriteAllBytes(Chemin, Proteger(cle));
    }

    public static string? ChargerCleBase64()
    {
        if (!File.Exists(Chemin)) return null;
        return Convert.ToBase64String(Deproteger(File.ReadAllBytes(Chemin)));
    }

    private static byte[] Proteger(byte[] donnees) => Transformer(donnees, proteger: true);
    private static byte[] Deproteger(byte[] donnees) => Transformer(donnees, proteger: false);

    private static byte[] Transformer(byte[] donnees, bool proteger)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Le coffre e-mail DPAPI est disponible sous Windows.");
        var entree = new Blob { Taille = donnees.Length, Donnees = Marshal.AllocHGlobal(donnees.Length) };
        var sortie = new Blob();
        try
        {
            Marshal.Copy(donnees, 0, entree.Donnees, donnees.Length);
            var ok = proteger
                ? CryptProtectData(ref entree, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref sortie)
                : CryptUnprotectData(ref entree, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref sortie);
            if (!ok) throw new CryptographicException($"Impossible de lire le coffre e-mail Windows (code {Marshal.GetLastWin32Error()}).");
            var resultat = new byte[sortie.Taille];
            Marshal.Copy(sortie.Donnees, resultat, 0, sortie.Taille);
            return resultat;
        }
        finally
        {
            if (entree.Donnees != IntPtr.Zero) Marshal.FreeHGlobal(entree.Donnees);
            if (sortie.Donnees != IntPtr.Zero) LocalFree(sortie.Donnees);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public int Taille; public IntPtr Donnees; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref Blob input, string? description, IntPtr entropy, IntPtr reserved,
        IntPtr prompt, int flags, ref Blob output);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved,
        IntPtr prompt, int flags, ref Blob output);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr handle);
}

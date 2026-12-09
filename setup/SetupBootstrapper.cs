using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

internal static class SetupBootstrapper
{
    [STAThread]
    private static void Main()
    {
        string staging = Path.Combine(Path.GetTempPath(), "KingPressingSetup_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(staging);
            ExtractResource("payload.zip", Path.Combine(staging, "payload.zip"));
            ExtractResource("Install.ps1", Path.Combine(staging, "Install.ps1"));
            ExtractResource("Uninstall.ps1", Path.Combine(staging, "Uninstall.ps1"));

            string script = Path.Combine(staging, "Install.ps1");
            ProcessStartInfo start = new ProcessStartInfo();
            start.FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
            if (!File.Exists(start.FileName)) start.FileName = "powershell.exe";
            start.Arguments = "-NoLogo -NoProfile -ExecutionPolicy Bypass -File \"" + script + "\"";
            start.UseShellExecute = false;
            start.CreateNoWindow = false;

            using (Process process = Process.Start(start))
            {
                process.WaitForExit();
                Environment.ExitCode = process.ExitCode;
            }
        }
        catch (Exception exception)
        {
            MessageBox.Show("Le programme d'installation n'a pas pu demarrer.\r\n\r\n" + exception.Message,
                "KING PRESSING Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Environment.ExitCode = 1;
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
            }
            catch { }
        }
    }

    private static void ExtractResource(string resourceName, string destination)
    {
        using (Stream input = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
        {
            if (input == null) throw new InvalidOperationException("Ressource integree absente : " + resourceName);
            using (FileStream output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write))
            {
                input.CopyTo(output);
            }
        }
    }
}

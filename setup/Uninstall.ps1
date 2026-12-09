Add-Type -AssemblyName System.Windows.Forms
$caption = 'KING PRESSING - Desinstallation'
$answer = [System.Windows.Forms.MessageBox]::Show(
    'Voulez-vous desinstaller KING PRESSING de ce profil Windows ?',
    $caption,
    [System.Windows.Forms.MessageBoxButtons]::YesNo,
    [System.Windows.Forms.MessageBoxIcon]::Question)
if ($answer -ne [System.Windows.Forms.DialogResult]::Yes) { exit 0 }

if (Get-Process -Name 'PressingManager.App' -ErrorAction SilentlyContinue) {
    [void][System.Windows.Forms.MessageBox]::Show('Fermez KING PRESSING puis relancez la desinstallation.', $caption, [System.Windows.Forms.MessageBoxButtons]::OK, [System.Windows.Forms.MessageBoxIcon]::Information)
    exit 1
}

$installPath = $PSScriptRoot
$startMenu = Join-Path ([Environment]::GetFolderPath('Programs')) 'KING PRESSING'
$desktopShortcut = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'KING PRESSING.lnk'
Remove-Item -LiteralPath $desktopShortcut -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $startMenu -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\KingPressingDemo' -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $installPath -Recurse -Force -ErrorAction SilentlyContinue
[void][System.Windows.Forms.MessageBox]::Show('KING PRESSING a ete desinstalle.', $caption, [System.Windows.Forms.MessageBoxButtons]::OK, [System.Windows.Forms.MessageBoxIcon]::Information)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms

$caption = 'KING PRESSING - Installation'
$dotnet = Get-Command 'dotnet.exe' -ErrorAction SilentlyContinue
$runtimes = @()
if ($dotnet) { $runtimes = @(& $dotnet.Source --list-runtimes 2>$null) }
if (-not ($runtimes | Where-Object { $_ -match '^Microsoft\.WindowsDesktop\.App\s+10\.' })) {
    [void][System.Windows.Forms.MessageBox]::Show(
        'Le runtime Microsoft Windows Desktop .NET 10 x64 est requis. Installez-le, puis relancez Setup.exe. PostgreSQL 17 et la base de demonstration se configurent separement.',
        $caption,
        [System.Windows.Forms.MessageBoxButtons]::OK,
        [System.Windows.Forms.MessageBoxIcon]::Warning)
    exit 2
}

$archive = Join-Path $PSScriptRoot 'payload.zip'
if (-not (Test-Path $archive)) { throw "Archive de l'application introuvable : $archive" }
if (Get-Process -Name 'PressingManager.App' -ErrorAction SilentlyContinue) {
    [void][System.Windows.Forms.MessageBox]::Show(
        'Fermez KING PRESSING avant de lancer ou relancer l installation.',
        $caption,
        [System.Windows.Forms.MessageBoxButtons]::OK,
        [System.Windows.Forms.MessageBoxIcon]::Information)
    exit 3
}

$installPath = Join-Path $env:LOCALAPPDATA 'Programs\KING PRESSING'
$extractPath = Join-Path $env:TEMP ('KingPressing-' + [guid]::NewGuid().ToString('N'))
try {
    New-Item -ItemType Directory -Force -Path $extractPath, $installPath | Out-Null
    Expand-Archive -LiteralPath $archive -DestinationPath $extractPath -Force
    $application = Join-Path $extractPath 'PressingManager.App.exe'
    if (-not (Test-Path $application)) { throw 'PressingManager.App.exe est absent de l archive.' }
    Copy-Item -Path (Join-Path $extractPath '*') -Destination $installPath -Recurse -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Uninstall.ps1') -Destination (Join-Path $installPath 'Uninstall.ps1') -Force

    $shell = New-Object -ComObject WScript.Shell
    $startMenu = Join-Path ([Environment]::GetFolderPath('Programs')) 'KING PRESSING'
    New-Item -ItemType Directory -Force -Path $startMenu | Out-Null
    $shortcutPaths = @(
        (Join-Path $startMenu 'KING PRESSING.lnk'),
        (Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'KING PRESSING.lnk')
    )
    foreach ($shortcutPath in $shortcutPaths) {
        $shortcut = $shell.CreateShortcut($shortcutPath)
        $shortcut.TargetPath = Join-Path $installPath 'PressingManager.App.exe'
        $shortcut.WorkingDirectory = $installPath
        $shortcut.IconLocation = Join-Path $installPath 'PressingManager.App.exe'
        $shortcut.Save()
    }

    $uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\KingPressingDemo'
    New-Item -Path $uninstallKey -Force | Out-Null
    $uninstallCommand = '"{0}" -NoProfile -ExecutionPolicy Bypass -File "{1}"' -f (Join-Path $PSHOME 'powershell.exe'), (Join-Path $installPath 'Uninstall.ps1')
    Set-ItemProperty -Path $uninstallKey -Name 'DisplayName' -Value 'KING PRESSING'
    Set-ItemProperty -Path $uninstallKey -Name 'DisplayVersion' -Value '1.0.0'
    Set-ItemProperty -Path $uninstallKey -Name 'Publisher' -Value 'KING PRESSING'
    Set-ItemProperty -Path $uninstallKey -Name 'InstallLocation' -Value $installPath
    Set-ItemProperty -Path $uninstallKey -Name 'DisplayIcon' -Value (Join-Path $installPath 'PressingManager.App.exe')
    Set-ItemProperty -Path $uninstallKey -Name 'UninstallString' -Value $uninstallCommand
    Set-ItemProperty -Path $uninstallKey -Name 'NoModify' -Type DWord -Value 1
    Set-ItemProperty -Path $uninstallKey -Name 'NoRepair' -Type DWord -Value 1

    [void][System.Windows.Forms.MessageBox]::Show(
        'Installation terminee. Le raccourci KING PRESSING est disponible dans le menu Demarrer et sur le bureau. PostgreSQL 17 et la mise a jour SQL de la base restent a installer separement.',
        $caption,
        [System.Windows.Forms.MessageBoxButtons]::OK,
        [System.Windows.Forms.MessageBoxIcon]::Information)
}
catch {
    [void][System.Windows.Forms.MessageBox]::Show($_.Exception.Message, $caption, [System.Windows.Forms.MessageBoxButtons]::OK, [System.Windows.Forms.MessageBoxIcon]::Error)
    exit 1
}
finally {
    if (Test-Path $extractPath) { Remove-Item -LiteralPath $extractPath -Recurse -Force -ErrorAction SilentlyContinue }
}

<#
    Pressing Manager : met en place la sauvegarde automatique sur le SERVEUR (une seule fois).
    À lancer dans une fenêtre PowerShell ouverte en tant qu'administrateur :
        powershell -ExecutionPolicy Bypass -File installer_sauvegarde.ps1 -DossierCopie "E:\SauvegardesPressing"

    Ce que fait le script :
      1. donne un mot de passe au compte PostgreSQL pressing_sauvegarde (lecture seule) ;
      2. écrit ce mot de passe dans C:\ProgramData\PressingManager\pgpass.conf, lisible seulement par
         SYSTEM et les administrateurs ;
      3. génère la clé de chiffrement des copies externes (à recopier en lieu sûr !) ;
      4. écrit la configuration et crée deux tâches planifiées :
           - « Pressing Manager - Sauvegarde nocturne » chaque nuit à l'heure choisie ;
           - « Pressing Manager - Sauvegardes demandées » toutes les 15 minutes (bouton de l'application).
#>
param(
    [string]$Heure = "02:00",
    [string]$Dossier = "C:\PressingManager\Sauvegardes",
    [string]$DossierCopie = "",
    [string]$Hote = "localhost",
    [int]$Port = 5432
)

$ErrorActionPreference = "Stop"

$estAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $estAdmin) { throw "Ouvrez PowerShell en tant qu'administrateur." }

$dossierProgramme = "C:\ProgramData\PressingManager"
$dossierScripts = Split-Path -Parent $MyInvocation.MyCommand.Path
New-Item -ItemType Directory -Force -Path $dossierProgramme, $Dossier | Out-Null

# Dossier protégé : SYSTEM et Administrateurs uniquement
& icacls $dossierProgramme /inheritance:r /grant:r "*S-1-5-18:(OI)(CI)F" "*S-1-5-32-544:(OI)(CI)F" | Out-Null

$psql = (Get-Command psql -ErrorAction SilentlyContinue).Source
if (-not $psql) {
    foreach ($v in 17, 16, 15) {
        $c = "C:\Program Files\PostgreSQL\$v\bin\psql.exe"
        if (Test-Path $c) { $psql = $c; break }
    }
}
if (-not $psql) { throw "psql introuvable." }

# 1. Mot de passe du compte de sauvegarde (généré, jamais affiché)
$octets = New-Object byte[] 24
[System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($octets)
$motDePasse = [Convert]::ToBase64String($octets).Replace("+", "A").Replace("/", "B").Replace("=", "")

$secure = Read-Host "Mot de passe de l'utilisateur postgres" -AsSecureString
$env:PGPASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringAuto(
    [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure))
try {
    & $psql -h $Hote -p $Port -U postgres -d pressing -v ON_ERROR_STOP=1 -q -c "ALTER ROLE pressing_sauvegarde PASSWORD '$motDePasse';"
    if ($LASTEXITCODE -ne 0) { throw "Impossible de modifier le compte pressing_sauvegarde (la migration 001 est-elle appliquée ?)." }
} finally { Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue }

# 2. Fichier pgpass (format hôte:port:base:utilisateur:mot de passe)
$pgpass = Join-Path $dossierProgramme "pgpass.conf"
Set-Content -Path $pgpass -Value "${Hote}:${Port}:pressing:pressing_sauvegarde:$motDePasse" -Encoding ASCII

# 3. Clé de chiffrement (64 octets aléatoires), créée une seule fois
$fichierCle = Join-Path $dossierProgramme "cle_sauvegarde.key"
if (-not (Test-Path $fichierCle)) {
    $cle = New-Object byte[] 64
    [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($cle)
    Set-Content -Path $fichierCle -Value ([Convert]::ToBase64String($cle)) -Encoding ASCII
    Write-Host ""
    Write-Host "IMPORTANT : une clé de chiffrement a été créée : $fichierCle" -ForegroundColor Yellow
    Write-Host "Recopiez ce fichier sur une clé USB rangée en lieu sûr, HORS du serveur." -ForegroundColor Yellow
    Write-Host "Sans elle, les copies externes ne pourront pas être restaurées si le serveur est perdu." -ForegroundColor Yellow
    Write-Host ""
}

# 4. Configuration lue par sauvegarder.ps1
$config = Join-Path $dossierProgramme "sauvegarde.config.psd1"
@"
@{
    Hote            = '$Hote'
    Port            = $Port
    Base            = 'pressing'
    Utilisateur     = 'pressing_sauvegarde'
    Dossier         = '$Dossier'
    DossierCopie    = '$DossierCopie'
    FichierCle      = '$fichierCle'
    FichierPgpass   = '$pgpass'
    GarderQuotidien = 7
    GarderHebdo     = 4
    GarderMensuel   = 12
}
"@ | Set-Content -Path $config -Encoding UTF8

# 5. Tâches planifiées (compte SYSTEM, sans session ouverte)
$script = Join-Path $dossierScripts "sauvegarder.ps1"
$principal = New-ScheduledTaskPrincipal -UserId "SYSTEM" -LogonType ServiceAccount -RunLevel Highest
$reglages = New-ScheduledTaskSettingsSet -StartWhenAvailable -ExecutionTimeLimit (New-TimeSpan -Hours 2) -MultipleInstances IgnoreNew

$actionNuit = New-ScheduledTaskAction -Execute "powershell.exe" `
    -Argument "-NoProfile -ExecutionPolicy Bypass -File `"$script`" -Configuration `"$config`""
$declencheurNuit = New-ScheduledTaskTrigger -Daily -At $Heure
Register-ScheduledTask -TaskName "Pressing Manager - Sauvegarde nocturne" -Action $actionNuit -Trigger $declencheurNuit `
    -Principal $principal -Settings $reglages -Force | Out-Null

$actionDemande = New-ScheduledTaskAction -Execute "powershell.exe" `
    -Argument "-NoProfile -ExecutionPolicy Bypass -File `"$script`" -Configuration `"$config`" -SiDemande"
$declencheurDemande = New-ScheduledTaskTrigger -Once -At (Get-Date).Date -RepetitionInterval (New-TimeSpan -Minutes 15) `
    -RepetitionDuration (New-TimeSpan -Days 3650)
Register-ScheduledTask -TaskName "Pressing Manager - Sauvegardes demandées" -Action $actionDemande -Trigger $declencheurDemande `
    -Principal $principal -Settings $reglages -Force | Out-Null

Write-Host "Sauvegarde automatique installée : chaque jour à $Heure, dans $Dossier."
if (-not $DossierCopie) {
    Write-Host "ATTENTION : aucun second support (-DossierCopie). Le CDC impose une copie hors du disque du serveur." -ForegroundColor Yellow
}
Write-Host "Test immédiat : Start-ScheduledTask -TaskName 'Pressing Manager - Sauvegarde nocturne'"
Write-Host "Journal : $Dossier\journal_sauvegardes.log"

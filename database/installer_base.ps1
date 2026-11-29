<#
    Pressing Manager : (ré)installe la base PostgreSQL « pressing » commune à toutes les branches.

    Usage, depuis la racine du dépôt :
        powershell -ExecutionPolicy Bypass -File database\installer_base.ps1
        powershell -ExecutionPolicy Bypass -File database\installer_base.ps1 -MigrationsSeulement

    Sans option : SUPPRIME la base locale « pressing », la recrée, puis exécute
    00_roles.sql, 01_schema.sql, 02_donnees_reference.sql et toutes les migrations.
    Avec -MigrationsSeulement : n'exécute que les migrations pas encore appliquées
    (vos données locales sont conservées).
#>
param(
    [switch]$MigrationsSeulement,
    [string]$Hote = "localhost",
    [int]$Port = 5432,
    [string]$Base = "pressing"
)

$ErrorActionPreference = "Stop"
$dossier = Split-Path -Parent $MyInvocation.MyCommand.Path

# 1. Trouver psql (PATH, sinon installation standard de PostgreSQL 17, 16 ou 15)
$psql = (Get-Command psql -ErrorAction SilentlyContinue).Source
if (-not $psql) {
    foreach ($v in 17, 16, 15) {
        $chemin = "C:\Program Files\PostgreSQL\$v\bin\psql.exe"
        if (Test-Path $chemin) { $psql = $chemin; break }
    }
}
if (-not $psql) { throw "psql introuvable. Installez PostgreSQL 17 ou ajoutez son dossier bin au PATH." }
Write-Host "psql : $psql"

# 2. Mot de passe du compte postgres (jamais écrit sur le disque)
$secure = Read-Host "Mot de passe de l'utilisateur postgres" -AsSecureString
$env:PGPASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringAuto(
    [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure))
$env:PGCLIENTENCODING = "UTF8"

function Invoke-Psql([string]$baseCible, [string[]]$arguments) {
    & $psql -h $Hote -p $Port -U postgres -d $baseCible -v ON_ERROR_STOP=1 -q @arguments
    if ($LASTEXITCODE -ne 0) { throw "Échec de psql (code $LASTEXITCODE)." }
}

try {
    if (-not $MigrationsSeulement) {
        $ok = Read-Host "La base locale « $Base » va être SUPPRIMÉE puis recréée. Taper OUI pour continuer"
        if ($ok -ne "OUI") { Write-Host "Annulé."; exit 1 }

        Write-Host "Rôles..."
        Invoke-Psql "postgres" @("-f", (Join-Path $dossier "00_roles.sql"))

        Write-Host "Recréation de la base $Base..."
        Invoke-Psql "postgres" @("-c", "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '$Base' AND pid <> pg_backend_pid();")
        Invoke-Psql "postgres" @("-c", "DROP DATABASE IF EXISTS $Base;")
        Invoke-Psql "postgres" @("-c", "CREATE DATABASE $Base ENCODING 'UTF8' TEMPLATE template0;")

        Write-Host "Schéma..."
        Invoke-Psql $Base @("-f", (Join-Path $dossier "01_schema.sql"))
        Write-Host "Données de référence..."
        Invoke-Psql $Base @("-f", (Join-Path $dossier "02_donnees_reference.sql"))
    }

    # 3. Migrations, dans l'ordre de leur numéro, seulement celles qui ne sont pas encore appliquées
    $versionActuelle = [int](& $psql -h $Hote -p $Port -U postgres -d $Base -tA -c "SELECT COALESCE(max(version), 0) FROM schema_version;")
    if ($LASTEXITCODE -ne 0) { throw "Table schema_version introuvable : lancez le script sans -MigrationsSeulement." }

    $migrations = Get-ChildItem (Join-Path $dossier "migrations") -Filter "*.sql" |
        Where-Object { $_.Name -match '^(\d{3})_' } |
        Sort-Object Name
    foreach ($m in $migrations) {
        $num = [int]($m.Name.Substring(0, 3))
        if ($num -le $versionActuelle) { continue }
        Write-Host "Migration $($m.Name)..."
        Invoke-Psql $Base @("-1", "-f", $m.FullName)
        $verif = [int](& $psql -h $Hote -p $Port -U postgres -d $Base -tA -c "SELECT count(*) FROM schema_version WHERE version = $num;")
        if ($verif -ne 1) { throw "La migration $($m.Name) ne s'est pas enregistrée dans schema_version (voir migrations\LISEZ_MOI.md)." }
    }

    $fin = & $psql -h $Hote -p $Port -U postgres -d $Base -tA -c "SELECT max(version) FROM schema_version;"
    Write-Host "Base « $Base » prête. Version du schéma : $fin"
}
finally {
    Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
}

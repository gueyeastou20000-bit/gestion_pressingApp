<#
    Pressing Manager : (ré)installe la base PostgreSQL « pressing » commune à toutes les branches.

    Usage, depuis la racine du dépôt :
        powershell -ExecutionPolicy Bypass -File database\installer_base.ps1
        powershell -ExecutionPolicy Bypass -File database\installer_base.ps1 -MigrationsSeulement
        powershell -ExecutionPolicy Bypass -File database\installer_base.ps1 -MigrationsSeulement -AvecDemo

    Sans option : SUPPRIME la base locale « pressing », la recrée, puis exécute
    00_roles.sql, 01_schema.sql, 02_donnees_reference.sql et toutes les migrations.
    Avec -MigrationsSeulement : n'exécute que les migrations pas encore appliquées
    (vos données locales sont conservées).
    Avec -AvecDemo : ajoute à la fin les données de démonstration (database\demo\donnees_demo.sql) :
    entreprise fictive, 2 agences, comptes demo.* (mot de passe Demo2026!), zones/tarifs de livraison,
    un livreur, prix, clients et commandes.
    Pour une base de DÉVELOPPEMENT seulement.
#>
param(
    [switch]$MigrationsSeulement,
    [switch]$AvecDemo,
    [string]$Hote = "localhost",
    [int]$Port = 5432,
    [string]$Base = "pressing",
    [string]$CheminPsql = ""     # ex. -CheminPsql "D:\PostgreSQL\17\bin\psql.exe"
)

$ErrorActionPreference = "Stop"
$dossier = Split-Path -Parent $MyInvocation.MyCommand.Path

# 1. Trouver psql : chemin donné, PATH, puis toutes les versions installées (la plus récente d'abord)
$psql = $null
if ($CheminPsql) {
    if (-not (Test-Path $CheminPsql)) { throw "Fichier introuvable : $CheminPsql" }
    $psql = $CheminPsql
}
if (-not $psql) { $psql = (Get-Command psql -ErrorAction SilentlyContinue).Source }
if (-not $psql) {
    $racines = @("$env:ProgramFiles\PostgreSQL", "${env:ProgramFiles(x86)}\PostgreSQL", "C:\PostgreSQL", "D:\PostgreSQL",
                 "$env:LOCALAPPDATA\Programs\PostgreSQL")
    $trouves = foreach ($r in $racines) {
        if ($r -and (Test-Path $r)) { Get-ChildItem -Path $r -Filter psql.exe -Recurse -ErrorAction SilentlyContinue }
    }
    # Le psql du dossier bin de PostgreSQL d'abord (pas celui fourni avec pgAdmin), puis la version la plus récente
    $psql = ($trouves | Sort-Object @{ Expression = { $_.FullName -like '*\bin\psql.exe' }; Descending = $true },
                                    @{ Expression = { $_.FullName }; Descending = $true } | Select-Object -First 1).FullName
}
if (-not $psql) {
    throw ("psql introuvable : PostgreSQL ne semble pas installé sur ce PC.`n" +
           "Installez-le (https://www.postgresql.org/download/windows/, version 17), ou indiquez le chemin :`n" +
           "  powershell -ExecutionPolicy Bypass -File database\installer_base.ps1 -CheminPsql ""<dossier>\bin\psql.exe""")
}
Write-Host "psql : $psql"

# 2. Mot de passe du compte postgres : demandé UNE fois, vérifié, puis transmis à psql sans nouvelle question
$env:PGCLIENTENCODING = "UTF8"
$connexionOk = $false
for ($essai = 1; $essai -le 3 -and -not $connexionOk; $essai++) {
    $secure = Read-Host "Mot de passe de l'utilisateur postgres" -AsSecureString
    $env:PGPASSWORD = (New-Object System.Net.NetworkCredential("", $secure)).Password
    & $psql -h $Hote -p $Port -U postgres -d postgres -w -tA -c "SELECT 1" 2>$null | Out-Null
    if ($LASTEXITCODE -eq 0) { $connexionOk = $true }
    else { Write-Host "Mot de passe refusé par PostgreSQL (ou serveur arrêté). Essai $essai sur 3." -ForegroundColor Yellow }
}
if (-not $connexionOk) {
    Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
    throw "Connexion impossible. Vérifiez le mot de passe de postgres et que le service PostgreSQL est démarré (services.msc)."
}

# -w : psql ne redemande jamais le mot de passe
function Invoke-Psql([string]$baseCible, [string[]]$arguments) {
    & $psql -h $Hote -p $Port -U postgres -d $baseCible -w -v ON_ERROR_STOP=1 -q @arguments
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
    $versionActuelle = [int](& $psql -h $Hote -p $Port -U postgres -d $Base -w -tA -c "SELECT COALESCE(max(version), 0) FROM schema_version;")
    if ($LASTEXITCODE -ne 0) { throw "Table schema_version introuvable : lancez le script sans -MigrationsSeulement." }

    $migrations = Get-ChildItem (Join-Path $dossier "migrations") -Filter "*.sql" |
        Where-Object { $_.Name -match '^(\d{3})_' } |
        Sort-Object Name
    foreach ($m in $migrations) {
        $num = [int]($m.Name.Substring(0, 3))
        if ($num -le $versionActuelle) { continue }
        Write-Host "Migration $($m.Name)..."
        Invoke-Psql $Base @("-1", "-f", $m.FullName)
        $verif = [int](& $psql -h $Hote -p $Port -U postgres -d $Base -w -tA -c "SELECT count(*) FROM schema_version WHERE version = $num;")
        if ($verif -ne 1) { throw "La migration $($m.Name) ne s'est pas enregistrée dans schema_version (voir migrations\LISEZ_MOI.md)." }
    }

    $fin = & $psql -h $Hote -p $Port -U postgres -d $Base -w -tA -c "SELECT max(version) FROM schema_version;"
    Write-Host "Base « $Base » prête. Version du schéma : $fin"

	if ($AvecDemo) {
	    Write-Host "Donnees de demonstration..."
	    $fichierDemo = Join-Path $dossier "demo\donnees_demo.sql"
	    if (-not (Test-Path $fichierDemo)) { throw "Fichier demo introuvable : $fichierDemo" }
	    Invoke-Psql $Base @("-1", "-f", $fichierDemo)

	    $requeteComptesDemo = "SELECT count(*) FROM utilisateur WHERE nom_utilisateur IN ('demo.admin', 'demo.proprio', 'demo.gerant', 'demo.recep', 'demo.atelier', 'demo.caisse', 'demo.livreur') AND actif;"
	    $nbComptesDemo = [int](& $psql -h $Hote -p $Port -U postgres -d $Base -w -tA -c $requeteComptesDemo)
	    if ($LASTEXITCODE -ne 0 -or $nbComptesDemo -ne 7) {
	        throw "Les donnees demo ont ete chargees mais les sept comptes attendus sont absents (trouves : $nbComptesDemo)."
	    }
	    Write-Host "Comptes demo installes : demo.admin, demo.proprio, demo.gerant, demo.recep, demo.atelier, demo.caisse, demo.livreur. Mot de passe : Demo2026!" -ForegroundColor Green
	}
}
finally {
    Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
}

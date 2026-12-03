[CmdletBinding()]
param(
    [string]$Hote = "localhost",
    [int]$Port = 5432,
    [string]$Base = "pressing",
    [string]$Utilisateur = "postgres",
    [string]$CheminPsql = ""
)

$ErrorActionPreference = "Stop"
$dossierProjet = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$fichierDemo = Join-Path $PSScriptRoot "donnees_demo.sql"

if (-not (Test-Path $fichierDemo)) {
    throw "Fichier de demonstration introuvable : $fichierDemo"
}

$psql = $CheminPsql
if ([string]::IsNullOrWhiteSpace($psql)) {
    $commande = Get-Command psql -ErrorAction SilentlyContinue
    if ($commande) {
        $psql = $commande.Source
    }
}
if ([string]::IsNullOrWhiteSpace($psql)) {
    $candidats = @(
        "$env:ProgramFiles\PostgreSQL\17\bin\psql.exe",
        "$env:ProgramFiles\PostgreSQL\16\bin\psql.exe",
        "C:\PostgreSQL\17\bin\psql.exe"
    )
    $psql = $candidats | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if ([string]::IsNullOrWhiteSpace($psql) -or -not (Test-Path $psql)) {
    throw "psql.exe est introuvable. Relancez avec -CheminPsql '<dossier>\bin\psql.exe'."
}

Write-Host "Base cible : $Base sur $Hote`:$Port"
Write-Host "Le fichier demo sera execute dans une transaction."
Write-Host "Ne lancez ce script que sur une base de developpement."
$confirmation = Read-Host "Tapez DEMO pour continuer"
if ($confirmation -ne "DEMO") {
    Write-Host "Annule."
    exit 1
}

$motDePasse = Read-Host "Mot de passe PostgreSQL de $Utilisateur" -AsSecureString
$bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($motDePasse)
try {
    $env:PGPASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)
    & $psql -h $Hote -p $Port -U $Utilisateur -d $Base -v ON_ERROR_STOP=1 -1 -f $fichierDemo
    if ($LASTEXITCODE -ne 0) {
        throw "Le chargement des donnees demo a echoue (code $LASTEXITCODE)."
    }

    $requete = "SELECT count(*) FROM utilisateur WHERE nom_utilisateur IN ('demo.admin','demo.proprio','demo.gerant','demo.recep','demo.atelier','demo.caisse') AND actif;"
    $nombre = (& $psql -h $Hote -p $Port -U $Utilisateur -d $Base -w -tA -c $requete).Trim()
    if ($LASTEXITCODE -ne 0 -or $nombre -ne "6") {
        throw "Verification echouee : six comptes demo attendus, comptes actifs trouves : $nombre."
    }
    Write-Host "Donnees demo chargees avec succes. Six comptes actifs sont presents." -ForegroundColor Green
    Write-Host "Comptes : demo.admin, demo.proprio, demo.gerant, demo.recep, demo.atelier, demo.caisse"
    Write-Host "Mot de passe de demonstration : Demo2026!"
}
finally {
    if ($bstr -ne [IntPtr]::Zero) {
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
    }
    Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
}

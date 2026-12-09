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
$fichierLivraison = Join-Path $PSScriptRoot "ajouter_livraisons_demo.sql"

if (-not (Test-Path $fichierDemo)) {
    throw "Fichier de demonstration introuvable : $fichierDemo"
}
if (-not (Test-Path $fichierLivraison)) {
    throw "Fichier d'extension livraison introuvable : $fichierLivraison"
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
    $requeteEtat = "SELECT CASE WHEN EXISTS (SELECT 1 FROM utilisateur WHERE nom_utilisateur IN ('demo.admin','demo.proprio','demo.gerant','demo.recep','demo.atelier','demo.caisse','demo.livreur')) THEN 'DEMO_EXISTE' ELSE 'DEMO_ABSENTE' END;"
    $etatDemo = (& $psql -h $Hote -p $Port -U $Utilisateur -d $Base -w -tA -c $requeteEtat).Trim()
    if ($LASTEXITCODE -ne 0) {
        throw "Impossible de vérifier l'état des données démo."
    }

    if ($etatDemo -eq "DEMO_EXISTE") {
        Write-Host "Données démo déjà présentes : ajout des zones, tarifs et du livreur manquants..."
        & $psql -h $Hote -p $Port -U $Utilisateur -d $Base -v ON_ERROR_STOP=1 -1 -f $fichierLivraison
    }
    else {
        & $psql -h $Hote -p $Port -U $Utilisateur -d $Base -v ON_ERROR_STOP=1 -1 -f $fichierDemo
    }
    if ($LASTEXITCODE -ne 0) {
        throw "Le chargement ou la mise à jour des donnees demo a echoue (code $LASTEXITCODE)."
    }

	    $requete = "SELECT count(*) FROM utilisateur WHERE nom_utilisateur IN ('demo.admin','demo.proprio','demo.gerant','demo.recep','demo.atelier','demo.caisse','demo.livreur') AND actif;"
	    $nombre = (& $psql -h $Hote -p $Port -U $Utilisateur -d $Base -w -tA -c $requete).Trim()
	    if ($LASTEXITCODE -ne 0 -or $nombre -ne "7") {
	        throw "Verification echouee : sept comptes demo attendus, comptes actifs trouves : $nombre."
	    }
	    Write-Host "Donnees demo chargees avec succes. Sept comptes actifs sont presents." -ForegroundColor Green
	    Write-Host "Comptes : demo.admin, demo.proprio, demo.gerant, demo.recep, demo.atelier, demo.caisse, demo.livreur"
    Write-Host "Mot de passe de demonstration : Demo2026!"
}
finally {
    if ($bstr -ne [IntPtr]::Zero) {
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
    }
    Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
}

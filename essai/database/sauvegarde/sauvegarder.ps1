<#
    Pressing Manager : sauvegarde de la base « pressing » (CDC §5.3).

    Lancé chaque nuit par la tâche planifiée (voir installer_sauvegarde.ps1), ou à la main :
        powershell -ExecutionPolicy Bypass -File sauvegarder.ps1
        powershell -ExecutionPolicy Bypass -File sauvegarder.ps1 -SiDemande   (sauvegarde manuelle demandée depuis l'application)

    Étapes : pg_dump au format personnalisé -> contrôle d'intégrité (pg_restore --list) ->
    classement quotidien / hebdomadaire (dimanche) / mensuel (1er du mois) -> rétention 7 / 4 / 12 ->
    copie chiffrée AES-256 sur un second support -> enregistrement dans la base (alerte en cas d'échec).

    Le mot de passe du compte pressing_sauvegarde est lu dans le fichier pgpass de PostgreSQL
    (C:\ProgramData\PressingManager\pgpass.conf), jamais dans ce script.
#>
param(
    [switch]$SiDemande,
    [string]$Configuration = "C:\ProgramData\PressingManager\sauvegarde.config.psd1"
)

$ErrorActionPreference = "Stop"

# ---------------------------------------------------------------- Configuration
$config = @{
    Hote              = "localhost"
    Port              = 5432
    Base              = "pressing"
    Utilisateur       = "pressing_sauvegarde"
    Dossier           = "C:\PressingManager\Sauvegardes"
    DossierCopie      = ""          # second support : disque externe, NAS, dossier réseau (vide = pas de copie)
    FichierCle        = "C:\ProgramData\PressingManager\cle_sauvegarde.key"
    FichierPgpass     = "C:\ProgramData\PressingManager\pgpass.conf"
    GarderQuotidien   = 7
    GarderHebdo       = 4
    GarderMensuel     = 12
}
if (Test-Path $Configuration) {
    $lu = Import-PowerShellDataFile $Configuration
    foreach ($k in $lu.Keys) { $config[$k] = $lu[$k] }
}

$journalFichier = Join-Path $config.Dossier "journal_sauvegardes.log"
function Ecrire-Journal([string]$texte) {
    $ligne = "{0:yyyy-MM-dd HH:mm:ss}  {1}" -f (Get-Date), $texte
    Write-Host $ligne
    Add-Content -Path $journalFichier -Value $ligne -Encoding UTF8
}

function Trouver-OutilPg([string]$nom) {
    $cmd = Get-Command $nom -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    foreach ($v in 17, 16, 15) {
        $chemin = "C:\Program Files\PostgreSQL\$v\bin\$nom.exe"
        if (Test-Path $chemin) { return $chemin }
    }
    throw "$nom introuvable : installez PostgreSQL ou ajoutez son dossier bin au PATH."
}

# ---------------------------------------------------------------- Chiffrement AES-256 + HMAC-SHA256
# Format du fichier : "PMBK1" | IV (16 octets) | données chiffrées AES-256-CBC | HMAC-SHA256 (32 octets)
# La clé (64 octets : 32 pour AES, 32 pour HMAC) est dans le fichier de clé, encodée en Base64.
function Chiffrer-Fichier([string]$source, [string]$cible, [byte[]]$cle) {
    $cleAes = $cle[0..31]; $cleMac = $cle[32..63]
    $aes = [System.Security.Cryptography.Aes]::Create()
    $aes.KeySize = 256; $aes.Mode = "CBC"; $aes.Padding = "PKCS7"
    $aes.Key = $cleAes; $aes.GenerateIV()
    $entete = [System.Text.Encoding]::ASCII.GetBytes("PMBK1")
    $sortie = [System.IO.File]::Create($cible)
    try {
        $sortie.Write($entete, 0, $entete.Length)
        $sortie.Write($aes.IV, 0, 16)
        $crypto = New-Object System.Security.Cryptography.CryptoStream($sortie, $aes.CreateEncryptor(), "Write")
        $entree = [System.IO.File]::OpenRead($source)
        try { $entree.CopyTo($crypto) } finally { $entree.Dispose() }
        $crypto.FlushFinalBlock()
        # HMAC sur tout ce qui précède (en-tête, IV, données chiffrées)
        $sortie.Flush()
        $sortie.Position = 0
        $hmac = New-Object System.Security.Cryptography.HMACSHA256 (, [byte[]]$cleMac)
        $signature = $hmac.ComputeHash($sortie)
        $sortie.Position = $sortie.Length
        $sortie.Write($signature, 0, 32)
        $crypto.Dispose()   # ferme aussi le flux de sortie
    }
    finally { $sortie.Dispose(); $aes.Dispose() }
}

# ---------------------------------------------------------------- Rétention
function Appliquer-Retention([string]$dossier, [string]$filtre, [int]$garder) {
    if (-not (Test-Path $dossier)) { return }
    Get-ChildItem $dossier -Filter $filtre | Sort-Object Name -Descending | Select-Object -Skip $garder |
        ForEach-Object { Remove-Item $_.FullName -Force; Ecrire-Journal "Rétention : suppression de $($_.Name)" }
}

# ---------------------------------------------------------------- Programme principal
New-Item -ItemType Directory -Force -Path $config.Dossier | Out-Null
foreach ($sous in "quotidien", "hebdomadaire", "mensuel") {
    New-Item -ItemType Directory -Force -Path (Join-Path $config.Dossier $sous) | Out-Null
}

$env:PGPASSFILE = $config.FichierPgpass
$env:PGCLIENTENCODING = "UTF8"
$pgDump    = Trouver-OutilPg "pg_dump"
$pgRestore = Trouver-OutilPg "pg_restore"
$psql      = Trouver-OutilPg "psql"
$cnx = @("-h", $config.Hote, "-p", $config.Port, "-U", $config.Utilisateur, "-d", $config.Base, "-w")

function Invoke-Sql([string]$requete) {
    $res = & $psql @cnx -tA -v ON_ERROR_STOP=1 -c $requete
    if ($LASTEXITCODE -ne 0) { throw "Requête refusée par PostgreSQL : $requete" }
    return $res
}

if ($SiDemande) {
    $attente = Invoke-Sql "SELECT sauvegarde_demande_en_attente();"
    if ($attente -ne "t") { exit 0 }   # rien à faire
    $type = "MANUELLE"
} else {
    $type = "NOCTURNE"
}

$debut = Get-Date
$nom = "pressing_{0:yyyyMMdd_HHmmss}.dump" -f $debut
$fichier = Join-Path (Join-Path $config.Dossier "quotidien") $nom
$copieFaite = $false

try {
    Ecrire-Journal "Début de la sauvegarde $type vers $fichier"

    # 1. Sauvegarde au format personnalisé (compressé, restaurable table par table)
    & $pgDump @cnx -Fc -Z 6 -f $fichier
    if ($LASTEXITCODE -ne 0) { throw "pg_dump a échoué (code $LASTEXITCODE)." }

    # 2. Contrôle d'intégrité : l'archive doit être lisible et contenir le schéma attendu
    $contenu = & $pgRestore --list $fichier
    if ($LASTEXITCODE -ne 0) { throw "Archive illisible (pg_restore --list a échoué)." }
    $nbObjets = ($contenu | Where-Object { $_ -match '^\d+;' }).Count
    if ($nbObjets -lt 500 -or -not ($contenu -match 'TABLE DATA public schema_version')) {
        throw "Archive incomplète : $nbObjets objets seulement."
    }
    $taille = (Get-Item $fichier).Length
    Ecrire-Journal ("Archive vérifiée : {0} objets, {1:N1} Mo" -f $nbObjets, ($taille / 1MB))

    # 3. Hebdomadaire (dimanche) et mensuelle (1er du mois)
    if ($debut.DayOfWeek -eq "Sunday") { Copy-Item $fichier (Join-Path $config.Dossier "hebdomadaire") }
    if ($debut.Day -eq 1)              { Copy-Item $fichier (Join-Path $config.Dossier "mensuel") }

    # 4. Rétention 7 / 4 / 12
    Appliquer-Retention (Join-Path $config.Dossier "quotidien")    "pressing_*.dump" $config.GarderQuotidien
    Appliquer-Retention (Join-Path $config.Dossier "hebdomadaire") "pressing_*.dump" $config.GarderHebdo
    Appliquer-Retention (Join-Path $config.Dossier "mensuel")      "pressing_*.dump" $config.GarderMensuel

    # 5. Copie chiffrée sur le second support
    if ($config.DossierCopie) {
        if (-not (Test-Path $config.FichierCle)) { throw "Clé de chiffrement introuvable : $($config.FichierCle)" }
        $cle = [Convert]::FromBase64String((Get-Content $config.FichierCle -Raw).Trim())
        if ($cle.Length -ne 64) { throw "Clé de chiffrement invalide (64 octets attendus)." }
        New-Item -ItemType Directory -Force -Path $config.DossierCopie | Out-Null
        $cibleCopie = Join-Path $config.DossierCopie ($nom + ".chiffre")
        Chiffrer-Fichier $fichier $cibleCopie $cle
        $copieFaite = $true
        Ecrire-Journal "Copie chiffrée écrite : $cibleCopie"
        Appliquer-Retention $config.DossierCopie "pressing_*.dump.chiffre" ($config.GarderQuotidien + $config.GarderHebdo + $config.GarderMensuel)
    } else {
        Ecrire-Journal "ATTENTION : aucun second support configuré (DossierCopie)."
    }

    $msg = "$nbObjets objets vérifiés"
    $msgSql = $msg.Replace("'", "''")
    $fichierSql = $fichier.Replace("'", "''")
    Invoke-Sql ("SELECT sauvegarde_enregistrer('{0:o}', 'REUSSIE', '{1}', '{2}', {3}, {4}, '{5}', '{6}');" -f `
        $debut, $type, $fichierSql, $taille, $copieFaite.ToString().ToLower(), $msgSql, $env:COMPUTERNAME) | Out-Null
    Ecrire-Journal "Sauvegarde réussie."
    exit 0
}
catch {
    $erreur = $_.Exception.Message
    Ecrire-Journal "ÉCHEC : $erreur"
    if (Test-Path $fichier) { Remove-Item $fichier -Force -ErrorAction SilentlyContinue }
    try {
        Invoke-Sql ("SELECT sauvegarde_enregistrer('{0:o}', 'ECHEC', '{1}', NULL, NULL, false, '{2}', '{3}');" -f `
            $debut, $type, $erreur.Replace("'", "''"), $env:COMPUTERNAME) | Out-Null
    } catch {
        Ecrire-Journal "Impossible d'enregistrer l'échec dans la base : $($_.Exception.Message)"
    }
    exit 1
}

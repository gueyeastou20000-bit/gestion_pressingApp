<#
    Pressing Manager : restauration d'une sauvegarde (CDC §5.3 et §7.10).
    À exécuter SUR LE SERVEUR, par l'administrateur, jamais depuis un poste client.

    Usage :
        powershell -ExecutionPolicy Bypass -File restaurer.ps1 -Fichier "D:\Sauvegardes\pressing_20261129_020000.dump"
        powershell -ExecutionPolicy Bypass -File restaurer.ps1 -Fichier "E:\Copie\pressing_20261129_020000.dump.chiffre" -FichierCle "E:\cle_sauvegarde.key"
        ... -Remplacer   : remplace ensuite la base « pressing » par la base restaurée (applications arrêtées)

    Procédure : déchiffrement si besoin -> restauration dans une base VIERGE -> contrôle de la version
    du schéma -> (option -Remplacer) l'ancienne base est renommée, jamais supprimée.
#>
param(
    [Parameter(Mandatory = $true)][string]$Fichier,
    [string]$FichierCle = "C:\ProgramData\PressingManager\cle_sauvegarde.key",
    [string]$Hote = "localhost",
    [int]$Port = 5432,
    [switch]$Remplacer
)

$ErrorActionPreference = "Stop"

function Trouver-OutilPg([string]$nom) {
    $cmd = Get-Command $nom -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    foreach ($v in 17, 16, 15) {
        $chemin = "C:\Program Files\PostgreSQL\$v\bin\$nom.exe"
        if (Test-Path $chemin) { return $chemin }
    }
    throw "$nom introuvable."
}

# Déchiffrement : vérifie d'abord la signature HMAC (fichier intact et bonne clé), puis déchiffre.
function Dechiffrer-Fichier([string]$source, [string]$cible, [byte[]]$cle) {
    $cleAes = $cle[0..31]; $cleMac = $cle[32..63]
    $entree = [System.IO.File]::OpenRead($source)
    try {
        $longueur = $entree.Length
        if ($longueur -lt 5 + 16 + 16 + 32) { throw "Fichier chiffré trop court." }
        $entete = New-Object byte[] 5
        [void]$entree.Read($entete, 0, 5)
        if ([System.Text.Encoding]::ASCII.GetString($entete) -ne "PMBK1") { throw "Ce fichier n'est pas une sauvegarde chiffrée Pressing Manager." }

        # Signature attendue (32 derniers octets)
        $signature = New-Object byte[] 32
        $entree.Position = $longueur - 32
        [void]$entree.Read($signature, 0, 32)

        # Signature calculée sur tout le reste
        $hmac = New-Object System.Security.Cryptography.HMACSHA256 (, [byte[]]$cleMac)
        $entree.Position = 0
        $tampon = New-Object byte[] 1048576
        $reste = $longueur - 32
        while ($reste -gt 0) {
            $lus = $entree.Read($tampon, 0, [int][Math]::Min($tampon.Length, $reste))
            [void]$hmac.TransformBlock($tampon, 0, $lus, $null, 0)
            $reste -= $lus
        }
        [void]$hmac.TransformFinalBlock((New-Object byte[] 0), 0, 0)
        if ([Convert]::ToBase64String($hmac.Hash) -ne [Convert]::ToBase64String($signature)) {
            throw "Signature invalide : fichier abîmé ou mauvaise clé de chiffrement."
        }

        # Déchiffrement des octets compris entre l'IV et la signature
        $iv = New-Object byte[] 16
        $entree.Position = 5
        [void]$entree.Read($iv, 0, 16)
        $aes = [System.Security.Cryptography.Aes]::Create()
        $aes.KeySize = 256; $aes.Mode = "CBC"; $aes.Padding = "PKCS7"; $aes.Key = $cleAes; $aes.IV = $iv
        $sortie = [System.IO.File]::Create($cible)
        try {
            $crypto = New-Object System.Security.Cryptography.CryptoStream($sortie, $aes.CreateDecryptor(), "Write")
            $reste = $longueur - 32 - 21
            while ($reste -gt 0) {
                $lus = $entree.Read($tampon, 0, [int][Math]::Min($tampon.Length, $reste))
                $crypto.Write($tampon, 0, $lus)
                $reste -= $lus
            }
            $crypto.FlushFinalBlock()
            $crypto.Dispose()
        }
        finally { $sortie.Dispose(); $aes.Dispose() }
    }
    finally { $entree.Dispose() }
}

$psql      = Trouver-OutilPg "psql"
$pgRestore = Trouver-OutilPg "pg_restore"
$env:PGCLIENTENCODING = "UTF8"

if (-not (Test-Path $Fichier)) { throw "Fichier introuvable : $Fichier" }

$secure = Read-Host "Mot de passe de l'utilisateur postgres" -AsSecureString
$env:PGPASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringAuto(
    [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure))

$temporaire = $null
try {
    # 1. Déchiffrement éventuel
    $archive = $Fichier
    if ($Fichier.EndsWith(".chiffre")) {
        if (-not (Test-Path $FichierCle)) { throw "Clé introuvable : $FichierCle (indiquez -FichierCle)." }
        $cle = [Convert]::FromBase64String((Get-Content $FichierCle -Raw).Trim())
        $temporaire = Join-Path $env:TEMP ("pressing_restauration_{0}.dump" -f [guid]::NewGuid().ToString("N"))
        Write-Host "Vérification et déchiffrement..."
        Dechiffrer-Fichier $Fichier $temporaire $cle
        $archive = $temporaire
    }

    # 2. Contrôle de l'archive
    & $pgRestore --list $archive | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Archive illisible." }

    # 3. Restauration dans une base vierge
    $nouvelle = "pressing_restauree_{0:yyyyMMdd_HHmmss}" -f (Get-Date)
    Write-Host "Création de la base $nouvelle..."
    & $psql -h $Hote -p $Port -U postgres -d postgres -v ON_ERROR_STOP=1 -q -c "CREATE DATABASE $nouvelle ENCODING 'UTF8' TEMPLATE template0;"
    if ($LASTEXITCODE -ne 0) { throw "Création de la base impossible." }

    Write-Host "Restauration (quelques minutes)..."
    & $pgRestore -h $Hote -p $Port -U postgres -d $nouvelle --exit-on-error $archive
    if ($LASTEXITCODE -ne 0) { throw "pg_restore a échoué : la base $nouvelle est incomplète, ne l'utilisez pas." }
    # Les droits de connexion de l'ancienne base ne suivent pas : on les redonne.
    & $psql -h $Hote -p $Port -U postgres -d postgres -q -c "GRANT CONNECT ON DATABASE $nouvelle TO pressing_app, pressing_service, pressing_sauvegarde;"

    # 4. Contrôle de version du schéma
    $version = & $psql -h $Hote -p $Port -U postgres -d $nouvelle -tA -c "SELECT max(version) FROM schema_version;"
    $nbEntreprises = & $psql -h $Hote -p $Port -U postgres -d $nouvelle -tA -c "SELECT count(*) FROM entreprise;"
    $derniere = & $psql -h $Hote -p $Port -U postgres -d $nouvelle -tA -c "SELECT COALESCE(to_char(max(date_depot), 'DD/MM/YYYY HH24:MI'), 'aucune') FROM commande;"
    Write-Host ""
    Write-Host "Base restaurée : $nouvelle"
    Write-Host "  Version du schéma : $version"
    Write-Host "  Entreprises       : $nbEntreprises"
    Write-Host "  Dernière commande : $derniere"
    Write-Host "Si la version du schéma est inférieure à celle du dépôt, lancez ensuite installer_base.ps1 -MigrationsSeulement -Base $nouvelle."

    # 5. Remplacement (optionnel)
    if ($Remplacer) {
        Write-Host ""
        Write-Host "Toutes les applications Pressing Manager doivent être fermées sur tous les postes."
        $ok = Read-Host "Remplacer la base « pressing » par $nouvelle ? Taper OUI"
        if ($ok -eq "OUI") {
            $ancienne = "pressing_avant_restauration_{0:yyyyMMdd_HHmmss}" -f (Get-Date)
            & $psql -h $Hote -p $Port -U postgres -d postgres -v ON_ERROR_STOP=1 -q `
                -c "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname IN ('pressing', '$nouvelle') AND pid <> pg_backend_pid();" `
                -c "ALTER DATABASE pressing RENAME TO $ancienne;" `
                -c "ALTER DATABASE $nouvelle RENAME TO pressing;"
            if ($LASTEXITCODE -ne 0) { throw "Remplacement impossible." }
            Write-Host "Terminé. L'ancienne base est conservée sous le nom $ancienne (supprimez-la quand tout est vérifié)."
        } else {
            Write-Host "Remplacement annulé : la base $nouvelle reste disponible pour vérification."
        }
    }
}
finally {
    if ($temporaire -and (Test-Path $temporaire)) { Remove-Item $temporaire -Force }
    Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
}

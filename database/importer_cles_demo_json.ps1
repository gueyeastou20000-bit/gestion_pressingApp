[CmdletBinding()]
param(
    [string]$Database = 'pressing',
    [string]$HostName = 'localhost',
    [int]$Port = 5432,
    [string]$Username = 'postgres',
    [string]$PsqlPath = 'C:\Program Files\PostgreSQL\17\bin\psql.exe',
    [string]$MaxFile = 'C:\Users\GOLD COMPUTERS\cle-max.json',
    [string]$PremiumFile = 'C:\Users\GOLD COMPUTERS\cles-premium.json'
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $PsqlPath)) { throw "psql introuvable : $PsqlPath" }
if (-not (Test-Path -LiteralPath $MaxFile)) { throw "Fichier MAX introuvable : $MaxFile" }
if (-not (Test-Path -LiteralPath $PremiumFile)) { throw "Fichier PREMIUM introuvable : $PremiumFile" }

function Read-IssuedKeys([string]$Path) {
    $parsed = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
    return @($parsed)
}

$items = @(Read-IssuedKeys $MaxFile) + @(Read-IssuedKeys $PremiumFile)
if ($items.Count -ne 3) { throw "Il faut exactement 3 clés sauvegardées; trouvé : $($items.Count)." }
if (@($items | Where-Object { $_.plan -eq 'MAX' }).Count -ne 1 -or
    @($items | Where-Object { $_.plan -eq 'PREMIUM' }).Count -ne 2) {
    throw 'Les fichiers doivent contenir exactement une clé MAX et deux clés PREMIUM.'
}

$rows = foreach ($item in $items) {
    $plan = ([string]$item.plan).Trim().ToUpperInvariant()
    $key = [string]$item.key
    $normalized = ($key -replace '[^A-Za-z0-9]', '').ToUpperInvariant()
    if ($plan -notin @('MAX', 'PREMIUM')) { throw 'Plan inattendu dans le fichier de sauvegarde.' }
    if ($normalized -notmatch '^PM[0-9A-F]{64}$') { throw 'Une clé a un format inattendu; aucune insertion effectuée.' }
    if (-not $item.durationDays -or [int]$item.durationDays -lt 30 -or [int]$item.durationDays -gt 3650) {
        throw 'Durée de licence invalide; aucune insertion effectuée.'
    }
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($normalized)
    try {
        $hash = [Convert]::ToHexString([System.Security.Cryptography.SHA256]::HashData($bytes))
    }
    finally { [Array]::Clear($bytes, 0, $bytes.Length) }
    $expires = ([DateTimeOffset]$item.activationExpiresAt).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", [Globalization.CultureInfo]::InvariantCulture)
    "(decode('$hash','hex'), '$plan', $([int]$item.durationDays), '$expires'::timestamptz, 'DISPONIBLE')"
}

$sql = @"
BEGIN;
DO `$verify`$
BEGIN
    IF to_regclass('public.licence_cle_activation') IS NULL THEN
        RAISE EXCEPTION 'Table public.licence_cle_activation absente. Appliquer la migration 024 à la base métier PressingManager.';
    END IF;
END
`$verify`$;
INSERT INTO public.licence_cle_activation
    (empreinte_cle, type_licence, duree_jours, expire_le, statut)
VALUES
    $($rows -join ",`n    ");
COMMIT;
"@

$tempSql = Join-Path $env:TEMP ("pressing-import-licences-" + [guid]::NewGuid().ToString('N') + '.sql')
try {
    # Le fichier SQL temporaire contient uniquement les empreintes, jamais les clés en clair.
    Set-Content -LiteralPath $tempSql -Value $sql -Encoding ASCII
    Write-Host "Import vers la base '$Database' sur $HostName`:$Port. Le mot de passe postgres sera demandé par psql."
    & $PsqlPath -h $HostName -p $Port -U $Username -d $Database -W -v ON_ERROR_STOP=1 -f $tempSql
    if ($LASTEXITCODE -ne 0) { throw "Échec psql (code $LASTEXITCODE); la transaction a été annulée." }
    Write-Host 'Import terminé : 1 clé MAX et 2 clés PREMIUM insérées. Aucune clé en clair n’a été écrite dans la base.'
}
finally {
    Remove-Item -LiteralPath $tempSql -Force -ErrorAction SilentlyContinue
    Remove-Variable items, rows, sql -ErrorAction SilentlyContinue
}

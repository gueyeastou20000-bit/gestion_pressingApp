[CmdletBinding()]
param(
    [string]$PublishedDirectory,
    [string]$OutputFile
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($PublishedDirectory)) { $PublishedDirectory = Join-Path $PSScriptRoot 'PressingManager' }
if ([string]::IsNullOrWhiteSpace($OutputFile)) { $OutputFile = Join-Path $PSScriptRoot 'KING-PRESSING-Demo-Setup.exe' }
if ([string]::IsNullOrWhiteSpace([System.IO.Path]::GetExtension($OutputFile))) { throw 'Le fichier de sortie doit avoir l extension .exe.' }
$appExe = Join-Path $PublishedDirectory 'PressingManager.App.exe'
if (-not (Test-Path $appExe)) { throw "Sortie publiee introuvable ou incomplete : $PublishedDirectory" }

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw 'Le compilateur C# .NET Framework integre a Windows est introuvable.' }
$formsReference = Join-Path (Split-Path -Parent $csc) 'System.Windows.Forms.dll'
$source = Join-Path $PSScriptRoot 'SetupBootstrapper.cs'
$installScript = Join-Path $PSScriptRoot 'Install.ps1'
$uninstallScript = Join-Path $PSScriptRoot 'Uninstall.ps1'
foreach ($required in @($source, $installScript, $uninstallScript)) {
    if (-not (Test-Path $required)) { throw "Fichier necessaire manquant : $required" }
}

$stage = Join-Path $env:TEMP ('KingPressingSetup-' + [guid]::NewGuid().ToString('N'))
$targetDirectory = Split-Path -Parent $OutputFile
if ([string]::IsNullOrWhiteSpace($targetDirectory)) { $targetDirectory = (Get-Location).Path; $OutputFile = Join-Path $targetDirectory $OutputFile }
New-Item -ItemType Directory -Force -Path $stage, $targetDirectory | Out-Null
try {
    $payloadZip = Join-Path $stage 'payload.zip'
    $payloadItems = Get-ChildItem -LiteralPath $PublishedDirectory -Force | Where-Object { $_.Extension -ne '.pdb' }
    if (-not $payloadItems) { throw 'La sortie publiee ne contient aucun fichier.' }
    Compress-Archive -Path $payloadItems.FullName -DestinationPath $payloadZip -CompressionLevel Optimal -Force

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [System.IO.Compression.ZipFile]::OpenRead($payloadZip)
    try {
        $entries = @($archive.Entries | ForEach-Object { $_.FullName.Replace('\', '/') })
        if ($entries -notcontains 'PressingManager.App.exe') { throw 'L archive ne contient pas PressingManager.App.exe a sa racine.' }
        foreach ($dir in @('Assets/', 'LatoFont/', 'runtimes/')) {
            $expected = Get-ChildItem -LiteralPath $PublishedDirectory -Directory -Filter $dir.TrimEnd('/') -ErrorAction SilentlyContinue
            if ($expected -and -not ($entries | Where-Object { $_.StartsWith($dir, [System.StringComparison]::OrdinalIgnoreCase) })) {
                throw "Le contenu imbrique $dir manque de l archive publiee."
            }
        }
    }
    finally { $archive.Dispose() }

    if (Test-Path $OutputFile) { Remove-Item -LiteralPath $OutputFile -Force }
    $compilerArgs = @(
        '/nologo',
        '/target:winexe',
        '/platform:anycpu',
        "/reference:$formsReference",
        "/out:$OutputFile",
        "/resource:$payloadZip,payload.zip",
        "/resource:$installScript,Install.ps1",
        "/resource:$uninstallScript,Uninstall.ps1",
        $source
    )
    & $csc @compilerArgs
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $OutputFile)) { throw "La compilation du Setup.exe a echoue (code $LASTEXITCODE)." }
    $setup = Get-Item -LiteralPath $OutputFile
    if ($setup.Length -lt 100000) { throw 'Le Setup.exe genere est anormalement petit.' }
    Write-Host "Setup.exe cree : $($setup.FullName) ($([math]::Round($setup.Length / 1MB, 1)) Mo)"
}
finally {
    if (Test-Path $stage) { Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue }
}

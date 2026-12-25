# Compila "B.A.D." e la installa nella cartella Mods di Torpedia.
#
# Da PowerShell, dentro questa cartella (gioco chiuso):
#   powershell -ExecutionPolicy Bypass -File .\compila.ps1
#
# Se le librerie del gioco o TorpediaML stanno altrove, indicalo cosi':
#   powershell -ExecutionPolicy Bypass -File .\compila.ps1 -Refs "D:\TorpediaRefs" -TorpediaML "D:\Giochi\TorpediaML"

param(
    # Cartella creata da: TorpediaML.exe --extract-refs <cartella>
    [string]$Refs = "$env:USERPROFILE\Desktop\TorpediaRefs",
    # Cartella che contiene TorpediaML.exe
    [string]$TorpediaML = "C:\Program Files\Ahwoo\Games\TorpediaML"
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

Write-Host "1/3  Copio le librerie del gioco e di TorpediaML in refs\ ..."
$refsDir = Join-Path $root 'refs'
New-Item -ItemType Directory -Force $refsDir | Out-Null
foreach ($file in 'Torpedia.dll', 'Brutal.ImGui.dll', 'Brutal.Numerics.dll') {
    $source = Join-Path $Refs $file
    if (-not (Test-Path $source)) { throw "Non trovo $source. Lancia prima TorpediaML.exe --extract-refs, oppure indica la cartella con -Refs." }
    Copy-Item $source $refsDir -Force
}
Copy-Item (Join-Path $Refs 'Brutal.*.dll') $refsDir -Force
foreach ($file in 'TorpediaML.Loader.dll', '0Harmony.dll') {
    $source = Join-Path $TorpediaML "TorpediaML\$file"
    if (-not (Test-Path $source)) { throw "Non trovo $source. Indica la cartella di TorpediaML con -TorpediaML." }
    Copy-Item $source $refsDir -Force
}

Write-Host "2/3  Compilo ..."
dotnet build (Join-Path $root 'src\BAD\BAD.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw "La compilazione non e' riuscita: copia i messaggi in rosso qui sopra e mandali a Claude." }

Write-Host "3/3  Installo in Documenti\My Games\Torpedia\Mods ..."
$mods = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'My Games\Torpedia\Mods'
New-Item -ItemType Directory -Force $mods | Out-Null
$target = Join-Path $mods 'BAD'
if (Test-Path $target) { Remove-Item $target -Recurse -Force }
Copy-Item (Join-Path $root 'mod') $target -Recurse

Write-Host ""
Write-Host "Fatto. Mod installata in $target" -ForegroundColor Green
if (-not (Test-Path (Join-Path $mods 'CED'))) {
    Write-Host "ATTENZIONE: non trovo la mod C.E.D. in $mods. B.A.D. non parte senza." -ForegroundColor Yellow
}
Write-Host "Nella lista delle mod C.E.D. deve stare sopra B.A.D."
Write-Host "Avvia il gioco con TorpediaML.exe e attiva 'B.A.D.' nella lista delle mod."

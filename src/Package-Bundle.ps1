param([Parameter(Mandatory)][string]$PackageDirectory)
$ErrorActionPreference = 'Stop'
$packages = (Resolve-Path -LiteralPath $PackageDirectory).Path
$root = Join-Path $PSScriptRoot '../installer'
$zip = Join-Path $packages 'Cinderia-Panel-0.7.1-Transfer-0.3.1.zip'
if (Test-Path -LiteralPath $zip) { throw "Already exists: $zip" }
$stage = New-Item -ItemType Directory -Path (Join-Path $packages ('bundle-' + [guid]::NewGuid().ToString('N')))
foreach ($item in @('TeammatePanel-0.7.1','WalletTransfer-0.3.1')) {
    Expand-Archive -LiteralPath (Join-Path $packages "Cinderia-$item.zip") -DestinationPath (Join-Path $stage.FullName $item.Split('-')[0])
}
Copy-Item -LiteralPath (Join-Path $root 'Install.cmd') -Destination $stage.FullName
Copy-Item -LiteralPath (Join-Path $root 'Bundle.txt') -Destination (Join-Path $stage.FullName 'README.txt')
Compress-Archive -Path (Join-Path $stage.FullName '*') -DestinationPath $zip
Get-FileHash -Algorithm SHA256 -LiteralPath $zip

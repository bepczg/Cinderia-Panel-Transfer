[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('TeammatePanel', 'WalletTransfer')][string]$Plugin,
    [Parameter(Mandatory)][string]$DllPath,
    [Parameter(Mandatory)][string]$BepInExZip,
    [Parameter(Mandatory)][string]$BepInExLicense,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$InstallerRoot = (Join-Path (Split-Path -Parent $PSScriptRoot) 'installer')
)

$ErrorActionPreference = 'Stop'
$version = @{ TeammatePanel = '0.7.0'; WalletTransfer = '0.3.0' }[$Plugin]
$dllName = "Cinderia$Plugin.dll"
$loaderName = 'BepInEx_win_x64_5.4.23.6.zip'
$loaderHash = '6C57A714A892EFB4E9E1FEF63D608A3391F30EC984031C465404E4EE381A0755'
$templates = Join-Path $InstallerRoot $Plugin
$dll = Get-Item -LiteralPath $DllPath
if ($dll.PSIsContainer -or $dll.Name -ne $dllName) {
    throw "Expected the built $dllName."
}
if ((Get-FileHash -Algorithm SHA256 -LiteralPath $BepInExZip).Hash -ne $loaderHash) {
    throw 'Expected the official Windows x64 BepInEx 5.4.23.6 ZIP.'
}
$license = Get-Item -LiteralPath $BepInExLicense
if ($license.PSIsContainer -or $license.Length -eq 0) {
    throw 'Expected the BepInEx license file.'
}
$setup = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $templates 'files/Setup.ps1')
if (!$setup.Contains(('$version = ''' + $version + ''''))) {
    throw "The installer templates must be from v0.7.0 and match $Plugin $version."
}

$files = @('Install.cmd', 'Uninstall.cmd', 'README.txt', 'files/Setup.ps1', 'files/payload/BepInEx-compat.cfg')
if ($Plugin -eq 'WalletTransfer') {
    $files += @('ExportLog.cmd', 'files/Collect-Transfer-Log.ps1')
}
$output = New-Item -ItemType Directory -Path $OutputDirectory -Force
$destination = Join-Path $output.FullName "Cinderia-$Plugin-$version.zip"
if (Test-Path -LiteralPath $destination) {
    throw "Output already exists. Choose a new output directory: $destination"
}
$stagingName = 'CinderiaModPackage-' + [Guid]::NewGuid().ToString('N')
$temp = (Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName
$staging = Join-Path $temp $stagingName
$null = New-Item -ItemType Directory -Path $staging
try {
    foreach ($relative in $files) {
        $target = Join-Path $staging $relative
        $null = New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force
        Copy-Item -LiteralPath (Join-Path $templates $relative) -Destination $target
    }
    Copy-Item -LiteralPath $dll.FullName -Destination (Join-Path $staging "files/payload/$dllName")
    Copy-Item -LiteralPath $BepInExZip -Destination (Join-Path $staging "files/$loaderName")
    Copy-Item -LiteralPath $license.FullName -Destination (Join-Path $staging 'files/BepInEx-LICENSE.txt')
    Compress-Archive -LiteralPath @((Get-ChildItem -LiteralPath $staging).FullName) -DestinationPath $destination
    Get-FileHash -Algorithm SHA256 -LiteralPath $destination
} finally {
    $resolved = Get-Item -LiteralPath $staging
    if ($resolved.FullName -eq $staging -and $resolved.Parent.FullName -eq $temp -and
        !($resolved.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $resolved.FullName -Recurse -Force
    }
}

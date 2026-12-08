param(
    [Parameter(Mandatory = $true)][string]$GameDirectory,
    [Parameter(Mandatory = $true)][string]$BepInExCore,
    [Parameter(Mandatory = $true)][string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$managed = Join-Path (Resolve-Path -LiteralPath $GameDirectory).Path 'Cinderia_Data/Managed'
$loader = (Resolve-Path -LiteralPath $BepInExCore).Path
$output = New-Item -ItemType Directory -Path $OutputDirectory -Force
$dest = Join-Path $output.FullName 'CinderiaWalletTransfer.dll'
$refs = @('mscorlib','System','netstandard','Assembly-CSharp','Assembly-CSharp-firstpass','Mirror',
    'com.rlabrecque.steamworks.net','UnityEngine','UnityEngine.CoreModule','UnityEngine.IMGUIModule',
    'UnityEngine.TextRenderingModule','UnityEngine.PhysicsModule','Unity.InputSystem','UniTask') |
    ForEach-Object { '/reference:' + (Join-Path $managed "$_.dll") }
$refs += '/reference:' + (Join-Path $loader 'BepInEx.dll')
$refs += '/reference:' + (Join-Path $loader '0Harmony.dll')
$sources = 'Transfer.cs','SteamTransfer.cs','TransferFacilities.cs','ButtonHitArea.cs','TransferView.cs','WalletTransferPlugin.cs','../CompatibilityNotice.cs' |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
& $compiler /nologo /noconfig /nostdlib+ /codepage:65001 /langversion:5 /target:library /optimize+ /warnaserror+ "/out:$dest" $refs $sources
if ($LASTEXITCODE -ne 0) { throw 'Wallet transfer compilation failed' }
Write-Output $dest

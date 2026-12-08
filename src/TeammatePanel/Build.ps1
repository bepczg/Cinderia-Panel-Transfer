param(
    [Parameter(Mandatory = $true)][string]$GameDirectory,
    [Parameter(Mandatory = $true)][string]$BepInExCore,
    [Parameter(Mandatory = $true)][string]$OutputDirectory,
    [switch]$NoSkillSync,
    [switch]$DebugPreview
)

$ErrorActionPreference = 'Stop'
$managed = Join-Path (Resolve-Path -LiteralPath $GameDirectory).Path 'Cinderia_Data\Managed'
$loader = (Resolve-Path -LiteralPath $BepInExCore).Path
$null = New-Item -ItemType Directory -Path $OutputDirectory -Force
$destination = Join-Path (Resolve-Path -LiteralPath $OutputDirectory).Path 'CinderiaTeammatePanel.dll'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'

$gameReferences = @(
    'mscorlib.dll',
    'System.dll',
    'System.Core.dll',
    'netstandard.dll',
    'Assembly-CSharp.dll',
    'Assembly-CSharp-firstpass.dll',
    'Mirror.dll',
    'com.rlabrecque.steamworks.net.dll',
    'Sirenix.Serialization.dll',
    'UnityEngine.dll',
    'UnityEngine.CoreModule.dll',
    'UnityEngine.IMGUIModule.dll',
    'UnityEngine.InputLegacyModule.dll',
    'UnityEngine.ParticleSystemModule.dll',
    'UnityEngine.TextRenderingModule.dll',
    'Unity.InputSystem.dll'
)
$references = $gameReferences | ForEach-Object { Join-Path $managed $_ }
$references += Join-Path $loader 'BepInEx.dll'
$references += Join-Path $loader '0Harmony.dll'
foreach ($reference in $references) {
    if (-not (Test-Path -LiteralPath $reference -PathType Leaf)) {
        throw "Required assembly missing: $reference"
    }
}

$sources = @('TeammatePanel.cs', 'GameSnapshots.cs', 'OpeningSnapshotFeed.cs', 'HudLayout.cs', 'NativeInteractionHud.cs', 'ControllerBrowse.cs', 'EquipmentReadout.cs', 'EquipmentColumn.cs',
    'EquipmentSlot.cs', 'EquipmentCounters.cs', 'EquipmentTooltip.cs', 'MirroredCombatHud.cs', 'CardTooltip.cs',
    'MagicCardTooltip.cs', 'PassiveHud.cs', 'PassiveUpgradeHover.cs', 'WalletHud.cs', 'HostWalletFeed.cs',
    'CurseHud.cs', 'NativeCurseColumn.cs', 'BossDistanceHud.cs', 'CombatFrame.cs', 'CombatLiveFeed.cs', 'SkillDisplay.cs',
    'EquipmentEffects.cs', 'SkillReadyNotice.cs', 'TeammateSkillReadyHud.cs', 'LiveTimer.cs', 'PeerStatusHud.cs', 'PanelCompatibility.cs',
    '../CompatibilityNotice.cs') |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
$referenceOptions = $references | ForEach-Object { '/reference:' + $_ }
$buildOptions = @()
if ($NoSkillSync) { $buildOptions += '/define:NO_SKILL_SYNC' }
if ($DebugPreview) { $buildOptions += '/define:DEBUG' }
& $compiler /nologo /noconfig /nostdlib+ /codepage:65001 /langversion:5 /target:library /optimize+ /warnaserror+ "/out:$destination" $buildOptions $referenceOptions $sources
if ($LASTEXITCODE -ne 0) {
    throw "C# compilation failed with exit code $LASTEXITCODE"
}
Write-Output $destination

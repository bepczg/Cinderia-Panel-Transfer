param([string]$SteamApps, [string]$OutputDirectory, [switch]$NoOpen)

$ErrorActionPreference = 'Stop'

$supported = @('coop_beta/27067449', 'coop_beta/27580435', 'test3/26818739')
if (-not $OutputDirectory) { $OutputDirectory = [Environment]::GetFolderPath('DesktopDirectory') }
if (-not (Test-Path -LiteralPath $OutputDirectory -PathType Container)) {
    $OutputDirectory = [Environment]::GetFolderPath('MyDocuments')
}

function Get-VdfValue([string]$Text, [string]$Key) {
    $match = [regex]::Match($Text, '(?im)^\s*"' + [regex]::Escape($Key) + '"\s+"([^"]+)"')
    if ($match.Success) { $match.Groups[1].Value }
}

function Find-Game {
    if ($SteamApps) {
        $libraries = @($SteamApps)
    } else {
        $userSteam = Get-ItemProperty -LiteralPath 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue
        $systemSteam = Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam' -ErrorAction SilentlyContinue
        $roots = @($userSteam.SteamPath, $systemSteam.InstallPath, (Join-Path ${env:ProgramFiles(x86)} 'Steam'))
        $libraries = foreach ($root in $roots | Where-Object { $_ }) {
            $apps = Join-Path $root 'steamapps'
            $apps
            $vdf = Join-Path $apps 'libraryfolders.vdf'
            if (Test-Path -LiteralPath $vdf -PathType Leaf) {
                $content = Get-Content -Raw -Encoding UTF8 -LiteralPath $vdf
                foreach ($match in [regex]::Matches($content, '(?im)^\s*"path"\s+"([^"]+)"')) {
                    Join-Path ($match.Groups[1].Value.Replace('\\', '\')) 'steamapps'
                }
            }
        }
    }

    $games = foreach ($library in $libraries | Select-Object -Unique) {
        $manifest = Join-Path $library 'appmanifest_3214610.acf'
        if (-not (Test-Path -LiteralPath $manifest -PathType Leaf)) { continue }
        $content = Get-Content -Raw -Encoding UTF8 -LiteralPath $manifest
        $folder = Get-VdfValue $content 'installdir'
        if (-not $folder -or [IO.Path]::GetFileName($folder) -ne $folder) { continue }
        $path = Join-Path (Join-Path $library 'common') $folder
        if (-not (Test-Path -LiteralPath (Join-Path $path 'Cinderia.exe') -PathType Leaf)) { continue }
        [pscustomobject]@{
            Path = (Resolve-Path -LiteralPath $path).Path
            Build = Get-VdfValue $content 'buildid'
            Branch = Get-VdfValue $content 'BetaKey'
            Target = Get-VdfValue $content 'TargetBuildID'
        }
    }
    $preferred = @($games | Where-Object { $supported -contains ($_.Branch + '/' + $_.Build) } | Select-Object -First 1)
    if ($preferred.Count -gt 0) { return $preferred[0] }
    $first = @($games | Select-Object -First 1)
    if ($first.Count -gt 0) { return $first[0] }
    throw '找不到 Steam 版《灰烬之国》。请先在 Steam 安装游戏。'
}



$lines = [Collections.Generic.List[string]]::new()
$lines.Add('灰烬之国 · 队友转账诊断')
$lines.Add('收集时间 ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz'))
$game = $null
try { $game = Find-Game } catch { $lines.Add('找不到 Steam 安装目录。') }
if ($game) {
    $buildNumber = if ($game.Build -match '^\d+$') { $game.Build } else { '未知' }
    $lines.Add('游戏构建 ' + $buildNumber)
    $path = Join-Path $game.Path 'BepInEx\LogOutput.log'
    if (Test-Path -LiteralPath $path -PathType Leaf) {
        $logFile = Get-Item -LiteralPath $path
        $lines.Add('日志更新时间 ' + $logFile.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss zzz'))
        $share = [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete
        $stream = [IO.File]::Open($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, $share)
        $reader = [IO.StreamReader]::new($stream, [Text.Encoding]::UTF8, $true)
        try { $nativeLog = $reader.ReadToEnd() } finally { $reader.Dispose() }
        $pluginLine = '(?m)^(?:\[[^\r\n\]]+\][ \t]+Loading \[Cinderia Wallet Transfer [\d.]+\]|\[[^\r\n\]]+:\s*Cinderia Wallet Transfer\][^\r\n]*)\r?$'
        $matches = [regex]::Matches($nativeLog, $pluginLine)
        foreach ($item in $matches | Select-Object -Last 250) {
            $safe = $item.Value.TrimEnd() -replace '\b\d{15,20}\b', '[ID]' -replace '(?i)\b[A-Z]:[\\/].*', '[本地路径]'
            $lines.Add($safe)
        }
        if (!$matches.Count) { $lines.Add('这次启动的日志里没有队友转账插件记录。') }
    } else {
        $lines.Add('找不到 BepInEx 日志。')
    }
}
$report = Join-Path $OutputDirectory ('Cinderia-Transfer-Log-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '.txt')
[IO.File]::WriteAllLines($report, $lines, [Text.UTF8Encoding]::new($true))
Write-Host '已生成诊断文件。请把这份 TXT 发回来。' -ForegroundColor Green
Write-Host $report
if (!$NoOpen) { Start-Process -FilePath 'explorer.exe' -ArgumentList ('/select,"' + $report + '"') }

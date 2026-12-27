[CmdletBinding()]
param(
    [ValidateSet('Install', 'Restore', 'RemovePanel')][string]$Action = 'Install',
    [string]$SteamApps,
    [string]$LoaderZip,
    [string]$SaveRoot = (Join-Path $env:USERPROFILE 'AppData\LocalLow\MyACG Studio\Cinderia'),
    [string]$StateRoot
)

$ErrorActionPreference = 'Stop'
if (-not $StateRoot) { $StateRoot = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Cinderia-WalletTransfer-Backups' }
$supported = @('coop_beta/27067449', 'coop_beta/27580435', 'test3/26818739')

$version = '0.3.1'
$pluginFile = 'BepInEx\plugins\CinderiaWalletTransfer\CinderiaWalletTransfer.dll'
$loaderName = 'BepInEx_win_x64_5.4.23.6.zip'
$loaderHash = '6C57A714A892EFB4E9E1FEF63D608A3391F30EC984031C465404E4EE381A0755'
$loaderUrl = "https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.6/$loaderName"
$saveFiles = Join-Path $SaveRoot 'Save'
$stateFile = Join-Path $StateRoot 'install-state.json'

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

function Get-GameFile([string]$Root, [string]$RelativePath) {
    $path = [IO.Path]::GetFullPath((Join-Path $Root $RelativePath))
    $prefix = $Root.TrimEnd('\') + '\'
    if (-not $path.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { throw '安装路径超出游戏目录。' }
    return $path
}

function Get-Sha256([string]$Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
}

function Test-GameExecutableInUse([string]$Path) {
    # Request write access to an existing file and close the handle without changing it.
    # Windows denies this while that executable is mapped into a running process.
    $share = [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete
    try {
        $handle = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Write, $share)
        $handle.Dispose()
        return $false
    } catch {
        $errorCode = $_.Exception.GetBaseException().HResult -band 0xffff
        if ($errorCode -in 32, 33) { return $true }
        throw "Windows 无法确认此安装目录中的游戏文件是否还在使用（错误 $errorCode）：$Path"
    }
}

function Get-RunningGame([string]$GameRoot) {
    $gameExe = Get-GameFile $GameRoot 'Cinderia.exe'
    $unidentified = @()
    foreach ($process in Get-Process -Name 'Cinderia' -ErrorAction SilentlyContinue) {
        try { if ($process.HasExited) { continue } } catch {}
        $path = $null
        try { $path = $process.Path } catch {}
        $running = [pscustomobject]@{ Id = $process.Id; Path = $path }
        if (!$path) {
            $unidentified += $running
        } elseif ([string]::Equals($path, $gameExe, [StringComparison]::OrdinalIgnoreCase)) {
            $running
        }
    }
    if ($unidentified.Count -and (Test-GameExecutableInUse $gameExe)) {
        $unidentified
    }
}

function Assert-GameClosed([string]$GameRoot) {
    $waiting = [Diagnostics.Stopwatch]::StartNew()
    do {
        $running = @(Get-RunningGame $GameRoot)
        if ($running.Count -eq 0) { return }
        if ($waiting.Elapsed.TotalSeconds -ge 5) { break }
        Start-Sleep -Milliseconds 250
    } while ($true)

    $processes = ($running | ForEach-Object {
        if ($_.Path) { "PID $($_.Id) · $($_.Path)" } else { "可能相关的 PID $($_.Id) · Windows 未提供进程路径" }
    }) -join "`n"
    throw "此安装目录的游戏文件仍在使用。`n$processes`n如果游戏窗口已经关闭，请在任务管理器的「详细信息」中核对对应 PID。Steam 可以保持打开。"
}

function Restore-Files([string]$GameRoot, $Entries, [switch]$RecoverFailedInstall) {
    for ($i = $Entries.Count - 1; $i -ge 0; $i--) {
        $entry = $Entries[$i]
        $destination = Get-GameFile $GameRoot $entry.Relative
        if (-not $RecoverFailedInstall -and (Test-Path -LiteralPath $destination -PathType Leaf) -and
            (Get-Sha256 $destination) -ne $entry.Hash) {
            Write-Host "保留安装后被改动的文件：$($entry.Relative)"
            continue
        }
        if ($entry.Previous) {
            $null = New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force
            Copy-Item -LiteralPath $entry.Previous -Destination $destination -Force
        } elseif (Test-Path -LiteralPath $destination -PathType Leaf) {
            Remove-Item -LiteralPath $destination -Force
        }
    }
}

function Remove-Panel($Game) {
    Assert-GameClosed $Game.Path
    $target = Get-GameFile $Game.Path $pluginFile
    $hasPanel = Test-Path -LiteralPath $target -PathType Leaf
    $record = if (Test-Path -LiteralPath $stateFile -PathType Leaf) {
        Get-Content -Raw -Encoding UTF8 -LiteralPath $stateFile | ConvertFrom-Json
    }
    $archiveRecord = $record -and $record.Game -eq $Game.Path
    if (!$hasPanel -and !$archiveRecord) {
        Write-Host '队友转账插件已移除。'
        return
    }

    $runId = (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 6)
    $backup = Join-Path $StateRoot "removed-transfer-$runId"
    $null = New-Item -ItemType Directory -Path $backup -Force
    $archivedState = Join-Path $backup 'install-state.json'
    if ($hasPanel) {
        $previous = Join-Path $backup 'CinderiaWalletTransfer.dll'
        Copy-Item -LiteralPath $target -Destination $previous
        if ((Get-Sha256 $previous) -ne (Get-Sha256 $target)) { throw '本次备份校验失败。' }
    }
    if ($archiveRecord) {
        Move-Item -LiteralPath $stateFile -Destination $archivedState
    }
    try {
        if ($hasPanel) {
            if ((Get-Sha256 $previous) -ne (Get-Sha256 $target)) { throw '模组文件在备份之后发生了更改，请重试。' }
            Remove-Item -LiteralPath $target
        }
    } catch {
        if ($archiveRecord -and !(Test-Path -LiteralPath $stateFile)) {
            Move-Item -LiteralPath $archivedState -Destination $stateFile
        }
        throw
    }
    Write-Host '队友转账插件已移除，可从 Steam 启动游戏。' -ForegroundColor Green
    Write-Host "备份保存在 $backup"
}

function Update-InstalledPanel($Game, $Record, [string]$Payload) {
    $target = Get-GameFile $Game.Path $pluginFile
    $entry = @($Record.Entries | Where-Object { $_.Relative -eq $pluginFile })
    if ($Record.Game -ne $Game.Path -or $entry.Count -ne 1 -or
        -not (Test-Path -LiteralPath $target -PathType Leaf)) {
        throw '无法确认这份安装记录对应当前游戏。请先用原安装包的还原工具处理。'
    }
    $currentHash = Get-Sha256 $target
    $newHash = Get-Sha256 $Payload
    if ($currentHash -eq $newHash -and $currentHash -eq $entry[0].Hash) {
        Write-Host "$version 已安装。可从 Steam 启动游戏。"
        return
    }
    if ($currentHash -ne $entry[0].Hash) {
        throw '当前模组文件与安装记录不符。已保留当前文件。'
    }

    $suffix = '.' + [Guid]::NewGuid().ToString('N')
    $newFile = $target + $suffix + '.pending'
    $oldFile = $target + $suffix + '.rollback'
    $stateDraft = $stateFile + $suffix + '.pending'
    try {
        Copy-Item -LiteralPath $Payload -Destination $newFile
        if ((Get-Sha256 $newFile) -ne $newHash) { throw '新模组文件校验失败。' }
        $entry[0].Hash = $newHash
        $Record | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $stateDraft -Encoding UTF8
        [IO.File]::Replace($newFile, $target, $oldFile)
        try {
            [IO.File]::Replace($stateDraft, $stateFile, [NullString]::Value)
        } catch {
            [IO.File]::Replace($oldFile, $target, [NullString]::Value)
            throw
        }
        Remove-Item -LiteralPath $oldFile -Force -ErrorAction SilentlyContinue
        Write-Host "已更新至 $version。可从 Steam 启动游戏。" -ForegroundColor Green
    } finally {
        foreach ($pending in @($newFile, $stateDraft)) {
            if (Test-Path -LiteralPath $pending -PathType Leaf) { Remove-Item -LiteralPath $pending -Force }
        }
    }
}

function Get-PluginFiles([string]$Path) {
    $plugins = Get-GameFile $Path 'BepInEx\plugins'
    if (!(Test-Path -LiteralPath $plugins -PathType Container)) { return }
    $root = Get-Item -LiteralPath $plugins
    if ($root.Parent.Attributes -band [IO.FileAttributes]::ReparsePoint) { return }
    if ($root.Attributes -band [IO.FileAttributes]::ReparsePoint) { return }
    $pending = [Collections.Generic.Stack[string]]::new()
    $pending.Push($root.FullName)
    while ($pending.Count) {
        foreach ($item in Get-ChildItem -LiteralPath ($pending.Pop())) {
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { continue }
            if ($item.PSIsContainer) { $pending.Push($item.FullName) }
            else { $item }
        }
    }
}

function Clear-SoloFiles($Files) {
    foreach ($file in $Files) {
        Remove-Item -LiteralPath $file.FullName -Force -ErrorAction Continue
    }
}

function Install-Panel($Game) {
    Assert-GameClosed $Game.Path
    if ($supported -notcontains ($Game.Branch + '/' + $Game.Build) -or ($Game.Target -and $Game.Target -ne $Game.Build)) {
        Write-Host "适配版本为 $($supported -join '、')。当前分支 $($Game.Branch)，构建 $($Game.Build)。"
        if ((Read-Host '此版本未经测试，可能部分功能失效，是否继续安装（Y/N）') -ne 'Y') {
            Write-Host '已取消安装。'
            exit 2
        }
    }
    $soloFiles = @(Get-PluginFiles $Game.Path)
    $legacySoloBackups = @($soloFiles | Where-Object Name -like 'CinderiaTeammatePanel.dll.pre-solo-*.bak')
    $soloPlugins = @($soloFiles | Where-Object Name -eq 'CinderiaSoloEquipment.dll')
    $removeSolo = $soloPlugins.Count -gt 0 -and
        (Read-Host '检测到单人测试插件，会干扰联机，是否删除（Y/N）') -eq 'Y'
    $plugin = Join-Path $PSScriptRoot 'payload\CinderiaWalletTransfer.dll'
    if (Test-Path -LiteralPath $stateFile -PathType Leaf) {
        $previous = Get-Content -Raw -Encoding UTF8 -LiteralPath $stateFile | ConvertFrom-Json
        Update-InstalledPanel $Game $previous $plugin
        Clear-SoloFiles $legacySoloBackups
        if ($removeSolo) { Clear-SoloFiles $soloPlugins }
        return
    }

    $runId = (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 6)
    $snapshot = Join-Path $StateRoot $runId
    $null = New-Item -ItemType Directory -Path $snapshot -Force
    if (Test-Path -LiteralPath $saveFiles -PathType Container) {
        Copy-Item -LiteralPath $saveFiles -Destination (Join-Path $snapshot 'Save') -Recurse
        Write-Host "存档备份：$(Join-Path $snapshot 'Save')"
    } else {
        Write-Host '这个 Windows 用户目录还没有 Save 文件夹。'
    }

    $loaderDll = Get-GameFile $Game.Path 'BepInEx\core\BepInEx.dll'
    $proxy = Get-GameFile $Game.Path 'winhttp.dll'
    $entries = [Collections.Generic.List[object]]::new()
    $unpacked = Join-Path $snapshot 'staging'
    $download = Join-Path $snapshot $loaderName
    try {
        if ((Test-Path -LiteralPath $loaderDll -PathType Leaf) -and (Test-Path -LiteralPath $proxy -PathType Leaf)) {
            if ([Reflection.AssemblyName]::GetAssemblyName($loaderDll).Version.Major -ne 5) { throw '检测到 BepInEx 版本不同，需要 BepInEx 5。' }
            Write-Host '沿用现有的 BepInEx 5 配置。'
        } else {
            foreach ($marker in @('winhttp.dll', 'doorstop_config.ini', '.doorstop_version', 'BepInEx\core\BepInEx.dll')) {
                if (Test-Path -LiteralPath (Get-GameFile $Game.Path $marker)) {
                    throw "发现现有加载器文件或目录 $marker，但 BepInEx 5 安装不完整。请改用手动安装，避免覆盖。"
                }
            }
            $package = $LoaderZip
            if (-not $package) {
                $nearby = Join-Path $PSScriptRoot $loaderName
                $workspace = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
                $cached = if ($workspace) { Join-Path (Join-Path $workspace 'work') $loaderName }
                if (Test-Path -LiteralPath $nearby -PathType Leaf) {
                    $package = $nearby
                } elseif ($cached -and (Test-Path -LiteralPath $cached -PathType Leaf)) {
                    $package = $cached
                } else {
                    Write-Host '正在从 BepInEx 官方 GitHub 下载 Windows x64 加载器。'
                    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
                    Invoke-WebRequest -UseBasicParsing -Uri $loaderUrl -OutFile $download -TimeoutSec 45
                    $package = $download
                }
            }
            if ((Get-Sha256 $package) -ne $loaderHash) { throw 'BepInEx 安装包的 SHA-256 校验失败。' }
            Expand-Archive -LiteralPath $package -DestinationPath $unpacked
            $loaderFiles = @('.doorstop_version', 'doorstop_config.ini', 'winhttp.dll')
            $loaderFiles += @(Get-ChildItem -LiteralPath (Join-Path $unpacked 'BepInEx\core') -File |
                ForEach-Object { 'BepInEx\core\' + $_.Name })
            foreach ($relative in $loaderFiles) {
                $source = Join-Path $unpacked $relative
                $entries.Add([pscustomobject]@{ Source = $source; Relative = $relative; Hash = Get-Sha256 $source; Previous = $null })
            }
            $compat = Join-Path $PSScriptRoot 'payload\BepInEx-compat.cfg'
            if (-not (Test-Path -LiteralPath (Get-GameFile $Game.Path 'BepInEx\config\BepInEx.cfg'))) {
                $entries.Add([pscustomobject]@{ Source = $compat; Relative = 'BepInEx\config\BepInEx.cfg'; Hash = Get-Sha256 $compat; Previous = $null })
            }
        }

        $previousPlugin = $null
        $pluginPath = Get-GameFile $Game.Path $pluginFile
        if (Test-Path -LiteralPath $pluginPath -PathType Leaf) {
            $previousPlugin = Join-Path $snapshot 'previous-CinderiaWalletTransfer.dll'
            Copy-Item -LiteralPath $pluginPath -Destination $previousPlugin
        }
        $entries.Add([pscustomobject]@{ Source = $plugin; Relative = $pluginFile; Hash = Get-Sha256 $plugin; Previous = $previousPlugin })
        $applied = [Collections.Generic.List[object]]::new()
        try {
            foreach ($entry in $entries) {
                $destination = Get-GameFile $Game.Path $entry.Relative
                if (-not $entry.Previous -and (Test-Path -LiteralPath $destination)) { throw "安装目标已存在：$($entry.Relative)" }
                $null = New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force
                $applied.Add($entry)
                Copy-Item -LiteralPath $entry.Source -Destination $destination -Force
                if ((Get-Sha256 $destination) -ne $entry.Hash) { throw "安装后校验失败：$($entry.Relative)" }
            }
            [pscustomobject]@{ Game = $Game.Path; Entries = @($entries | Select-Object Relative, Hash, Previous) } |
                ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $stateFile -Encoding UTF8
        } catch {
            Restore-Files $Game.Path $applied -RecoverFailedInstall
            throw
        }
    } finally {
        if (Test-Path -LiteralPath $unpacked -PathType Container) {
            $resolved = (Resolve-Path -LiteralPath $unpacked).Path
            $backup = (Resolve-Path -LiteralPath $snapshot).Path
            if ($resolved -eq (Join-Path $backup 'staging')) { Remove-Item -LiteralPath $resolved -Recurse -Force }
        }
        if (Test-Path -LiteralPath $download -PathType Leaf) { Remove-Item -LiteralPath $download -Force }
    }

    Clear-SoloFiles $legacySoloBackups
    if ($removeSolo) { Clear-SoloFiles $soloPlugins }
    Write-Host '安装成功。双方安装后，在联机商店或已解锁的锻炉旁长按交互键转账。' -ForegroundColor Green
    Write-Host '卸载时先退出游戏，再运行本包的「Uninstall.cmd」。'
}

try {
    if ($Action -eq 'Restore') {
        if (-not (Test-Path -LiteralPath $stateFile -PathType Leaf)) { throw '这个目录没有本安装包的安装记录。' }
        $record = Get-Content -Raw -Encoding UTF8 -LiteralPath $stateFile | ConvertFrom-Json
        if (-not (Test-Path -LiteralPath (Join-Path $record.Game 'Cinderia.exe') -PathType Leaf)) { throw '原来的游戏安装目录已移动或不存在。' }
        Assert-GameClosed $record.Game
        Restore-Files $record.Game @($record.Entries)
        $restoredName = 'restored-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 6) + '.json'
        Rename-Item -LiteralPath $stateFile -NewName $restoredName
        Write-Host "已撤回本次安装，备份仍在 $StateRoot。" -ForegroundColor Green
    } else {
        $game = Find-Game
        Write-Host "游戏位置：$($game.Path)"
        Write-Host "Steam 分支和构建：$($game.Branch) / $($game.Build)"
        Write-Host "游戏存档目录：$saveFiles"
        if ($Action -eq 'Install') {
            Install-Panel $game
        } else {
            Remove-Panel $game
        }
    }
} catch {
    Write-Host $_.Exception.Message -ForegroundColor Red
    exit 1
}

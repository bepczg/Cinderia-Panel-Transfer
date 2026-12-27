# 在 Windows 上编译面板 0.7.1 和转账 0.3.1

把这份目录里的文件合入仓库根目录。两个插件共用 `src/CompatibilityNotice.cs`，请保留它与两个源码目录的相对位置。

## 准备工具和引用

1. 用 Steam 安装《灰烬之国》。本次编译基准是 `test3` 构建 `26818739`，也保留 `coop_beta` 的接口路径。在 Steam 里用「管理 → 浏览本地文件」打开游戏目录，确认其中有 `Cinderia_Data/Managed/Assembly-CSharp.dll`。
2. 解压官方 [BepInEx 5.4.23.6 Windows x64](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6)。记下解压包里 `BepInEx/core` 的路径，其中应有 `BepInEx.dll` 和 `0Harmony.dll`。也可使用游戏目录里已安装的同版本 `BepInEx/core`。
3. 打开 Windows PowerShell，进入仓库根目录。编译脚本用 Windows 的 .NET Framework 64 位 C# 编译器 `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`，并通过参数读取游戏和 BepInEx 的程序集。

## 编译两个正式 DLL

下面两个路径都输入目录。示例将产物写到源码仓库旁的 `Cinderia-build`，方便直接上传源码目录。

```powershell
$game = (Read-Host '输入 Steam 游戏目录（包含 Cinderia_Data）').Trim('"')
$core = (Read-Host '输入 BepInEx/core 目录').Trim('"')
$buildRoot = Join-Path (Split-Path -Parent $PWD.Path) 'Cinderia-build'
$panelOut = Join-Path $buildRoot 'TeammatePanel'
$walletOut = Join-Path $buildRoot 'WalletTransfer'

& ./src/TeammatePanel/Build.ps1 -GameDirectory $game -BepInExCore $core -OutputDirectory $panelOut
& ./src/WalletTransfer/Build.ps1 -GameDirectory $game -BepInExCore $core -OutputDirectory $walletOut

Get-FileHash -Algorithm SHA256 -LiteralPath @(
    (Join-Path $panelOut 'CinderiaTeammatePanel.dll'),
    (Join-Path $walletOut 'CinderiaWalletTransfer.dll')
)
```

正式版编译使用以上默认参数。若编译找不到游戏程序集，先核对 `Cinderia_Data/Managed` 与游戏构建号。参见 [发布源码核对记录](RELEASE-SOURCE-VERIFICATION.md)，其中说明了旧编译器的重编译哈希差异。

## 打包

使用当前源码对应的 [安装器模板](installer)，其中的 `Install.cmd`、`Uninstall.cmd` 和明文脚本会按发布结构复制。保留官方 BepInEx ZIP，另准备[对应版本的许可证文件](https://github.com/BepInEx/BepInEx/blob/v5.4.23.6/LICENSE)。打包脚本会核验加载器 ZIP 的 SHA-256。

```powershell
$loaderZip = (Read-Host '输入 BepInEx_win_x64_5.4.23.6.zip 的路径').Trim('"')
$loaderLicense = (Read-Host '输入 BepInEx LICENSE 文件的路径').Trim('"')
$packageOut = Join-Path $buildRoot 'packages'

& ./src/Package-Release.ps1 -Plugin TeammatePanel `
    -DllPath (Join-Path $panelOut 'CinderiaTeammatePanel.dll') `
    -BepInExZip $loaderZip -BepInExLicense $loaderLicense -OutputDirectory $packageOut

& ./src/Package-Release.ps1 -Plugin WalletTransfer `
    -DllPath (Join-Path $walletOut 'CinderiaWalletTransfer.dll') `
    -BepInExZip $loaderZip -BepInExLicense $loaderLicense -OutputDirectory $packageOut
```

如果模板放在别处，用 `-InstallerRoot` 指向包含 `TeammatePanel` 和 `WalletTransfer` 两个子目录的目录。脚本会输出 ZIP 的 SHA-256，并保留同名的已有 ZIP。

两个单包生成后，执行 `& ./src/Package-Bundle.ps1 -PackageDirectory $packageOut` 生成合集。中间目录保留在输出目录，便于核对文件。

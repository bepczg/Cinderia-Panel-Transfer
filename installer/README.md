# 安装脚本

这里是发布包里除了 DLL 和 BepInEx 安装包以外的全部文件，结构和发布包一致。

打发布包时：

1. 把编译好的 DLL 放进对应的 `files/payload/`（`CinderiaTeammatePanel.dll` 或 `CinderiaWalletTransfer.dll`）
2. 把 `BepInEx_win_x64_5.4.23.6.zip` 和 BepInEx 的 `LICENSE`（重命名为 `BepInEx-LICENSE.txt`）放进 `files/`
3. 把整个文件夹压缩成 `Cinderia-<插件名>-<版本号>.zip`，上传到 Releases，并附上 SHA-256

每次 DLL 有改动都要升版本号：插件内的版本字符串、`Setup.ps1` 里的 `$version`、`README.txt`、zip 文件名一起改。

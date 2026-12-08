# 灰烬之国 联机辅助模组

给《灰烬之国》（Cinderia）beta联机用的两个小插件：

- **队友构筑面板**：在屏幕右侧显示队友的构筑和战斗状态。
- **队友转账**：把金币或装备碎片转给同房间的队友。

两个插件互相独立，可以只装一个，也可以都装。

### 键鼠

![队友面板（键鼠）](docs/images/panel-keyboard.png)

![转账（键鼠）](docs/images/transfer-keyboard.png)

### 手柄

![队友面板（手柄）](docs/images/panel-gamepad.png)

![转账（手柄）](docs/images/transfer-gamepad.png)

## 下载

右侧 **[Releases](../../releases)** 下载最新版本：

| 文件 | 内容 |
|---|---|
| `Cinderia-TeammatePanel-0.7.0.zip` | 队友构筑面板 |
| `Cinderia-WalletTransfer-0.3.0.zip` | 队友转账 |

**联机的每个人都要安装**，版本也要一致。

## 安装

1. 退出游戏。
2. 解压下载的 zip，双击里面的 **`Install.cmd`**。
3. 看到「安装成功」，从 Steam 正常启动游戏。

更新时也是同样的步骤，直接覆盖旧版。

> 如果 Windows 弹出「是否运行此文件」之类的安全提示，选择运行。安装脚本是明文的 `files\Setup.ps1`，可以先用记事本打开看看它做了什么。

## 卸载

退出游戏，双击对应插件包里的 **`Uninstall.cmd`**。每个插件的卸载只移除它自己，存档、另一个插件和 BepInEx 都会保留。

想把所有模组相关文件都清掉：先分别卸载两个插件，再到游戏目录（Steam 库里右键游戏 → 管理 → 浏览本地文件）删除以下文件：
`winhttp.dll`、`doorstop_config.ini`、`.doorstop_version`、`BepInEx` 文件夹。

## 适用版本

目前支持 Steam 的 coop_beta 测试分支（构建 ID 27067449）。

切换方法：Steam 库里右键游戏 → 属性 → 测试版，选择 coop_beta。

在其他游戏版本上安装时，安装器会询问是否继续。游戏更新后如果有功能失效，进入对局时会提示一次，失效的具体内容写在游戏目录的 `BepInEx\LogOutput.log` 里。

## 功能

### 队友构筑面板

- 右侧显示队友的头像、血条、装备、魔卡、被动、诅咒、金币和碎片。
- 鼠标悬停或手柄选中图标，查看和原版样式一致的详细说明。
- 双方都装时，同步技能冷却、充能、连放、技能就绪提示和装备特效。
- 右侧头像旁会提示：队友加载中、队友已掉线、队友未安装插件、双方插件版本不一致。

完整的功能说明见 [docs/队友构筑面板-功能说明.md](docs/队友构筑面板-功能说明.md)。

### 队友转账

- **金币**：在商店房（道中/关底）走到 DPS 假人旁，长按交互键。
- **碎片**：靠近已进入锻造阶段的火盆（道中/关卡前），长按交互键。
- 方向键左右调 10、上下调 100（支持点击），再按一次交互键确认，Esc 取消。支持手柄。
- 战斗中和过门时不能转账。每次转出 10 的整数倍。

## 安装器会改动什么

- 首次安装前，把存档备份到「文档」文件夹下的 `Cinderia-Mod-Test-Backups`（面板）或 `Cinderia-WalletTransfer-Backups`（转账）。
- 游戏目录里还没有 BepInEx 5 时，安装包内附带的 [BepInEx 5.4.23.6](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6)，安装前会校验它和官方发布文件的 SHA-256 一致。
- 把插件放到 `BepInEx\plugins\` 下各自的文件夹。
- 不修改任何游戏原文件。安装过程不联网（只有在安装包里找不到 BepInEx 时，才会从 BepInEx 官方 GitHub 下载）。
- 插件运行时只通过 Steam 和同一个大厅里的队友通信，不连接其他服务器。

## 遇到问题

到 [Issues](../../issues) 提交，写清楚：

- 插件版本、是房主还是客机
- 在哪一关、做了什么、看到了什么，最好附截图
- 转账相关的问题：双方各双击转账包里的 `ExportLog.cmd`，把桌面上生成的 TXT 一起附上（SteamID 和本机路径会被自动隐去）

## 许可

本项目代码使用 [MIT 许可](LICENSE)。附带的 BepInEx 及其组件的许可见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

这是玩家自制的非官方模组，与游戏开发商无关。《灰烬之国》及其素材的版权归原开发商所有。

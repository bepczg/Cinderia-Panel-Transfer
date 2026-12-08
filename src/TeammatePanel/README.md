# 队友构筑面板 源码

把开发目录 `work/teammate-panel/` 里的源码放到这里：

- 放：`*.cs`、`*.csproj`（如果有）、编译脚本 `Build.ps1`
- 不放：编译出的 `*.dll`、`bin/`、`obj/`、任何从游戏里拷出来的 DLL 或反编译结果

上传前检查（用记事本或 VS Code 的「在文件中查找」搜索整个文件夹）：

1. 搜 `C:\Users`、你的 Windows 用户名：编译脚本里常写着本机路径，改成参数或相对路径
2. 搜 `7656119`：这是 SteamID 的开头，测试代码里如果写死了自己或队友的 ID，要删掉
3. 确认没有游戏的 `Assembly-CSharp.dll`、`FairyGUI`、`Mirror` 等文件混进来

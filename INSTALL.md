# 安装 FM27 Dynamic PA 0.5.33

支持范围为 Windows Steam 的 FM27 27.2（Steam build 27154886）。需要已安装并初始化 BepInEx 6 IL2CPP x64。在其他游戏版本上，插件会停用动态 PA 引擎。

## 手动安装或升级

1. 退出 FM27，备份生涯存档和旧版插件目录。
2. 下载 [0.5.33 压缩包](./FM27DynamicPA-0.5.33.zip)，用 [发行说明](./RELEASE.md) 中的 SHA-256 核对文件。
3. 解压，将其中的 `BepInEx` 文件夹合并到游戏目录。主 DLL 应位于 `BepInEx/plugins/FM27DynamicPA/FM27DynamicPA.dll`。如果 `BepInEx/plugins` 根目录还有同名主 DLL，请先将旧文件移出加载位置。
4. 如果你自定义过 `scouts/scouts.txt` 或 `scouts` 里的头像，合并时保留本机自定义文件。原 BepInEx 配置可以继续使用。
5. 开启游戏，进入已保存的生涯。按 **F3** 或双击悬浮球。可以在 `BepInEx/LogOutput.log` 核对 `Loading [FM27 Dynamic PA 0.5.33]`。

## PowerShell 安装

仓库自带 `install.ps1`。脚本会校验 ZIP，备份旧主 DLL，并保留自定义球探文件。

~~~powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1 -GameDir "D:\SteamLibrary\steamapps\common\Football Manager 27"
~~~

若安装包已下载，添加 `-PackagePath "D:\Downloads\FM27DynamicPA-0.5.33.zip"`。省略 `-GameDir` 时，脚本会检查常见 Steam 安装路径。

## 设置和排查

- F3 未打开时，检查是否进入已保存的生涯，以及 `ScoutTab` 是否启用。
- 只想观察时，游戏启动前在 `BepInEx/config/local.fm27.dynamic-pa.cfg` 设置 `EnableWrites = false`。
- 球员头像默认在本机 FM27 的 `graphics` 搜索。目录另设时可填写 `GraphicsRoot`。跨存档使用自建头像包时，头像配置必须使用该档分配的人物编号。
- 「显示悬浮球」默认开启，隐藏后 F3 仍可打开报告。「PA 提示动效」只控制正式提醒的入场，预览可独立播放。

卸载时退出游戏，移除 `BepInEx/plugins/FM27DynamicPA` 中本插件的主 DLL 和随包素材。要撤回既有的 PA 修改，使用安装前的存档备份。

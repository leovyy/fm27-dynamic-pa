# 构建与测试

构建在 Windows 上运行，需要 PowerShell 7、可用的 .NET 6 运行时，以及已安装的 FM27 和 BepInEx 6 IL2CPP（含 `BepInEx/interop`）。

~~~powershell
pwsh -NoProfile -File .\src\build.ps1 -GameDir "D:\SteamLibrary\steamapps\common\Football Manager 27"
~~~

默认写入 `dist/FM27DynamicPA.dll`。可用 `-Runtime` 指定 .NET 6 运行库路径，用 `-Output` 指定输出 DLL。工程从本机安装读取游戏接口程序集。

独立测试不需要启动游戏。

~~~powershell
pwsh -NoProfile -File .\tests\run.ps1
~~~

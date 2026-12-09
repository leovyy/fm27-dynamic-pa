# 源码

完整源码随 Release 包一起分发：

```text
https://github.com/leovyy/fm27-dynamic-pa/raw/main/FM27DynamicPA-0.5.1-repo-bundle.zip
```

解压后：

```text
src/DynamicPa.cs   # 插件主源码，0.5.1 / engine v2.4
src/build.ps1      # 可移植构建脚本
```

## 构建

需要：

- Windows x64
- .NET SDK 6.x 或更高（用于 Roslyn / 参考程序集）
- 已安装 FM27 + BepInEx 6 IL2CPP
- PowerShell 7（`pwsh`）

```powershell
pwsh -NoProfile -ExecutionPolicy Bypass -File .\src\build.ps1 `
  -GameDir "C:\Program Files (x86)\Steam\steamapps\common\Football Manager 27"
```

输出默认到 `dist\FM27DynamicPA.dll`。

## 说明

`DynamicPa.cs` 约 200 KB，GitHub 网页单文件纯文本上传有大小限制；源码放在源码包中，避免被截断。

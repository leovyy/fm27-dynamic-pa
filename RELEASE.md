# Release 0.5.1

## 下载

GitHub 仓库直链：

```text
https://github.com/leovyy/fm27-dynamic-pa/raw/main/FM27DynamicPA-0.5.1.zip
```

备用 CDN：

```text
https://aka.doubaocdn.com/s/B5RJ6ig92y
```

- 文件名：`FM27DynamicPA-0.5.1.zip`
- 大小：121,758 字节
- SHA256：`716D19548C73AB371A29B3147F18B85F4A4AF426105A8F5EAF388809BD65B668`

## 压缩包内容

```text
BepInEx/plugins/FM27DynamicPA/FM27DynamicPA.dll
BepInEx/plugins/FM27DynamicPA/scouts/scouts.txt
BepInEx/plugins/FM27DynamicPA/scouts/*.jpg
README.md
INSTALL.md
CHANGELOG.md
LICENSE
src/DynamicPa.cs
src/build.ps1
```

## 校验

PowerShell：

```powershell
Get-FileHash .\FM27DynamicPA-0.5.1.zip -Algorithm SHA256
```

输出应为：

```text
716D19548C73AB371A29B3147F18B85F4A4AF426105A8F5EAF388809BD65B668
```

## 源码包

`FM27DynamicPA-0.5.1-repo-bundle.zip` 含源码、文档、package 和安装脚本，适合想阅读/修改源码的人。

## 说明

- 内置 6 张球探头像为原创 AI 生成素材，随包分发；球员头像不随包附带，读取玩家本机头像包。
- 公开仓库不包含游戏本体、第三方头像包或用户存档。

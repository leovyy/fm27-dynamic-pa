# FM27 Dynamic PA（FM27 动态潜力引擎）

> 版本 **0.5.1** · 引擎 **v2.4** · 适用于 Football Manager 27（Steam 27.1，build 26797085 实测）
>
> 单机向 BepInEx 插件。根据球员当月联赛表现，对 PA（潜力上限）做小幅、可回撤的动态修正，并把结果做成 F7 收件箱里的球探邮件。

---

## 这是什么

FM 的 PA 通常是球探报告里的一个固定数字。这个插件让 PA 不再是“一次定终身”：

- 连续高光、高出同能力区间预期的年轻球员，会获得 **+1 / +2 / +3** 的小幅上调。
- 长期低于预期、且样本足够的球员，会触发 **水货重估**，下调 **-1 / -2**。
- 所有写入都有赛季帽、生涯帽、冷却、双向锁，避免一个赛季把 PA 刷到离谱。
- 每次变动都会生成一封“球探邮件”，在游戏内按 **F7** 打开收件箱阅读。

插件不修改游戏本体文件；PA 写入发生在存档数据中。**请先备份存档。**

## 0.5.1 主要更新

- **球员头像自动索引**：从 `我的文档\Sports Interactive\Football Manager 27\graphics` 递归查找 `face_<UID>.png`、`<UID>.png`、`face_<UID>_01.png` 等常见命名，支持 PNG/JPG/JPEG 和任意子目录。
- **不再写死电脑用户名**：自动识别“文档”目录；OneDrive 或自定义目录可在配置里填 `GraphicsRoot`。
- **多球探团队**：内置 6 位球探，各有姓名、职务、负责区域和头像；邮件列表与详情页都会显示具体球探，不再是匿名的“潜力评估组”。
- **内置球探头像**：6 张原创 AI 头像直接打包，换电脑安装后也能显示；也可以换成你自己的女职员包头像。
- **中文兜底字体**：没有安装 `FM27PersonalLife` 的电脑，F7 会用系统微软雅黑/黑体渲染中文，避免空白。
- 规则层沿用 0.5.0：样本置信度、收缩、确认档位、位置曲线、八叙事、水货重估、双向锁。

## 下载

**Release 0.5.1（推荐）**：[FM27DynamicPA-0.5.1.zip](https://github.com/leovyy/fm27-dynamic-pa/raw/main/FM27DynamicPA-0.5.1.zip)

- 大小：121,758 字节
- SHA256：`716D19548C73AB371A29B3147F18B85F4A4AF426105A8F5EAF388809BD65B668`
- 压缩包内已含 DLL、6 张球探头像、`scouts.txt` 和本说明文档。

> 仓库根目录已放 `FM27DynamicPA-0.5.1.zip`，可直接下载；CDN 镜像 [https://aka.doubaocdn.com/s/B5RJ6ig92y](https://aka.doubaocdn.com/s/B5RJ6ig92y) 作为备用。`install.ps1` 默认走 GitHub 直链，也可用 `-PackageUrl` 换地址，或按文末“从源码构建”自己编译。

## 快速安装

> 详细到每一步的版本见 **[INSTALL.md](INSTALL.md)**。普通玩家建议直接看 INSTALL。

1. **先装 BepInEx 6（IL2CPP x64）**。本插件在 `BepInEx 6.0.0-be.791` 上实测；不要用 Mono 版。
2. 关闭游戏。
3. 下载 [Release 0.5.1](https://github.com/leovyy/fm27-dynamic-pa/raw/main/FM27DynamicPA-0.5.1.zip) 并解压；或下载本仓库后在根目录运行 `install.ps1`（脚本会自动下载并校验 Release 包）：
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1 -GameDir "D:\SteamLibrary\steamapps\common\Football Manager 27"
   ```
   不传 `-GameDir` 时会尝试常见 Steam 路径。
4. 把解压出来的 `BepInEx\plugins\FM27DynamicPA` 整个文件夹复制到游戏根目录的 `BepInEx\plugins\` 下。
   - 正确：`...\Football Manager 27\BepInEx\plugins\FM27DynamicPA\FM27DynamicPA.dll`
   - 不要再在 `plugins\` 根目录放一份同名 DLL，否则日志会出现重复版本提示。
5. 启动游戏，进入任意存档。
6. 看 `BepInEx\LogOutput.log`，出现下面两行即加载成功：
   ```text
   Loading [FM27 Dynamic PA 0.5.1]
   Dynamic PA 0.5.1 (engine v2.4) loaded.
   ```
7. 游戏内按 **F7** 打开收件箱，**F7 / Esc** 关闭。

## F7 收件箱

- 左栏：全部 / 上调 / 下调 / 未读；按日期分组，支持日期、变动、PA 排序。
- 右栏：球探头像、球探姓名与职务、球员头像、PA 变动、证据（场次/分钟/置信度）、正文、建议条和报告卡。
- 邮件数据来自 `BepInEx\config` 同级的 outbox JSONL；没有评估记录时左栏会提示“没有符合条件的邮件”。

## 球员头像怎么读

插件只读，不写 `graphics`。默认根目录：

```text
C:\Users\<你的用户名>\Documents\Sports Interactive\Football Manager 27\graphics
```

会自动扫描 `graphics` 下的子目录，优先找：

```text
face_<UID>.png / .jpg / .jpeg
face_<UID 补足 9 位>.png / .jpg / .jpeg
<UID>.png / .jpg / .jpeg
face_<UID>_01.png
face_<UID>_1.png
```

所以常见的 Megapack、`players\2.nv`、`faces\...`、自建头像包都能直接命中，不需要改文件名。

如果“文档”被 OneDrive 接管，或你把头像包放在别的盘：

1. 打开 `BepInEx\config\local.fm27.dynamic-pa.cfg`
2. 找到 `GraphicsRoot =`
3. 填**实际的 graphics 目录**，例如：
   ```ini
   GraphicsRoot = D:\FM27\graphics
   ```
4. 重启游戏。插件在一次游戏进程内会缓存 UID→文件路径；新加头像后重启即可。

> 球员头像来自你本机已安装的头像包。本仓库不附带任何球员头像，避免再分发第三方版权素材。

## 球探团队

内置 6 位球探，配置文件在：

```text
BepInEx\plugins\FM27DynamicPA\scouts\scouts.txt
```

格式（UTF-8，每行一位）：

```text
姓名|职务|负责区域|头像文件名
沈岚|首席球探|东亚|shen_lan.jpg
林知夏|区域球探|中国|lin_zhixia.jpg
```

- 想加第 7 位球探：复制一行，改姓名/职务/区域/头像文件名即可。
- 头像放在 `scouts` 目录，建议 256×256 正方形 JPG/PNG。
- 邮件会按球员 UID 稳定分配球探；同一名球员的邮件保持同一位球探，方便形成“谁在跟这名球员”的连续感。
- 内置 6 张头像是原创 AI 生成，随包分发；想换成女职员包的头像，直接把图片复制进 `scouts` 并改 `scouts.txt` 即可。请不要把没有公开再分发授权的第三方头像包上传到公开仓库。

## 常用配置

配置文件首次启动自动生成：

```text
BepInEx\config\local.fm27.dynamic-pa.cfg
```

| 键 | 默认 | 说明 |
|---|---:|---|
| `Enabled` | true | 总开关 |
| `EnableWrites` | true | false = 只评估、不写 PA |
| `OnlyManagedClub` | false | true = 只处理自己执教的球队 |
| `MaxWritesPerRun` | 300 | 单次评估最多写入数 |
| `MaxGainPerSeason` | 4 | 赛季上涨硬帽 |
| `MaxLossPerSeason` | 2 | 赛季下调硬帽 |
| `CareerMaxGain` | 15 | 生涯累计上涨硬帽 |
| `CooldownDays` | 60 | 同一球员两次写入的冷却（天） |
| `ScoutReadLimit` | 300 | F7 最多读取的邮件条数 |
| `GraphicsRoot` | 空 | 球员头像根目录；留空自动找“文档” |

规则细节和默认门槛见 [`docs/规则说明.md`](docs/规则说明.md)。

## 目录结构

```text
FM27DynamicPA/
├─ FM27DynamicPA.dll
└─ scouts/
   ├─ scouts.txt
   ├─ shen_lan.jpg
   ├─ lin_zhixia.jpg
   ├─ gu_qinghe.jpg
   ├─ tang_ruoning.jpg
   ├─ xu_man.jpg
   └─ su_nian.jpg
```

游戏内完整路径：

```text
Football Manager 27\
└─ BepInEx\
   ├─ plugins\
   │  └─ FM27DynamicPA\
   │     ├─ FM27DynamicPA.dll
   │     └─ scouts\...
   └─ config\
      └─ local.fm27.dynamic-pa.cfg
```

## 从源码构建（可选）

需要：

- Windows x64
- .NET SDK 6.x（或能提供 .NET 6 参考程序集与 Roslyn 的 SDK）
- 已安装 FM27 + BepInEx 6 IL2CPP

```powershell
# 在仓库根目录（需要 PowerShell 7）
pwsh -NoProfile -ExecutionPolicy Bypass -File .\src\build.ps1 `
  -GameDir "C:\Program Files (x86)\Steam\steamapps\common\Football Manager 27"
```

输出默认到 `dist\FM27DynamicPA.dll`。普通玩家不需要构建，直接用 Release 包即可。

## 升级 / 卸载

**升级**：关闭游戏 → 备份旧 `BepInEx\plugins\FM27DynamicPA` → 覆盖新文件夹 → 启动。配置和存档不受影响。

**卸载**：关闭游戏 → 删除 `BepInEx\plugins\FM27DynamicPA` → 如不再使用，删除 `BepInEx\config\local.fm27.dynamic-pa.cfg`。已经写入存档的 PA 不会自动回滚；需要回滚请用安装前的存档备份。

## 故障排查

| 现象 | 处理 |
|---|---|
| 日志没有 `Dynamic PA` | 确认 BepInEx 是 **6.x IL2CPP x64**，不是 Mono；确认 DLL 在 `plugins\FM27DynamicPA\` 下 |
| 日志出现 `Skipping ... newer version exists` | `plugins\` 根目录和子目录各有一份 DLL；删掉根目录那份，只留子目录 |
| F7 没反应 | 确认游戏内没有其他窗口占用 F7；看日志是否有 `球探窗口已打开`；确认 `ScoutTab=true` |
| 中文空白/方块 | 0.5.1 已加系统字体兜底；若仍空白，安装 `FM27PersonalLife` 或确认系统有微软雅黑 |
| 球员头像是首字/“评” | 头像包未安装、UID 不匹配，或 `GraphicsRoot` 填错；看日志 `DYNAMIC PA FACE: graphics=... dirs=...` |
| 球探只有首字 | `scouts` 目录没跟着 DLL 一起复制，或 `scouts.txt` 编码不是 UTF-8 |
| 换电脑后头像不显示 | 确认新电脑的“文档”路径；OneDrive 用户请在 `GraphicsRoot` 填实际路径 |

## 免责声明

- 本项目是非官方单机 mod，与 Sports Interactive / SEGA 无关。
- 使用前请备份存档；PA 写入是不可逆的存档修改（可用备份回滚）。
- 代码以 MIT 协议开源；内置球探头像为原创 AI 生成素材，可随本项目一起分发。第三方头像包、游戏本体、数据库文件不在本项目授权范围内。

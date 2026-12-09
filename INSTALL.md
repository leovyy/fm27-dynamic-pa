# 安装教程（FM27 Dynamic PA 0.5.1）

本文按“从零开始”的顺序写。只要照做，正常情况下 10 分钟内可以进游戏按 F7。

> 适用：Football Manager 27 Steam 版，Windows 10/11 x64。
>
> 本插件是 **BepInEx 6 IL2CPP** 插件，不是普通 `.fmf` 数据包，也不是皮肤。

---

## 0. 先做三件事

1. **备份存档**：`文档\Sports Interactive\Football Manager 27\games` 整个文件夹复制一份。
2. **确认游戏能正常启动**：先不进存档，确认 FM27 本体没问题。
3. **准备解压工具**：Windows 自带资源管理器即可；7-Zip 也行。

---

## 1. 找到游戏根目录

Steam → 库 → 右键 `Football Manager 27` → 管理 → 浏览本地文件。

正常路径类似：

```text
C:\Program Files (x86)\Steam\steamapps\common\Football Manager 27
```

如果你把游戏装在 D 盘，就在 D 盘对应的 `steamapps\common\Football Manager 27`。

下面统一把这个目录叫 **游戏根目录**。

---

## 2. 安装 BepInEx 6（IL2CPP x64）

> 已经装过 BepInEx 6 的可以跳到第 3 步；装的是 BepInEx 5 / Mono 版的必须换掉。

### 2.1 下载

打开 BepInEx 官方构建页：

```text
https://builds.bepinex.dev/projects/bepinex_be
```

选择 **BepInEx 6.0.0-be.791（或更新的 6.x）IL2CPP x64** 包。文件名通常类似：

```text
BepInEx_win_x64_6.0.0-be.791_xxxxxxxx.zip
```

不要选 `Mono`，不要选 `x86`。FM27 是 64 位 IL2CPP 游戏。

### 2.2 解压到游戏根目录

把压缩包里的这些东西**直接解压到游戏根目录**（不是 `plugins` 里）：

```text
Football Manager 27\
├─ BepInEx\
├─ winhttp.dll
└─ doorstop_config.ini
```

解压后检查：

```text
Football Manager 27\BepInEx\core\BepInEx.Core.dll
```

存在即说明 BepInEx 文件放对了。

### 2.3 第一次启动

启动游戏，等到主菜单，然后正常退出。

检查：

```text
Football Manager 27\BepInEx\LogOutput.log
```

日志存在，且没有大段红色报错，说明 BepInEx 工作正常。

> 如果游戏打不开：先确认 `winhttp.dll` 和 `doorstop_config.ini` 在游戏根目录；再确认没有杀毒软件拦截 `winhttp.dll`。

---

## 3. 安装本 Mod

**Release 0.5.1 下载**：

```text
https://github.com/leovyy/fm27-dynamic-pa/raw/main/FM27DynamicPA-0.5.1.zip
```

SHA256：

```text
716D19548C73AB371A29B3147F18B85F4A4AF426105A8F5EAF388809BD65B668
```

### 方式 A：使用 Release 压缩包（推荐）

1. 关闭游戏。
2. 下载上面的 `FM27DynamicPA-0.5.1.zip`。
3. 解压后应该看到：
   ```text
   BepInEx\plugins\FM27DynamicPA\FM27DynamicPA.dll
   BepInEx\plugins\FM27DynamicPA\scouts\...
   ```
4. 把整个 `FM27DynamicPA` 文件夹复制到：
   ```text
   Football Manager 27\BepInEx\plugins\
   ```
5. 最终必须是：
   ```text
   Football Manager 27\BepInEx\plugins\FM27DynamicPA\FM27DynamicPA.dll
   ```
   而不是：
   ```text
   Football Manager 27\BepInEx\plugins\FM27DynamicPA.dll
   ```

### 方式 B：使用仓库里的 `install.ps1`（自动下载 + 校验）

`install.ps1` 会优先使用本地 `package`；如果只下载了仓库文本，它会自动从上面的 Release 地址下载 zip、校验 SHA256，再复制 DLL 和 6 张球探头像。

1. 下载整个仓库（Code → Download ZIP）并解压。
2. 在仓库根目录打开 PowerShell。
3. 执行：
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1 -GameDir "C:\Program Files (x86)\Steam\steamapps\common\Football Manager 27"
   ```
   如果游戏在 D 盘，把 `-GameDir` 换成你的实际路径。
4. 脚本会：
   - 检查 `BepInEx\core\BepInEx.Core.dll`；
   - 没有本地 package 时自动下载并校验 Release zip；
   - 复制 DLL 和 6 张球探头像；
   - 复制到 `BepInEx\plugins\FM27DynamicPA\`；
   - 如果发现 `plugins\FM27DynamicPA.dll` 这个旧的顶层文件，会改名备份，避免重复加载。
5. 如果 Release 链接失效，可以换镜像：
   ```powershell
   .\install.ps1 -PackageUrl "你的新下载地址" -ExpectedSha256 "对应的 SHA256"
   ```

### 3.1 检查有没有重复 DLL

打开：

```text
Football Manager 27\BepInEx\plugins\
```

正确状态是**只有一个** `FM27DynamicPA` 文件夹，里面一份 DLL。

如果同时存在：

```text
plugins\FM27DynamicPA.dll
plugins\FM27DynamicPA\FM27DynamicPA.dll
```

删掉（或改名备份）顶层那份。否则日志会出现：

```text
Skipping [FM27 Dynamic PA 0.5.1] because a newer version exists
```

---

## 4. 第一次进游戏

1. 启动 FM27。
2. 进入一个存档（建议先用不重要/已备份的存档测试）。
3. 打开：
   ```text
   Football Manager 27\BepInEx\LogOutput.log
   ```
4. 搜索 `Dynamic PA`，应看到：
   ```text
   Loading [FM27 Dynamic PA 0.5.1]
   Dynamic PA 0.5.1 (engine v2.4) loaded.
   ```
5. 游戏内按 **F7**。应出现居中的“收件箱”窗口。
6. 按 **F7** 或 **Esc** 关闭。

如果日志有加载行但 F7 没反应，先看第 8 节。

---

## 5. 配置球员头像目录

### 5.1 默认情况

插件默认读取：

```text
C:\Users\<你的用户名>\Documents\Sports Interactive\Football Manager 27\graphics
```

头像包正常安装在这个目录下即可，不需要额外配置。

插件会递归扫描子目录，识别：

```text
face_<UID>.png / .jpg / .jpeg
face_<UID 补足 9 位>.png / .jpg / .jpeg
<UID>.png / .jpg / .jpeg
face_<UID>_01.png
face_<UID>_1.png
```

### 5.2 OneDrive / 自定义目录

如果你的“文档”在 OneDrive：

```text
C:\Users\<你的用户名>\OneDrive\Documents\Sports Interactive\Football Manager 27\graphics
```

或者头像包在 D 盘：

1. 打开：
   ```text
   Football Manager 27\BepInEx\config\local.fm27.dynamic-pa.cfg
   ```
2. 找到：
   ```ini
   GraphicsRoot =
   ```
3. 填**graphics 文件夹的完整路径**：
   ```ini
   GraphicsRoot = C:\Users\你的用户名\OneDrive\Documents\Sports Interactive\Football Manager 27\graphics
   ```
4. 保存，重启游戏。

注意：填到 `graphics` 这一层，不要填到 `players`，也不要填到某个具体头像包文件夹。

### 5.3 为什么头像还是首字/“评”

按顺序排查：

1. 头像文件是不是 `face_<UID>.png`？UID 必须和游戏内球员 UID 一致。
2. `GraphicsRoot` 是否指向了真实的 `graphics` 目录。
3. 头像包是不是刚加进去？插件在一个游戏进程内缓存路径，**重启游戏**后再看。
4. 看日志：
   ```text
   DYNAMIC PA FACE: graphics=... dirs=...
   ```
   `dirs=0` 说明根本没找到目录；`dirs` 有数字但头像不显示，说明文件名/UID 不匹配。

---

## 6. 配置球探团队

目录：

```text
Football Manager 27\BepInEx\plugins\FM27DynamicPA\scouts\
```

文件：

```text
scouts.txt
```

格式：

```text
姓名|职务|负责区域|头像文件名
```

默认 6 位：

```text
沈岚|首席球探|东亚|shen_lan.jpg
林知夏|区域球探|中国|lin_zhixia.jpg
顾清禾|青年球探|欧洲|gu_qinghe.jpg
唐若宁|技术球探|南美|tang_ruoning.jpg
许蔓|门将球探|欧洲|xu_man.jpg
苏念|数据球探|全球|su_nian.jpg
```

想增加球探：

1. 把一张 256×256 的 JPG/PNG 放进 `scouts`。
2. 在 `scouts.txt` 末尾加一行：
   ```text
   你的球探名|你的职务|负责区域|你的头像.jpg
   ```
3. 保存为 **UTF-8**，重启游戏。

邮件列表和详情页都会显示具体姓名；同一名球员的邮件会稳定分配给同一位球探。

> 内置 6 张头像是原创 AI 生成，随包分发。想换成女职员包的头像，直接把图片复制进 `scouts` 并改 `scouts.txt` 即可；公开上传前请确认你有该头像包的再分发授权。

---

## 7. F7 收件箱怎么用

- **F7**：打开 / 关闭。
- **Esc**：关闭。
- 左栏顶部：全部 / 上调 / 下调 / 未读。
- 左栏工具条：日期 ↓ / 变动 ↓ / PA ↓ / PA ↑。
- 点一封邮件：右栏显示球探头像、姓名、球员卡、PA 变动、证据、正文、建议条。
- 如果没有邮件：说明当前存档还没有月度评估记录，或 `OutboxDir` 指向的目录为空。先让游戏内时间推进一个月，并确认评估已运行。

---

## 8. 常见问题

### 8.1 日志没有 `Dynamic PA`

- BepInEx 版本不对：必须是 **6.x IL2CPP x64**。
- DLL 位置不对：必须在 `BepInEx\plugins\FM27DynamicPA\` 下。
- 游戏没真正启动到 BepInEx 加载阶段：看 `LogOutput.log` 是否有 BepInEx 自己的启动行。
- 杀毒软件把 DLL 隔离了：检查杀毒软件隔离区。

### 8.2 日志有 `Skipping ... newer version exists`

顶层和子目录各有一份 DLL。删掉：

```text
BepInEx\plugins\FM27DynamicPA.dll
```

只保留：

```text
BepInEx\plugins\FM27DynamicPA\FM27DynamicPA.dll
```

### 8.3 F7 没反应

1. 看日志有没有：
   ```text
   DYNAMIC PA UI: 球探窗口已打开
   ```
2. 确认配置：
   ```ini
   ScoutTab = true
   ```
3. 确认没有其他 mod 占用 F7。
4. 如果日志有异常，把 `LogOutput.log` 里 `Dynamic PA` 附近 30 行发出来排查。

### 8.4 中文空白 / 方块

0.5.1 已经加了系统字体兜底：

- 优先使用 `FM27PersonalLife` 的 UI 字体（如果装了）；
- 没有的话使用系统 `Microsoft YaHei UI` / `Microsoft YaHei` / `SimHei` 等。

如果仍然空白：

- 确认 Windows 安装了中文语言包/微软雅黑；
- 或者安装 `FM27PersonalLife` 插件（F7 会复用它同款字体）。

### 8.5 球员头像不显示

见第 5.3 节。最常见原因是 `GraphicsRoot` 填错，或 UID 对不上。

### 8.6 球探只显示“球”字

`scouts` 文件夹没有跟 DLL 一起复制，或者 `scouts.txt` 不是 UTF-8。检查：

```text
BepInEx\plugins\FM27DynamicPA\scouts\shen_lan.jpg
```

是否存在。

### 8.7 换电脑后不能用的

按这份教程在新电脑重装：

1. 装 BepInEx 6 IL2CPP x64；
2. 复制 `BepInEx\plugins\FM27DynamicPA`；
3. 按新电脑的“文档”路径设置 `GraphicsRoot`；
4. 重启游戏。

插件本身不依赖 `C:\Users\28157` 这类写死路径。

---

## 9. 升级与卸载

### 升级

1. 关闭游戏。
2. 备份：
   ```text
   BepInEx\plugins\FM27DynamicPA
   ```
3. 用新版本整个文件夹覆盖。
4. 启动游戏，确认日志版本号。

配置 `local.fm27.dynamic-pa.cfg` 会保留；新增键会自动补上。

### 卸载

1. 关闭游戏。
2. 删除：
   ```text
   BepInEx\plugins\FM27DynamicPA
   ```
3. 如不再使用，删除：
   ```text
   BepInEx\config\local.fm27.dynamic-pa.cfg
   ```
4. 已经写入存档的 PA 不会自动恢复；要回滚请用安装前的存档备份。

---

## 10. 最短检查清单

- [ ] 游戏根目录有 `BepInEx\core\BepInEx.Core.dll`
- [ ] `BepInEx\plugins\FM27DynamicPA\FM27DynamicPA.dll` 存在
- [ ] `BepInEx\plugins\FM27DynamicPA\scouts\scouts.txt` 存在
- [ ] `plugins\FM27DynamicPA.dll` 顶层旧文件已删除
- [ ] 日志出现 `Dynamic PA 0.5.1 (engine v2.4) loaded.`
- [ ] 游戏内 F7 能打开收件箱
- [ ] 头像包在 `Documents\Sports Interactive\Football Manager 27\graphics`
- [ ] 已备份存档

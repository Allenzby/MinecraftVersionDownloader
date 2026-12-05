# Minecraft 版本下载器

一个 Windows 小工具，用来自动下载并安装 Minecraft 的完整游戏文件。
界面和流程模仿旧版 PCL 的「下载 → 安装版本」，**只负责下载安装，登录和启动继续用 PCL**。

- 单文件 `MinecraftDownloader.exe`，约 220 KB（含多尺寸图标），免安装
- 使用 Windows 自带的 .NET Framework 4.8，不需要装 Java SDK、Python 或任何运行库
- 不写注册表、不装服务、不开机自启、不后台常驻
- 不破解、不绕过正版验证，只从 Mojang 官方或公开镜像下载

## 下载

到 [Releases](https://github.com/Allenzby/MinecraftVersionDownloader/releases) 下载最新的 `MinecraftDownloader.exe`，双击即用。
Windows 10 / 11 自带 .NET Framework 4.8，不需要另外安装任何东西。

## 快速使用

1. 双击 `dist\MinecraftDownloader.exe`
2. 第一行：选版本类型（正式版 / 快照 / 全部）和具体游戏版本，默认自动选中最新正式版
3. 第二行：选**加载器**（原版 / Fabric / Forge / NeoForge）和**加载器版本**
   - 选「原版」时加载器版本显示 `—`，就是纯原版
   - 选其他加载器后，会自动列出这个游戏版本能用的所有版本，默认「自动（最新）」
4. 第三行：附加组件，随加载器自动切换
   - 原版 / Forge → OptiFine（高清修复）
   - Fabric → Fabric API
   - NeoForge → 无（官方生态里没有对应的 OptiFine）
5. 选择安装目录，默认 `D:\mc\.minecraft`
   - 点「浏览…」打开的是资源管理器风格的文件夹窗口，能新建文件夹、直接粘贴路径
   - 想直接装进现有 PCL 目录也可以，指向那个 `.minecraft` 即可
   - 已有文件校验一致会跳过，不会覆盖存档，也不会删版本
6. 点「开始安装」，等进度条走完
7. 在 PCL 里把游戏目录指向这个文件夹，选版本启动（Fabric/Forge/NeoForge 要选带加载器名字的那个版本）

### 版本隔离

右上角「版本隔离」默认勾选，和 PCL 的版本隔离保持一致：

| | 勾选（默认） | 不勾选 |
|---|---|---|
| Fabric API / mods | `versions\<版本名>\mods\` | `.minecraft\mods\` |
| 适合 | 每个版本一份模组、互不干扰（PCL 默认） | 多版本共用一个模组列表 |

注意：PCL 开了版本隔离而这里没勾（或反过来），Fabric API 会放错位置，游戏里就不会加载。
两种模式在 PCL 的「设置 → 启动 → 版本隔离」里能看到当前选择。

> 玩游戏仍然需要正版账号。本工具不涉及登录、授权，也不提供离线登录。

## 它会下载什么

以 26.2 为例（自检实测数据）：

| 内容 | 大小 / 数量 |
|---|---|
| 版本 JSON | 约 51 KB |
| 游戏本体 `26.2.jar` | 37.4 MB |
| 依赖库（Windows 过滤后） | 88 个，含 23 个 Windows 原生库 |
| 资源索引 `32.json` | 586 KB，5057 个对象 |
| 资源文件（贴图、音效、语言等） | 约 460 MB |

安装完成后是标准 `.minecraft` 结构，PCL、HMCL 等启动器都能直接识别：

```
<安装目录>/
├─ versions/
│  └─ 26.2/
│     ├─ 26.2.json
│     ├─ 26.2.jar
│     ├─ natives/            # 从原生库 jar 解压出的 dll（平铺）
│     └─ mods/               # 版本隔离时，这个版本的模组放这里
├─ libraries/                 # 依赖库
├─ assets/
│  ├─ indexes/                # 资源索引
│  ├─ objects/                # 按 SHA1 前两位分目录的资源
│  └─ log_configs/            # 日志配置
└─ runtime/                   # 本工具不写这里；启动器自己管理 Java
```

## 模组加载器

选好游戏版本后，第二行就是加载器。四种选项：

| 加载器 | 安装方式 | 生成版本目录 | 附加组件 |
|---|---|---|---|
| 原版 | 纯下载 + SHA1 校验 | `26.2/` | OptiFine |
| Fabric | 纯下载官方 profile 和依赖库 | `1.21.10-Fabric 0.18.1/` | Fabric API |
| Forge | 下载官方 installer，调用本机 Java 静默安装 | `1.20.1-Forge_47.4.10/` | OptiFine |
| NeoForge | 下载官方 installer，调用本机 Java 静默安装 | `1.21.1-NeoForge_21.1.265/` | 无 |

版本文件夹命名和 PCL 一致：`<游戏版本>-Fabric <loader版本>`、
`<游戏版本>-Forge_<版本>`、`<游戏版本>-NeoForge_<版本>`。

说明：

- **加载器版本**下拉里，`自动（最新）` 等于列表第一项；也可以自己挑旧版本
- **版本被 PCL 改过名也没关系**：如果 `versions\26.2` 已经变成了「26.2 投影工坊服务器」
  这类名字，Fabric 会直接把那个还存在的版本当成父版本，不会去指向不存在的 `versions\26.2`；
  如果那个版本里已经带了 Fabric，工具会直接复用它，只把 Fabric API 放进它的 `mods`
- **Fabric API** 会自动过滤出与当前游戏版本匹配的版本，按「版本隔离」开关放进
  `versions\<版本名>\mods\`（默认）或 `.minecraft\mods\`；
  装新版本时旧的 `fabric-api-*.jar` 会先挪到 `.mcdl-backup`，避免重复加载
- Forge / NeoForge 安装完成后，会在生成的版本文件夹里建好 `mods`（版本隔离时），
  你自己的模组直接丢进去就行
- **Forge / NeoForge** 用的是官方 installer，安装前工具会先从镜像把安装器要用的库
  预下载好（NeoForge 的安装器不认镜像参数，会死磕官方 maven），再执行
  `java -jar <installer>.jar --installClient <安装目录>`；
  个别库下载失败时会再自动补一次，最多 3 轮
- 安装器输出会实时写进日志窗，进度条可能停在某个阶段较久（它在补库、打补丁），这是正常的
- 安装器需要 `launcher_profiles.json`（正版启动器生成的文件）。目录里没有时工具会补一个最小骨架，
  已有的同名文件绝不修改
- 安装器依赖先预下载：读取 installer.jar 里的 `version.json` / `install_profile.json`，
  只下缺少的库，走镜像
- 安装器下载库时如果还有文件超时，工具会从 Maven 自动补齐缺失的库再重试，最多 3 轮；
  单轮超过 20 分钟会强制结束，避免一直卡住
- 安装器装完只新增版本目录和库文件，同样不碰存档和 `mods` 里你自己的模组

### OptiFine（高清修复）

OptiFine 官方只提供图形安装器，没有静默参数，所以是**半自动**：

1. 工具按游戏版本列出可用的 OptiFine 版本（已过滤掉 preview 预览版）
2. 下载官方安装器到临时目录
3. 用匹配的 Java 自动打开安装器
4. 你在窗口里点一次 **Install**，选 client，装完 PCL 里会多一个 OptiFine 版本

OptiFine 只支持原版和 Forge，不支持 Fabric / NeoForge，所以选那两个加载器时第三行不会出现它。

## Java 要求（Forge / NeoForge 需要）

Forge / NeoForge 的安装器是个 Java 程序，必须本机有 Java 才能跑。工具会读
版本 JSON 里的 `javaVersion.majorVersion`，然后从下面这些位置挑一个**满足要求的最低大版本**：

- `<安装目录>\runtime\*\bin\javaw.exe`
- `%APPDATA%\.minecraft\runtime\*\bin\javaw.exe`
- `JAVA_HOME`、`PATH`
- 常见 JDK 安装位置下一级目录里的 `bin\javaw.exe`：
  `%ProgramFiles%\Java`、`%ProgramFiles%\Eclipse Adoptium`、`%ProgramFiles%\Microsoft`、
  `%ProgramFiles%\Zulu`、`%ProgramFiles%\BellSoft`、`%ProgramFiles%\Amazon Corretto`、
  `%ProgramFiles(x86)%\Java`、`%LOCALAPPDATA%\Programs\Java`、`%USERPROFILE%\.jdks`

也就是说，从官网 / winget / 微软商店装的 JDK，即使没加进 `PATH`，也能被找到。

参考：1.21.1 需要 Java 21，26.x 需要 Java 25，1.20.1 需要 Java 17，1.16.5 及更早需要 Java 8。
找不到会直接报错并提示需要哪个大版本，不会硬跑。
如果只有更高版本的 Java（例如要 Java 8 但只有 17），工具会用高版本试一下，并在日志里
提示「若安装器报错，可先用 PCL 装好对应 Java」（PCL 设置 → Java → 自动安装）。

## 下载源

| 选项 | 行为 |
|---|---|
| 自动（默认） | 先走 Mojang 官方；失败或校验不过时自动切 BMCLAPI 镜像 |
| 仅官方源 | 只用 Mojang 官方，不切镜像 |
| 仅 BMCLAPI 镜像 | 全部走 `bmclapi2.bangbang93.com` |

注意：BMCLAPI 返回的版本 JSON 里，库和资源的 URL 仍指向官方地址，
所以本工具会自己把 `libraries.minecraft.net` 和 `resources.download.minecraft.net`
改写成镜像地址，不是简单换个 JSON 地址。

## 会不会覆盖我已有的东西

只写这几个目录：`versions`、`libraries`、`assets`，以及模组目录
（版本隔离时是 `versions\<版本名>\mods`，否则 `.minecraft\mods`）。
装 Forge / NeoForge 时如果目录里没有 `launcher_profiles.json`，会补一个最小的（已有则不碰）。
存档（`saves`）、自己的模组、资源包、光影、`options.txt`、截图、日志一概不碰，
也不会删除任何目录。

具体规则：

- 已有同名文件且和官方 SHA1 一致 → 直接跳过，不重写（重复安装很快，也安全）
- 已有同名文件但校验不符（下载残缺、被改过）→ 先把旧文件挪到
  `<安装目录>\.mcdl-backup\时间戳\` 保留原路径，再放官方文件
- 每次安装结束，日志会写明「跳过多少个、替换多少个」，以及备份位置
- 原生库解压到 `versions\<版本>\natives`，已存在且大小一致的 dll 不会重写
- 备份目录可以随时手动删掉，不影响游戏

## 可靠性设计

- 每个文件先写 `.part`，下载完成并校验后才改名，中途断掉不会留下半个 jar
- 有 SHA1 的文件逐个校验；校验不过自动重试，第 2 次起改用镜像
- 已存在且 SHA1 / 大小一致的文件直接跳过，重复安装很快
- 依赖库 8 线程、资源 16 线程并发下载
- 失败重试 3 次，并且镜像 / 官方交替尝试，避免一直撞同一个坏节点
- 单个请求的超时按文件大小自动调整：小文件约 1.5 分钟就放弃换源，大文件最多 5 分钟，
  不会因为一个卡死的连接拖住整个安装
- 取消按钮可以随时中断，已下载完成的文件保留，下次继续

## 关于 Java

本工具**不下载 Java 运行时**，只用本机已有的 Java：

- 界面上会列出检测到的所有 Java 大版本（例如「已检测到 Java 25、17」），
  鼠标停在这一行能看到每个 Java 的版本和完整路径（只认「有一个就行」，不显示哪个更合适）
- 原版 / Fabric 安装完全不需要 Java，只是下载文件
- Forge / NeoForge 安装器需要 Java，挑选规则见上面「Java 要求」一节
- 界面上的「已检测到 Java」只表示找到了，是否满足当前游戏版本以安装日志为准

26.2 需要 `java-runtime-epsilon`（Java 25）。如果本地没有，PCL 通常会自动下载；
本工具的日志里也会提示「本地未安装，启动器会自行处理」。
如果启动器没有自动处理，在 PCL 设置里指定 Java 路径即可。

## 设置保存位置

```
%APPDATA%\MinecraftDownloader\settings.ini
```

只记录上次的安装目录、版本类型、下载源。
删掉这个文件就恢复默认，不会影响游戏目录。

## 源码与构建

```
mcdownloader/
├─ src/
│  ├─ Models.cs            # 版本清单 / 版本 JSON / 资源索引 / Fabric 数据模型
│  ├─ Downloader.cs        # 下载流水线、规则过滤、镜像改写、SHA1、重试
│  ├─ MainForm.cs          # WinForms 界面
│  └─ Program.cs           # 入口
├─ tests/SelfTest.cs       # 自检 + 完整安装测试
├─ tools/make-icon.ps1     # 生成多尺寸图标
├─ app.ico                 # 程序图标（16/20/24/32/40/48/64/128/256）
├─ app.manifest            # 高 DPI、免管理员权限
├─ build.ps1               # 用系统自带 csc.exe 编译
└─ dist/
   ├─ MinecraftDownloader.exe
   └─ selftest.exe
```

重新编译（不需要装 Visual Studio）：

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

重新生成图标（改完 `tools\make-icon.ps1` 里的颜色/形状后运行）：

```powershell
powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1
```

图标是脚本画出来的，不依赖任何设计软件；`app.ico` 内含 16 到 256 共 9 个尺寸。

编译并运行自检：

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1 -SelfTest
```

自检只下载约 1 MB 验证清单、依赖库、资源索引、Fabric 和小文件 SHA1，
**不会安装完整游戏，也不会启动游戏**。

完整安装测试（示例，装到临时目录）：

```powershell
# 原版
.\dist\selftest.exe --install 1.21.1 "$env:TEMP\mcdl_install_test"

# Fabric（第 4 个参数是加载器，第 5 个是加载器版本，可省略）
.\dist\selftest.exe --install 1.21.1 "$env:TEMP\mcdl_install_test" fabric 0.16.9

# Forge / NeoForge
.\dist\selftest.exe --install 1.21.1 "$env:TEMP\mcdl_install_test" forge 52.1.21
.\dist\selftest.exe --install 1.21.1 "$env:TEMP\mcdl_install_test" neoforge 21.1.265

# 只测 OptiFine 安装器下载（不打开 GUI、不安装）
.\dist\selftest.exe --optifine 1.21.1
```

该模式会真的走完整安装流程并核对每个文件，但同样不会启动游戏。
测试完记得删掉临时目录。

## 给别人用 / 换台电脑

可以直接把 `dist\MinecraftDownloader.exe` 单个文件拷给别人，不需要带源码、配置或 DLL。

- **路径无所谓**：exe 放在桌面、U 盘、任何文件夹都能运行；实测放在带中文和空格的路径下正常
- **安装目录**：可以选任意位置，中文、空格都没问题（已实测完整安装）
- **默认目录**：如果电脑有 D 盘，默认 `D:\mc\.minecraft`；没有 D 盘则默认 `%APPDATA%\.minecraft`。都能手动改
- **设置不跟着 exe 走**：保存在当前 Windows 用户的 `%APPDATA%\MinecraftDownloader\settings.ini`，换电脑不会带过去
- **系统要求**：Windows 7 SP1 及以上 + .NET Framework 4.8。Windows 10 1903 以后和 Windows 11 自带 4.8；更老的系统需要先装一次 .NET Framework 4.8
- **32/64 位都行**：编译为 AnyCPU
- 没有微软数字签名，第一次运行可能出现 SmartScreen 提示：点「更多信息」→「仍要运行」
- 安装目录不要选得太深，Windows 传统路径上限 260 字符，过深可能失败

## 常见问题

**装完 PCL 里看不到版本？**
确认 PCL 的游戏目录指向你选择的安装目录（不是 `%APPDATA%\.minecraft`）。
目录下应该能看到 `versions\26.2\26.2.json`。

**下载很慢？**
把下载源切到「仅 BMCLAPI 镜像」再试。官方源在国内有时会限速。

**Fabric 装完没有模组加载器？**
先确认 PCL 里选的是带 Fabric 的版本，而不是纯原版：
- 工具新装的：选 `<游戏版本>-Fabric <loader版本>`（例如 `1.21.10-Fabric 0.18.1`）
- PCL 自己合并过的：选那个已经带 Fabric 的版本（例如「26.2 投影工坊服务器」）

模组 jar 放进「版本隔离」对应的 `mods` 文件夹：
`versions\<版本名>\mods\`（PCL 开了版本隔离时），或者 `.minecraft\mods\`。

如果 PCL 提示「该版本不可使用 Mod」，通常是版本 JSON 里的 `inheritsFrom`
指向了一个已经被改名/删除的父版本。用本工具重新装一次同版本，会自动认出现有版本。

**Forge / NeoForge 安装失败？**
先看日志最后几行。常见原因：
- 本机没有满足要求的 Java（日志会写需要哪个大版本）
- 网络访问 maven 超时（把下载源切成「自动」或「仅 BMCLAPI 镜像」再试）
- 安装器退出了但没生成版本目录（可能之前装过同一版本，属于正常）

**OptiFine 装完为什么在 PCL 里多了一个版本？**
OptiFine 安装器会在 `versions` 下创建 `1.21.1-OptiFine_...` 这样的条目，
启动时选它，不要选纯原版。

**会不会动我现有的存档？**
不会。工具只写 `versions`、`libraries`、`assets`，不碰 `saves`；
同名文件校验一致就跳过，不一致才覆盖（比如损坏的库文件）。

**能装旧版本吗？**
可以，版本类型选「全部」，清单里有 900 多个版本。
但 1.6 以前的旧版本资源需要启动器做虚拟目录映射，PCL 会处理。

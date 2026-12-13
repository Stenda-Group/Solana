# ViceHook：GTA VI 脚本钩子、.asi 加载器和修改器（中文说明）

> 本文是 [英文 README](README.md) 的中文翻译，内容以英文版为准。如两者不一致，请以英文版为准。

![ViceHook: script hook and .asi loader for GTA VI story mode under VIctory, with a full cheat menu](assets/social-preview.png)

**[下载最新版本](https://github.com/0x000NULL/vicehook/releases/latest)** · 把两个文件放进
`%LOCALAPPDATA%\victory\mods` · 在游戏中按 **F4**（或 RB + 十字键右）。

项目页面、更新日志和每个版本带校验和的镜像：**[projects.ethanaldrich.net/vicehook](https://projects.ethanaldrich.net/vicehook/)** · GTA VI 脚本虚拟机的工作原理：[NATIVES.txt](https://projects.ethanaldrich.net/vicehook/NATIVES.txt.html)（英文）

可在 ViceHook 上运行的 GTA VI 模组：**[gta6mods.sh](https://gta6mods.sh)**（[ViceHook 在该站的页面](https://gta6mods.sh/m/vicehook)）

**同一作者的其他 GTA VI 工具：**

- [vicerpf](https://github.com/0x000NULL/vicerpf)：类似 OpenIV 的 GTA VI RPF9 归档工具：列出、提取、搜索、挂载、转换和重新打包。[项目页面](https://projects.ethanaldrich.net/vicerpf/)
- [GTA VI 存档编辑器](https://projects.ethanaldrich.net/gta6-save-editor/)：在浏览器中编辑 GTA VI 故事模式存档，无需安装。
- 格式解析（英文）：[NATIVES.txt](https://projects.ethanaldrich.net/vicehook/NATIVES.txt.html)（GTA VI 的原生函数和脚本虚拟机）、[RPF9 归档](https://projects.ethanaldrich.net/vicerpf/FORMAT.txt.html)、[存档文件](https://projects.ethanaldrich.net/gta6-save-editor/FORMAT.txt.html)

一个用于在 [VIctory](https://github.com/trustno1-coder/VIctory-NVIDIA) 下运行的 GTA VI 故事模式的脚本钩子（script hook）、`.asi`
插件加载器和修改器（内置菜单，mod menu），思路与 GTA V 的 Script Hook V 相同。插件注册一个脚本，用 `WAIT`
循环，并调用游戏的原生函数（native）。随附完整的作弊菜单 **ViceMenu**。面向插件作者和研究者，它还提供游戏内的
原生函数控制台、追踪游戏自身原生函数调用的追踪器，以及热重载。

目标：Xbox Series 版 v1.0.2.1（`game_scarlett_master.exe`，PE 时间戳 `1794606036`），运行于 VIctory-NVIDIA 之下。
仅限离线故事模式；这里没有任何东西会触及在线游戏。

## 安装

1. 先在 VIctory-NVIDIA 下运行一次游戏，使 `%LOCALAPPDATA%\victory` 存在。
2. 把 `ViceHook.dll` 和 `ViceMenu.asi`（以及其他 `.asi` 插件）复制到
   `%LOCALAPPDATA%\victory\mods`（如果没有 `mods` 文件夹，就新建一个）。
   VIctory 在启动时加载该文件夹中的每个 DLL；ViceHook 再加载它旁边的 `.asi` 文件。
3. 像平常一样启动游戏。在游戏中按 **F4**。

卸载时删除这两个文件即可。ViceHook 会在同一文件夹中写出 `ViceHook.log`：
如果有什么不正常，先看这个文件。

### 其他层

基于 VIctory 的层用法相同：把同样的文件复制到该层的 `mods` 文件夹。
ViceHook 通过游戏自己的调试记录（`game_scarlett_master.pdb`）找到游戏，无论层把模块命名为什么，
`ViceHook.log` 都会写明它找到的是哪个模块。

| 层 | mods 文件夹 | 已测试 |
|---|---|---|
| VIctory、VIctory-NVIDIA | `%LOCALAPPDATA%\victory\mods` | 是 |
| foxhound 及其他 VIctory 分支 | `%LOCALAPPDATA%\victory\mods` | 否 |
| darner | `%DARNER_HOME%\mods`，否则为 `%LOCALAPPDATA%\darner\mods` | 否 |
| [larp](https://git.larpcity.xyz/larpcity/larp) | `<larp folder>\mods`、`<larp.exe folder>\mods` 或 `%LOCALAPPDATA%\larp\mods` | 是 |

larp 会自己加载其 mods 文件夹中的每个 `.dll` 和 `.asi`，但会把 `ViceHook.dll` 旁边的 `.asi` 文件留给
ViceHook 加载，因此它们只加载一次。在这项改动之前的 larp 版本会把它们加载两次。

在 darner 下，**Gamepad** 输入模式的 Sony 回退和 **DualSense (Native)** 直接读取手柄，而不是通过 XInput：
ViceMenu 的手柄按键及其输入屏蔽在那里看不到这个手柄。键盘可用。darner 用 F1 打开它自己的设置菜单。

## ViceMenu

| 键盘 | Xbox 手柄 | |
|---|---|---|
| F4 | RB + 十字键右 | 打开 / 关闭 |
| 小键盘 8 / 小键盘 2 | 十字键上 / 下 | 移动 |
| 小键盘 4 / 小键盘 6 | 十字键左 / 右 | 修改数值 |
| 小键盘 5 | A | 选择 |
| 小键盘 0 | B | 返回 |

请保持 NumLock 打开：关闭时小键盘发送的是方向键，而 VIctory 会把方向键映射到十字键。菜单打开时，手柄的
十字键、A 和 B 不会传给游戏（摇杆仍然会）。这对 VIctory 通过 XInput 读取的 Xbox 手柄有效，但对 PlayStation
或其他 HID 手柄无效。

- **玩家**：无敌、回血（生命值和全部六项状态）、永不通缉、清除或设置通缉等级、警察无视你、所有人无视你、
  不倒地（no ragdoll）、隐身、无限体力、可选速度的快跑、冻结、超级跳、向上弹射、把另一位主角带到你身边、
  显示现金、增加现金（游戏自带的 `playercash` 作弊：+$250,000，但随身现金上限为 $20,000）。
- **武器**：爆炸子弹和一击必杀（对你瞄准的目标）、无限弹药（无需换弹）、游戏自带的作弊武器组合（basic、
  gunslinger、heavy、stealth）。
- **载具**：**外观**（涂装 1-5、车窗贴膜、霓虹灯、轮毂；游戏数据中有名称的涂装颜色会显示名称：涂装 1-3 中
  11 种有 9 种，例如 Harbor Grey 和 Mahogany；其余显示编号）、修理和清洗、无敌、自动修理、引擎功率（最高
  x50）、加速、急停、跳跃、翻正、修复轮胎、打开 / 关闭所有车门、上锁 / 解锁、车灯、启动引擎、安全带、隐形
  载具、爆炸。
- **生成**：每种基础载具（325 种，按类别）、道具（约 13,500 种，按分类和资源包）和行人（约 1,000 种：路人、
  服务人员、帮派、剧情角色、两位主角），出现在你前方 5 米处；生成的载具会让你坐进去，除非你关掉这个选项。
- **传送**：到地图标记点（最多等待 4 秒让地面载入，否则使用标记点的高度）、进入最近的载具、到另一位主角
  身边、向前 / 向上 / 向下、三个保存的位置、穿墙飞行（no-clip：W/S 沿镜头方向，Space/Ctrl 上下，Shift
  加速）。
- **时间**：小时 ±1、预设、冻结时钟、跟随电脑时钟、游戏速度（慢动作）。
- **天气**：十一种天气、保持天气、恢复正常、雨、风速。
- **世界**：交通和行人密度、关闭随机警察 / 火车 / 船只、行人逃跑、重力、清理区域、前方爆炸。
- **杂项**：显示坐标、速度表、清除屏幕特效、下一首电台曲目、停止镜头晃动、记录坐标。

开关在打开期间会被反复应用，因为游戏自己的脚本会把同样的状态改回去。
以上全部在 2026-11-30 于游戏中试过，下文的控制台、追踪器、热重载和通知也一样。
ViceMenu 的自检（在它旁边放一个空的 `ViceMenu.selftest` 文件）于 2026-12-10 在 larp 下通过，包括标记点传送：
在那里区域载入时地面检查会出错，下文所述的截断机制在 3 次调用后会停止它。
生成功能于 2026-12-01 在游戏中试过：通过 `spawnObject`/`spawnVehicle` 和控制台生成物件和载具，并通过测试插件用
`spawnPed` 所做的相同调用生成行人。生成、外观和现金（0.5.0）于 2026-12-10 在 VIctory 下的游戏中试过：自检从列表
中生成了一个道具、一个行人和一辆 banshee，banshee 的涂装随每个外观选项改变（橙、绿、蓝），现金作弊把随身现金从
$146 变为 $20,000。在 larp 下同样的自检完全通过（现金从 $5,919 变为 $20,000，涂装也会改变）。

0.5.1（2026-12-10）只添加了这些涂装名称：已构建并用 `selftest.exe` 对照可执行文件检查过，但未在游戏中运行。
这些名称来自游戏的 vehicle_metadata（premix、paint、albedo 调色板；颜色键是名称的 joaat），是
[存档编辑器](https://projects.ethanaldrich.net/gta6-save-editor/) 的研究发现的；其中两个是游戏英文文本中的完整
字符串，七个是通过哈希匹配、并且颜色系列和深浅都吻合的。

目前还做不到：赠送单件武器，以及车窗贴膜、霓虹灯和轮毂选项的名称（它们的数据旁边没有名称）。
GTA VI 通过返回任务对象的异步原生函数创建实体。这是如何弄清楚的，见
[docs/SPAWNING.md](docs/SPAWNING.md)（英文）。模型键是小写模型名称的 MurmurHash3 x64_128（种子 0）的低 64 位；
`tools/spawnlist.py` 用它从游戏的文件索引生成菜单中的列表。

## 原生函数控制台

在游戏中按 **`**（1 左边的键）。输入原生函数的名称和参数；结果显示在下方，每次调用及其结果也会写入
`ViceConsole.log`。这样就留下了一份记录，可以用来为仍未命名的 4,700 个原生函数命名。控制台打开时，按键不会
传给游戏或插件。

```
SET_CLOCK_TIME 12 0 0
GET_ENTITY_COORDS me false          -> $1 = (123.40, -456.70, 21.03)
SET_ENTITY_COORDS me $1 false false false false -1.0
GET_ENTITY_MODEL veh                -> $2 = 0x6B13B6B43F959856   (model keys are 64-bit)
GET_GROUND_Z_AND_NORMAL_FOR_3D_COORD here &0 &1
```

参数可以是数字、`true`/`false`、`"text"`（它的哈希）、`me`、`veh`（你的载具）、`here`（你的位置）、表示向量的
`x y z`、表示之前结果的 `$1 $2 ...`，以及表示清零缓冲区的 `&0`…`&7`（调用后会显示其内容，用于通过指针写出结果
的原生函数）。Tab 补全名称，输入时会显示原生函数的参数类型和可信度。另有：`find TEXT`、`info NAME`、
`call 0xID cells...`（任意 id，原始单元）、`peek ADDR|$n [bytes]`、`# note`、`help`。
`spawn object|vehicle|ped KEY` 在你前方 3 米处生成一个（`KEY` 是 64 位模型键，例如来自 `GET_ENTITY_MODEL veh`
的键）。`tasktypes [token]`、`pin` 和 `unpin` 用于生成功能的研究。
`cash` 运行故事模式作弊 `playercash`（自 0.5.0 起；仅限 1.0.2.1 版），与 ViceMenu 的 "Add cash" 相同。

`flow` 读取并驱动故事流程（自 0.4.0 起；仅限 1.0.2.1 版，在其他版本上它会回答
`flow only knows build 1.0.2.1` 并且什么都不做）。它可以列出流程节点（`flow active`、`flow finished`），像任务结束
那样给任务内容一个结果（`flow pass`），提前“武装”会自动开始的任务、让它们在出现的那一帧就被通过（`flow arm`），
以及运行游戏自己的流程跳转（`flow jump`）。每个命令会拒绝什么、在什么条件下安全使用，以及 2026-12-02 和
2026-12-10 的游戏内测试结果，请看英文版的 [Native console](README.md#native-console) 一节。跳过故事请使用
[存档编辑器](https://projects.ethanaldrich.net/gta6-save-editor/) 的离线跳过，它会保留 `flow jump` 会丢失的记录。

用于脚本化测试时，把控制台命令写进 `ViceHook.dll` 旁边的 `ViceConsole.run`：每次文件改变时它们都会运行，即使控制台
是关闭的；`wait MS` 在命令之间暂停。输出写入 `ViceConsole.log`。

## 开发者部分（摘要）

以下几节面向插件作者和研究者，这里只做摘要，详细内容请看英文版：

- [Native call tracer](README.md#native-call-tracer)：在控制台中用 `trace NAME`、`trace count 10`、`trace find V1 V2 ...`
  把游戏脚本自身的原生函数调用（含参数和结果）记录到 `ViceTrace.log`，`untrace` 停止。这是弄清一个未命名原生函数
  作用的最快方法。
- [Hot reload](README.md#hot-reload)：**Insert**（或控制台中的 `reload`）卸载并重新加载所有插件。插件从
  `%TEMP%\ViceHook` 中的副本加载，因此可以在游戏运行时把重新构建的 `.asi` 直接放进 mods 文件夹。
- [Writing plugins](README.md#writing-plugins)：SDK 是 `sdk/inc` 加上 `ViceHook.lib`（都在发布 zip 的 `SDK/` 下）。
  把插件构建为 x64 DLL，命名为 `*.asi`，链接 `ViceHook.lib`。导出函数包括脚本注册、`WAIT`、按 64 位 id 调用原生
  函数、键盘和 Xbox 手柄输入、2D 覆盖层绘制、图片、通知和生成物件 / 载具 / 行人。该节还说明了
  [GTA VI 脚本虚拟机与 GTA V 的不同](README.md#how-the-gta-vi-script-vm-differs-from-gta-v)：原生函数没有名称哈希，
  参数是 8 字节单元，实体是 16 字节引用，没有脚本绘图原生函数。
- [Building](README.md#building)：Visual Studio 2022（MSVC，x64）和 CMake 3.21+，以及无需游戏的离线测试
  （`selftest.exe`、`reloadtest.exe`、`overlaytest.exe`）。
- [How it works](README.md#how-it-works)：VIctory 在游戏启动前加载 `ViceHook.dll`；ViceHook 从游戏代码中读取每个
  原生函数处理程序的 id 并按 id 绑定，不硬编码地址；每个游戏帧在同一个游戏脚本线程内运行插件脚本；每次原生函数
  调用都有保护，连续 3 次插件调用出错的原生函数在游戏重启前不再被调用。

## 许可证

ViceHook 的代码采用 MIT 许可证（[LICENSE](LICENSE)）。原生函数数据库和 `natives.h` 采用 CC BY 4.0。见
[NOTICE.md](NOTICE.md)。与 Rockstar Games、Take-Two、VIctory 或 Script Hook V 无关。

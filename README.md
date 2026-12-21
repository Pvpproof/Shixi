<p align="center"><img src="tools/Shixi.png" width="86" height="86" alt="时汐的折光图标"></p>

<h1 align="center">时汐 · Shixi</h1>

<p align="center"><strong>给今天，留一点空隙。</strong></p>
<p align="center">Windows 日计划工具。左边看时间，右边放清单，计划有变时只挪动需要调整的那一件。</p>

<p align="center">
  <a href="https://www.psylovecl.com/shixi/">官网下载</a>　·　
  <a href="docs/使用指南.md">使用指南</a>　·　
  <a href="#架构图">架构图</a>　·　
  <a href="docs/实现导读.md">跟着代码走一遍</a>　·　
  <a href="#构建与测试">本地运行</a>　·　
  <a href="CHANGELOG.md">版本记录</a>
</p>

![时汐完整窗口。会议结束于 15:20，左侧有 25 分钟和 55 分钟两段空档，右侧同时展示待安排、小待办和全天清单。](docs/today.webp)

## 15:20，会议开完了

你原本打算从三点开始，花 45 分钟修改 PPT，结果会议拖了 20 分钟。15:45 的通话不能挪，后面还有 20 分钟的邮件要回。

拿起右边的「修改毕设 PPT」，先看两处空白。

| 空档 | 放得下吗 | 松手之后 |
| --- | --- | --- |
| 15:20–15:45 | 25 分钟，还差 20 分钟 | 可以放回待安排，保留完整时长 |
| 16:35–17:30 | 55 分钟，够用 | PPT 排到 17:20，还能休息 10 分钟 |

通话、邮件和 17:30 的慢跑都留在原位。也可以选中一件事，按 `R` 找空档，按 `Ctrl+Z` 撤销。**软件先展示可行的安排，最后一步由你确认。**

想知道它怎么算出 16:35？读 [实现导读](docs/实现导读.md)，复制十几行 JavaScript 就能重现这个例子。

## 用起来

- **想起一件事**　按 `N` 打字，或按 `V` 说「明天下午三点半，和老师通话四十五分钟」。先看草稿，改好再保存。没给时间的事项可以留在「待安排」里。
- **把大事拆小**　给「准备开会内容」加上准备席卡、打印材料、确认投影设备。整件事占一个时段，小待办可以单独勾选。
- **想不起哪天做的**　按 `Ctrl+H`，只搜「席卡」也能找到那次会议。记录过实际起止时间的事项，可以和原计划一起回看。
- **不想挡住手头的工作**　切到迷你窗，保留下一项和可用空档。完整窗口里可以单独调整右边两个清单的高度。

<details>
<summary>看看迷你窗和一天里的四种光线</summary>

<p><img src="docs/mini.webp" width="320" alt="迷你窗中的空档、下一项和快速记录入口"></p>

清晨、白天、黄昏和夜里，湖面的光线会慢慢变化。时钟旁的小圆环走完一圈是一分钟。设置里能固定喜欢的风景，或者关闭动态效果。

![同一片湖的晨雾、晴昼、晚霞和星夜，固定同一时刻便于比较](docs/light.webp)

</details>

> **时汐 0.2.9** 适用于 Windows 10 / 11 x64。[时汐官网](https://www.psylovecl.com/shixi/) 提供在线安装器。原名「时隙」，英文名和正式版数据目录仍是 Shixi。想先体验源码，可用下方的独立试用构建，和已有日程分开。

### 安装到自己的电脑

1. 从[时汐官网](https://www.psylovecl.com/shixi/)下载并打开 [ShixiSetup-0.2.9.exe](https://www.psylovecl.com/shixi/ShixiSetup-0.2.9.exe)。安装器约 1 MiB，首次安装还要下载约 206 MiB 的应用组件。
2. 保留「在桌面创建快捷方式」的勾选，点「安装并打开」或「安装时汐」。只想从「开始」菜单打开时汐？取消勾选即可。若电脑缺少 [.NET Framework 4.8](https://dotnet.microsoft.com/download/dotnet-framework/net48) 或 [WebView2](https://developer.microsoft.com/microsoft-edge/webview2/)，第一步就能选是否创建快捷方式。向导会在你确认后从微软另行下载缺少的组件。按 Windows 提示授权，若需重启，重启后重新打开安装包。
3. 安装后若提示手动打开，请先退出系统托盘里仍在运行的时汐，再从桌面或「开始」菜单打开。误删桌面图标时，在正式安装版的「设置 → 通用 → 桌面快捷方式」点「创建或恢复」。再次打开同一版本安装包时，也可以选择「修复安装」。

**提示换个入口打开？** 请从桌面或「开始」菜单打开时汐。0.2.9 会在写入日程前检查数据目录，避免把日程写进其他应用的隔离缓存。若提示发现旧日程，先看[如何处理旧日程](docs/使用指南.md#启动时提示发现旧日程)。

**升级后还显示旧图标？** 0.2.8 修复了部分非中文 Windows 系统无法识别中文快捷方式的问题。若手动固定的入口仍显示旧图标，可取消固定后重新固定。[查看操作步骤](docs/使用指南.md#桌面快捷方式)。

**还在用 0.2.6 或更早版本？** 请先手动更新一次。在「设置 → 软件更新」点「检查更新」，或退出旧版后运行官网安装包。早期版本的地址栏为空时，可填入 `https://www.psylovecl.com/shixi/` 后保存并检查。

从 0.2.7 起，使用官方目录的正式版默认每天首次打开时检查一次，发现新版只在工具栏显示「有新版」，确认后才下载。在「设置 → 软件更新」关闭「每天首次打开时检查更新」后，仍可随时手动检查。自定义地址和已保存的空地址都会保留，均不会自动请求。[查看更新设置说明](docs/使用指南.md#软件更新)。

## 架构图

窗口、日程和识别都在 Windows 本机运行。实线表示本机操作，虚线表示每日或手动检查版本、确认下载和安装修复时的网络请求。

```mermaid
flowchart TB
  subgraph UI["本机 · WebView2 界面"]
    direction LR
    V["时间轴、迷你窗和清单<br/>app.js"] <--> P["空档和冲突<br/>planner.js"]
    V <--> I["中文时间和标题<br/>interpret.js"]
    V <--> B["消息与界面缓存<br/>bridge.js"]
  end
  subgraph Native["本机 · C# 与 WinForms"]
    W["窗口与消息分发<br/>PlannerWindow"]
    D["日程校验与事务<br/>PlannerStore"] <--> DB[("SQLite")]
    A["麦克风和停顿检测<br/>VoiceCapture"] -->|音频帧| L["LocalSpeech"]
    L <-->|本机管道| S["独立语音进程<br/>Paraformer + ONNX Runtime"]
    U["检查签名和下载<br/>UpdateClient"] -->|用户确认并校验通过| X["原生引导器<br/>Bootstrap.c"]
    X --> F["安装器<br/>复用、修复与回滚"]
    W <--> D
    W --> A
    L -->|识别文字| W
    W -->|手动检查| U
    W --> Q["每日检查<br/>AutomaticUpdates"]
    Q -->|仅官方目录的清单| U
  end
  B <-->|WebView2 消息| W
  U -.->|获取清单或经确认下载安装包| H["HTTPS 更新站点"]
  F -.->|经确认补齐缺失组件| H
  X -.->|按需获取运行时| M["微软官方分发站点"]
```

### 技术栈和设计选择

| 要解决的问题 | 用了什么 | 从哪一行逻辑看起 |
| --- | --- | --- |
| 管好窗口、托盘和单实例 | C#、.NET Framework 4.8、WinForms | [Program.cs](native/Program.cs) 创建互斥量，[PlannerWindow.cs](native/PlannerWindow.cs) 处理完整窗和迷你窗切换 |
| 在断网时画出时间轴 | WebView2、HTML、CSS、原生 JavaScript | [build.ps1](build.ps1) 将界面嵌入程序，窗口拦截资源请求并从内存返回对应字节 |
| 让拖动结果可预测 | 本地日历日、整数分钟、左闭右开区间 | [planner.js](ui/planner.js) 中的 `gaps`、`slots`、`clash` 可以直接用 Node.js 测试 |
| 让语音识别和排程各自可测 | WinMM、sherpa-onnx、中文 Paraformer、ONNX Runtime | [VoiceCapture.cs](native/VoiceCapture.cs) 判断起止，[SpeechWorker.cs](tools/SpeechWorker.cs) 转文字，[interpret.js](ui/interpret.js) 和键盘输入共用解析逻辑 |
| 移动到另一天时能整体回退 | 系统 SQLite、按天保存的 JSON、事务 | [PlannerStore.cs](native/PlannerStore.cs) 同时写入两个日期，保存旧快照供恢复 |
| 全新系统先装依赖 | 原生 C、WinHTTP、Windows Authenticode | [Bootstrap.c](installer/Bootstrap.c) 先列出所需组件，[Prerequisites.c](installer/Prerequisites.c) 检测版本并核验微软安装程序 |
| 界面更新时复用大模型 | 组件摘要、签名清单、HTTP Range | [ComponentPlan.cs](installer/ComponentPlan.cs) 计算复用计划，[RepairSource.cs](installer/RepairSource.cs) 处理经用户确认的分段修复 |

## 三个值得跟进去看的细节

### 为什么两件事能在 15:45 无缝衔接

一天用 0 到 1440 表示，15:45 是第 945 分钟。任务占用区间 `[start, start + mins)`，结尾不占下一分钟。找空档时先排除手上正在移动的事项，将其他已排事项按开始时间排序，用游标扫一遍。每碰到下一件事，就比较它的开始时间和游标之间还有多少分钟。

```js
// 在仓库根目录打开 node，粘贴运行
const { slots } = require('./ui/planner.js')
const day = [
  { id: 1, start: 945,  mins: 30 }, // 通话
  { id: 2, start: 975,  mins: 20 }, // 邮件
  { id: 3, start: 1050, mins: 40 }  // 慢跑
]
slots(day, 45, 920)[0] // { start: 995, end: 1040, left: 10, until: 1050 }
```

把 `45` 改成 `25` 再算一次。现在第一个起点变成 920，正好填满通话前的空档。排序开销为 O(n log n)，之后只扫描一次。拖动预览不写数据库。

### 语音为什么允许停下来想一想

录音、语音转文字、理解日程分开处理。每 20 毫秒取一帧声音，参考环境底噪判断是否有人声。开始讲话前最多等 12 秒，讲话后默认允许连续安静 6 秒，可以改为 3 秒或 10 秒。重新检测到说话就重置静音计时，整次录音上限 45 秒。按 `Enter` 可以立即结束。

> 明天下午三点半……和老师通话四十五分钟。

识别进程只负责给出文字。日期、起点和时长由本地规则提取，剩余文字成为标题。上面这句会得到「明天 / 15:30–16:15 / 和老师通话」。标题可以自由说，日期和时间表达有覆盖范围，遇到含糊或冲突的时段可以改草稿。**确认后才会保存。**

### 一条时间线，三种更新频率

[scenery.js](ui/scenery.js) 用本地时间决定两张湖景的混合比例。[passage.js](ui/passage.js) 每秒根据实际时刻算出当前分钟的小数部分和任务进度。切到下一分钟时，[app.js](ui/app.js) 在没有拖动或编辑冲突时刷新日程。窗口隐藏时暂停动效，恢复时按当前时间重新计算，避免后台累计误差。

完整的保存顺序、失败分支和更新修复示例见[实现导读里的时序图](docs/实现导读.md)。

## 构建与测试

Windows 10 / 11 x64，准备 PowerShell 5.1 或 7、.NET Framework 4.8 编译器、`tar.exe` 和 [WebView2 运行时](https://developer.microsoft.com/microsoft-edge/webview2/)。在仓库根目录执行。

```powershell
# 首次体验。独立进程和数据目录，关闭自更新
.\build.ps1 -AppOnly -Preview
.\build\preview\ShixiPreview.exe
```

独立试用版使用 `%LOCALAPPDATA%\Shixi.Preview`。普通安装版和免安装 ZIP 使用 `%LOCALAPPDATA%\Shixi`，两者共享同一份正式日程。

```powershell
# 完整构建、离线测试、生成安装器和 ZIP
.\build.ps1 -Test

# 需要可交互桌面。拉起真实 WebView2，在隔离目录验证窗口、存储和历史
.\build.ps1 -AppOnly -Smoke
```

- `-Test` 检查日程存储、偏好迁移、音频边界和识别进程、更新与安装回滚。安装 Node.js 后还会运行排程和中文解析测试。
- 默认测试使用模拟输入和内存音频，无需麦克风或 Windows 语音合成。日常使用的离线识别进程也不依赖系统语音合成器。
- 浏览器交互测试需要 Node.js、Playwright 和 Edge。可运行 `node tests/ui.test.cjs`。设置与语音停顿、时间进度、回顾和更新分别见 [tests](tests) 中的 `scene`、`passage`、`recall`、`update-ui` 测试。
- `-Test` 默认在 `dist` 生成完整安装器和 ZIP。需要轻量包时另行配置 `-RepairBaseUrl`，详见[增量安装包和完整安装包](docs/更新部署.md#增量安装包和完整安装包)。

完整测试或构建在线安装器时，脚本会另外下载并校验 [Zig 0.14.1](https://ziglang.org/download/) 的 Windows x64 工具链，放在项目的 `.deps` 内，仅用于编译原生引导程序。无需给用户电脑安装 Zig。

首次构建会下载 [WebView2 SDK](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4402.50) 和 [语音依赖](tools/BundleSpeech.ps1)。下载源包括 NuGet、GitHub、ModelScope、[Hugging Face 的固定模型版本](https://huggingface.co/csukuangfj/sherpa-onnx-paraformer-zh-2024-03-09/tree/906992d326ebf0c5171cde675aa0902be9e5bc6c) 及备用 NuGet 镜像。脚本校验固定的 SHA-256，缓存到项目内的 `.deps`，模型和词表位于 `.deps\voice`。缓存齐全后可离线构建，缓存不提交到仓库。

## 数据与联网边界

- 日程和修改记录保存在 `planner.sqlite3`，偏好位于 `preferences.json`。可以恢复历史版本和导出 JSON。数据库和备份没有额外加密，请妥善保管。
- 正式版只在本机日程目录和已知的 Codex 隔离缓存位置检查时汐数据，不扫描全盘。只有本机库为空且你确认后，才会复制旧日程。本机已有记录时，可确认继续使用本机日程。两边的数据都会保留，不自动合并或覆盖。
- 点击麦克风后才开始录音，音频通过本机管道传给识别进程。应用不保存音频文件，不上传日程、原始音频或识别文字。日常安排和识别可以断网使用。
- 从 0.2.7 起，使用官方目录的正式版默认每天首次打开时请求一份签名清单。关闭自动检查后，只在你点「检查更新」时请求清单。独立试用版禁用更新。遇到新版不会自动下载安装包，缺失或损坏的组件也会另行询问是否修复。
- 访问更新站点时，服务器日志会记录 IP 地址、访问时间和请求的文件名。请求不含日程、录音或识别文字。
- [Windows 工作流](.github/workflows/windows.yml) 负责构建和测试。仓库只包含更新公钥。更新清单签名与 Windows Authenticode 发布者签名用途不同，此版未做 Authenticode 签名。

语音组件的来源和许可见 [VoiceNotices.txt](docs/VoiceNotices.txt)。发行包还附带 WebView2 的 `LICENSE.txt`。

[使用和备份](docs/使用指南.md)　·　[实现导读](docs/实现导读.md)　·　[更新部署](docs/更新部署.md)　·　[版本记录](CHANGELOG.md)

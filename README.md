# 时隙 · Shixi

Windows x64 日计划工具。打开定位到今天，选中待安排事项即可找出能容纳它的空档，移动一件事时保留其余计划。完整窗口和迷你窗共用同一份本地日程。

## 开始使用

- 运行 ShixiSetup 安装包，或解压 Windows x64 压缩包后运行 `Shixi.exe`，保留同目录的库文件。安装到当前用户的本地应用目录，可从「开始」菜单启动。
- 运行条件为 Windows 10/11 x64、.NET Framework 4.8 和 [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)。在缺少运行时的离线机器上，预先准备对应的独立安装程序。
- 首次使用没有演示任务。按 **N** 新建，时间留空时进入「待安排」。拖入时间轴或先点空档再挑选事项。编辑事项能修改时长、标记完成、填写实际时段或放回待安排。
- 点击日期选任意一天，方向键切换相邻日期，按 **T** 回到今天。**Esc** 取消拖动。**Ctrl+Z** 撤销，**Ctrl+Y** 重做。切换到迷你窗后，可在设置里打开置顶和关闭时保留在系统托盘。
- 修改记录按日期保留在本机。打开对应日期的设置，可查看并恢复整天的历史版本。当前版采用本地日历日，跨午夜事项需分成两段。

## 数据和隐私

日程保存在 `%LOCALAPPDATA%\Shixi\planner.sqlite3`。界面资源随 EXE 打包，应用不含同步、账号登录、广告、远程字体或使用统计。更新地址默认为空，应用不会自动请求版本。手动检查只请求配置目录的签名清单，确认下载后再请求安装包。WebView2 自身的维护由 Windows 和微软运行时管理。

设置里可导出 JSON 备份。恢复备份会替换全部日期，原数据会自动另存到 `%LOCALAPPDATA%\Shixi\backups`。日程数据库和备份没有额外加密，建议存放在个人受保护的本地目录，避免使用云同步目录。卸载保留日程。日程总数据上限 12 MiB，每日 1024 项或 256 KiB，历史最多每日 20 个版本并受总容量限制。

## 构建和测试

使用 Windows x64 PowerShell 5.1 或 7。编译器来自 .NET Framework，首次构建会从 [微软官方 NuGet 包](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4402.50) 获取 WebView2 SDK，校验固定的 SHA-256。缓存位于 `.deps`，不提交。产品使用 C#、WinForms、WebView2、原生 JavaScript 和系统 SQLite。

```powershell
.\build.ps1 -Test
.\build.ps1 -AppOnly -Smoke
```

第一条命令构建 `dist` 下的安装包和免安装压缩包，运行 SQLite、签名更新和安装文件替换测试。第二条需要可用的交互式 Windows 桌面与 WebView2，在独立临时目录测试真实 UI、窗口切换、历史和数据库重新打开。冒烟测试仅使用合成数据。

- `ui` 包含时间轴、拖动与缩放、迷你窗、设置和本地消息接口。
- `native` 包含进程、窗口、备份、SQLite 存储与更新客户端。
- `installer` 为当前用户安装与卸载工具，更新时不覆盖日程目录。
- `tests` 为数据库、更新及运行时测试。CI 只编译和测试，不持有私钥，也不对外发布。

## 维护与发布

在版本分支上修改 `version.txt`，运行测试并审查差异后再打标签。更新签名和静态 HTTPS 部署见 [更新部署](docs/更新部署.md)。仅 `native/public.xml` 可以随源码提交。更新签名验证用于应用内更新，与 Windows Authenticode 发布者签名相互独立。此版未做 Authenticode 签名。

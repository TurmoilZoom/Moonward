# 启动流程

1. `Program.Main`：**Velopack 必须最先**（`VelopackApp.Build().Run()`），处理安装/更新/卸载后可直接退出。**禁止在 Velopack 前插入逻辑。**
2. `App.OnLaunched`：
   - 先特判 `moonward://test/`（须在环境/DI 之前，否则 `CacheFolder` 未就绪会崩）
   - `CheckEnviromentAsync()`
   - `DispatchStartupAsync`：按 DI 注册顺序跑 `IStartupHandler`（当前：rpc → framerate-access（提权后授权读取帧率）→ firewall-access（提权后添加防火墙规则）→ game-priority（提权后启动游戏并提高它的优先级）→ playtime → startgame → urlprotocol → 系统通知点击与按钮 `moonward-notify://`：open 打开主窗口、copy 复制文本、transfer 打开局域网传输窗口）；`StartupOutcome.Exit` 则 `ProcessExitHelper.ExitImmediately`
   - WinUI 启动后要直接结束进程，一律用 `ProcessExitHelper.ExitImmediately`（`Starward.RPC`），**不要用 `Environment.Exit`**，也不要用内部会调用它的 Velopack `ApplyUpdatesAndRestart` / `ApplyUpdatesAndExit`：Windows 10 上卸载 Windows App SDK 时必定崩溃（0xC0000602）并弹窗
   - 单实例（`main`）→ `MainWindow` 或仅托盘（`--hide`）
3. 新命令行模式：实现 `IStartupHandler`（`Features/Startup/`）+ DI 注册；动词常量 `StartupVerbs`。

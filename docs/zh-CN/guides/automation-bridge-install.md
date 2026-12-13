[English](../../guides/automation-bridge-install.md) | **简体中文**

# Automation Bridge 安装说明

普通构建默认输出至仓库 `artifacts/build-candidate/Shapez2AutomationBridge/`，不再隐式写入游戏 `mods` 目录。本机安装请显式使用 `install-bridge`；更多工作流示例见 [工作流指南](usability-workflows.md)。

仅桥部署只需安装已捕获的 Bridge DLL 与 `manifest.json`，并配套同一版本构建的 CLI / MCP，不构建或换装功能 Mod。`Shapez2Automation.Sdk` 与 `Shapez2Automation.Session` 位于独立客户端层，因此客户端更新不要求重新部署游戏内桥 DLL。部署后请核对安装 SHA-256 哈希。

正式功能 Mod 服务属于可选接入：更新桥与工具后可通过 `feature-services` 核对当前加载的 Provider 及实例。Provider 由各自功能 Mod 持有和安装；桥与功能 Mod 仅通过零依赖源码契约 `FeatureServiceRegistry.cs` 共享 BCL 类型，不引入额外运行时 DLL（见 [功能服务契约](feature-services.md)）。

## 精确恢复安装前基线

```text
dotnet run --project tools/Shapez2AutomationTooling -- restore-bridge --installation-run ABS_INSTALLATION_RUN --confirm-restore
```

`install-bridge` 会生成 `schemaVersion=2` 的安装清单 `installation.json`，同时捕获原 DLL / manifest 与本次候选的字节副本及 SHA-256，并在操作目标锁下执行原子替换。若检测到缺失记录、外部未知改动、路径不符或游戏仍在运行，安装与恢复都会明确拒绝，不强行覆盖。

## 常规安装与兼容性注意事项

- 默认发布与常规候选构建**不包含**生成器累计配额 hooks；配额仅存在于显式测试构建 `dotnet build src/Shapez2AutomationBridge -p:EnableFixtureExtensions=true`（输出至 `artifacts/build-fixture/Shapez2AutomationBridge/`），`install-bridge` 与 `build-release` 会拒绝安装或打包测试 DLL。
- 首次启动前请配置 `<SPZ2_PERSISTENT>/Shapez2AutomationBridge/test-save.txt`，内容为单行目标测试存档精确名称；未配置时写门关闭，修改后需重启游戏生效（见 [独立测试存档配置](test-save-profile.md)）。
- 无系统剪贴板平台复制粘贴、坐标蓝图放置等特性受已审计游戏模块 MVID/结构门禁约束；构建或安装成功不代表实机就绪，使用前请刷新 `capabilities` 与写门状态（见 [平台复制粘贴](internal-blueprint-copy-paste.md)）。

## 前置条件

- Shapez 2（当前已审计 `1.2.0-rc3`）
- Shapez Shifter `1.2.*`（`steam:3542611357`）
- MonoMod.RuntimeDetour `>=25.2.3`（`steam:3542712030`，`Shapez2AutomationBridge` 与 `Shapez2AutomationModGate` 共用依赖）
- .NET 9 SDK（见根目录 `global.json`；`Shapez2Automation.Sdk` 与 `Shapez2Automation.Session` 另支持 `net8.0;net9.0` 双目标打包）

### 源码构建环境变量（直接编译 Mod 时）

直接对 `Shapez2AutomationBridge.csproj`、`Shapez2AutomationModGate.csproj` 或 `Shapez2NativeSdkReference` 运行 `dotnet build` 时，MSBuild 读取以下 4 个环境变量（执行 `Shapez2AutomationTooling check/verify/build-release` 或 `Runner -Build` 时会自动探测常见 Windows Steam/LocalLow 路径并填充未设置的变量）：

| 变量 | 用途 | 典型示例（Windows） |
| --- | --- | --- |
| `SPZ2_PATH` | Shapez 2 托管程序集目录 | `...\SteamLibrary\steamapps\common\shapez 2\shapez 2_Data\Managed` |
| `SPZ2_SHIFTER` | `ShapezShifter.dll` 完整文件路径 | `...\workshop\content\2162800\3542611357\ShapezShifter.dll` |
| `SPZ2_WORKSHOP_CONTENT` | Steam Workshop App `2162800` 内容目录 | `...\SteamLibrary\steamapps\workshop\content\2162800` |
| `SPZ2_PERSISTENT` | Shapez 2 持久数据目录（安装与本地 mod 位置） | `%USERPROFILE%\AppData\LocalLow\tobspr Games\shapez 2` |

纯 .NET 工程（`Shapez2AutomationSdk.Portable.sln`，含 SDK、Session、CLI、MCP、xUnit 离线测试与示例）不依赖上述变量，无需安装游戏即可构建与测试。

## Mod 安装

构建 `Shapez2AutomationBridge`：

```powershell
dotnet build .\src\Shapez2AutomationBridge\Shapez2AutomationBridge.csproj -p:EnableFixtureExtensions=false
```

将产物目录 `<repository>/artifacts/build-candidate/Shapez2AutomationBridge/` 下的 `Shapez2AutomationBridge.dll` 与 `manifest.json` 安装至游戏 `mods/Shapez2AutomationBridge/`（建议使用 `Shapez2AutomationTooling install-bridge`）。

如需在测试期间免挪目录按需屏蔽创意工坊或本地 Mod，可同步构建或从发布包 `mod-gate/` 安装可选前置门卫 `Shapez2AutomationModGate`（输出目录 `<repository>/artifacts/build-candidate/Shapez2AutomationModGate/`；详情见 [Mod 启停与门卫](mod-toggle.md)）：

```powershell
dotnet build .\src\Shapez2AutomationModGate\Shapez2AutomationModGate.csproj
```

## 工具与 MCP 安装

以下命令用于完整源码仓库；独立发布 ZIP 内可直接执行 `dotnet run --project cli -- version` 或 `dotnet run --project mcp`：

```powershell
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- version
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- next-step
dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- verify
```

启动 stdio MCP 服务：

```powershell
dotnet run --project .\tools\Shapez2AutomationMcp\Shapez2AutomationMcp.csproj
```

本地 MCP 客户端配置示例：

```toml
[mcp_servers.shapez2_automation]
command = 'dotnet'
args = ['run', '--project', '<repo-root>\tools\Shapez2AutomationMcp\Shapez2AutomationMcp.csproj']
startup_timeout_sec = 30
```

## 桥目录与验证

默认传输目录为 `%USERPROFILE%\AppData\LocalLow\tobspr Games\shapez 2\Shapez2AutomationBridge`（含 `state.json`、`inbox/*.cmd`、`outbox/*.json`、`processed/*.cmd`），可通过 CLI `--root` 指定自定义目录。

安装后验证命令：

```powershell
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- launch-status
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- next-step
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- capabilities --summary --stability stable
```

Windows 下 [`session-prepare --launch`](usability-workflows.md#会话与人工接管) 默认采用 `Background` 后台模式并通过当前 Steam 客户端启动（或按需传 `--launch-mode Foreground`）；发布前门禁请执行 `Shapez2AutomationTooling verify`。

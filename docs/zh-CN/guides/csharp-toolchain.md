[English](../../guides/csharp-toolchain.md) | **简体中文**

# C# 工具链约定

本项目全部构建、校验、测试、打包与脚本编排均采用纯 C# / .NET（不依赖 Python 或 PowerShell 封装脚本），且日常编译产物与本机游戏安装目录严格隔离。

## 隔离构建输出

- `Shapez2AutomationBridge` 默认输出至 `artifacts/build-candidate/Shapez2AutomationBridge/`。
- `Shapez2AutomationModGate` 默认输出至 `artifacts/build-candidate/Shapez2AutomationModGate/`。
- 隔离测试扩展构建（`-p:EnableFixtureExtensions=true`）输出至 `artifacts/build-fixture/Shapez2AutomationBridge/`，不能用于正常安装或发布。

## 核心开发命令

```powershell
dotnet build .\Shapez2AutomationSdk.Portable.sln
dotnet test .\Shapez2AutomationSdk.Portable.sln --filter "Category!=GameDependent"
dotnet run --project .\tools\Shapez2AutomationTooling -- start
dotnet run --project .\tools\Shapez2AutomationTooling -- check
dotnet run --project .\tools\Shapez2AutomationTooling -- verify
dotnet run --project .\tools\Shapez2AutomationTooling -- pack-nuget
dotnet run --project .\tools\Shapez2AutomationTooling -- build-release
```

- 无本机 Shapez 2 安装时，可执行 `Shapez2AutomationSdk.Portable.sln` 编译与 `Category!=GameDependent` 离线 xUnit 测试。
- 完整工具与原生对照（`Shapez2NativeSdkReference`）自动探测 Windows Steam/LocalLow 环境。
- 安装与回滚使用 `install-bridge --candidate ABS_DLL --artifacts ABS_FRESH_DIR --confirm-install` 与 `restore-bridge --installation-run ABS_RUN_DIR --confirm-restore`，绝不覆盖未备份安装。
- Skill 校验与备份：`verify-skill ABS_SKILL_DIR`、`backup-skill ABS_SKILL_DIR ABS_FRESH_BACKUP_DIR`。

## 有界子进程宿主与无 Python 门禁

长耗时非游戏命令（如 `verify`、`build-release`）统一通过 C# 日志进程宿主运行：

```powershell
dotnet run --project tools/Shapez2AutomationTooling -- exec --cwd <repo-root> --timeout 300 --log <repo-root>\artifacts\my-run\verify.log -- dotnet run --no-build --project tools/Shapez2AutomationTooling -- verify
```

- 参数经 `ArgumentList` 传递，不经 shell 展开；日志旁生成 `.process.json` 记录 PID、秒级截止与终止来源。
- **游戏进程生命周期不得套用普通 `exec` 超时强杀**：启动游戏的场景必须使用 canonical Runner / `Shapez2Automation.Session` 的保留 owner 语义。
- `CSharpToolchainPolicy` 在 `check`/`verify` 中强制扫描活动源码树，拒绝任何新增 `.py` 脚本、Python 依赖清单或 Python 进程调用。

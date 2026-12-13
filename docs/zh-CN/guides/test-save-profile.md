[English](../../guides/test-save-profile.md) | **简体中文**

# 独立测试存档配置

为了防止自动化写入误伤玩家正常进度，所有写入命令都要求本机显式绑定一个唯一目标测试存档：

## 配置方式

1. 打开（或创建）传输根目录下的配置文件：`<SPZ2_PERSISTENT>/Shapez2AutomationBridge/test-save.txt`。
2. 在文件中写入**单行**目标存档的精确名称，例如 `Automation Test`（仓库示例见 `samples/test-save.txt`；示例文本不会授权本机已有存档）。
3. 允许末尾换行；空名称、多行文本或 NUL 字符都会被拒绝。名称按 Ordinal 精确匹配，不做模糊匹配。

## 运行期语义

- **启动时读取**：桥 Mod 在游戏启动时读取配置；修改 `test-save.txt` 后必须重启游戏才会生效，运行期间不动态变更授权目标。
- **未配置时只读**：若配置文件缺失或无效，桥仍可提供只读状态和诊断，此时 `requiredTestSaveName` 为空、`targetTestSaveLoaded=false`、`writeCommandsAllowed=false`；所有写请求会拒绝并返回 `test-save-profile-required`，绝不自动猜测或选择当前存档。
- **Runner 校验**：Runner 从 `open-test-save` 原生响应与存档路径 UUID 提取目标身份，配合 `-RequireTargetPrepareCompletion` 严格核验 `Stage 4` 与 `Prepare` 日志同属该目标后才判定就绪。
- **双重门禁**：即便目标测试存档已经加载，调用方仍必须在请求中显式传入 `allowWrite=true`（CLI 为 `--allow-write`）；破坏性命令另需各自确认开关。

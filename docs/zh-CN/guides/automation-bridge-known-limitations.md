[English](../../guides/automation-bridge-known-limitations.md) | **简体中文**

# Automation Bridge 已知限制

通用工作流、严格退出码、会话恢复与变换矩阵见 [工作流指南](usability-workflows.md)。`blueprint-place` 是既有原生 starter／坐标 controller 的显式组合，保持 `experimental`；UI A/B 资格仍独立。多建筑布局在一个原生 action 中执行并逐项核验，不保证失败自动回滚。I/O 的端点读取／几何状态和最后发出信号需分别解释，未知数据不补零。

- `copy-selection` / `paste-selection` 为实验性无系统剪贴板接口；其同步内存设置作用域仅支持已审计模块身份。token 不跨 session；两平台预览及剪贴板不变已有实机证据，完整放置和 undo 尚未全面验收。复制仍改变选择、预览和最多 20 项的原生蓝图历史，详见 [`internal-blueprint-copy-paste.md`](internal-blueprint-copy-paste.md)。
- 文件桥基于文件夹轮询（默认 250ms 节拍），适合自动化控制与快照读取，不适合高频实时桌面输入模拟。
- 当前传输层仅限本机文件系统，不提供 HTTP/Socket 服务、网络鉴权或远程访问。
- 写入命令仅设计给配置在 `test-save.txt` 中的固定自动化测试存档使用，不得用于真实玩家存档。
- `doctor` 需要游戏与桥均处于响应态；客户端应先通过 `next-step` 或 `launch-status` 判断进程是否运行，再决定是否发命令。
- `list-islands` 每页最多返回 500 项，支持 `--offset` 分页；按坐标精确定位可使用只读 `island-origin-lookup`（单次最多 8 个原点、每点返回全量匹配数和最多两个摘要）。不可把单页或原点摘要当成世界全量清单。
- `place-fixture-island --dry-run` 只校验证件 definition 与参数合法性，不能证明建筑在模拟运行时长期稳定。
- 已有岛内配置与增删改由实验性 `building-configuration` / `set-building-configuration` / `edit-building` 提供。累计生成器配额只存在于 `EnableFixtureExtensions=true` 的隔离测试构建，默认桥与发布包不包含该行为。具体边界见 [`building-editing.md`](building-editing.md) 与 [`building-acceptance.md`](../../internal/building-acceptance.md)。
- 蓝图坐标放置（`confirm-blueprint-placement-at-coordinate` / `blueprint-place` / `PlaceBlueprintAsync`）仍受原生 placement controller 版本 profile 和已验证 fixture 范围约束，不因封装简化而视为任意布局通用稳定能力。
- `building-runtime-snapshot` 目前是实验性单时点诊断：只有通过审计版本 native wrapper、唯一端点引用、pivot 和建筑成员关系检查的对象才输出 confirmed connector，未知类型保持 unconfirmed；聚合传送带路径只暴露真实首尾边界，`traversalIndex` 不代表更新顺序。
- mode/research 字段观察只做有界实例遍历，可能因嵌套深度或上限而省略字段，读取到的 ID 不构成模式规则或参数权威。
- `fixture-smoke` 是最小通用演示场景，不替代复杂 UI、多平台确认或长时间吞吐回归。
- 公共 `Shapez2AutomationMcp` 是轻量化 stdio 包装器，复杂生命周期回归仍应通过 `Shapez2Automation.Session` 或 Runner 执行。
- 构建时偶发 `NU1900` NuGet 漏洞源告警属于离线/源检查问题，不影响编译结果与正确性。

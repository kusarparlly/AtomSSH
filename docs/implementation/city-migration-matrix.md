# AtomSSH × AtomUI.City 迁移主矩阵

> **待整体评审。** 第 7 节列出框架适配建议。用户已确定 AtomUI 作为视觉库、AtomUI.City 作为应用框架。已验收的工程事实见第 14 节。
>
> 创建时间：2026-11-22
>
> 工程基线取自 Phase 12 的分项验收记录以及 Desktop Host 的自动化验收记录。
>
> 覆盖范围：AtomSSH 全部模块 × AtomUI.City 全部能力模块 × AtomUI 视觉组件层
>
> 先按产品清单和七模块职责确定 AtomSSH 的业务要求，再评审框架适配。

## 1. 框架定位

| 层 | 内容 | 获取方式 | 回答的问题 |
| --- | --- | --- | --- |
| Avalonia | 桌面运行时底座 | NuGet | 窗口、线程、渲染 |
| AtomUI | 视觉组件层（Ant-Design 风格控件与主题） | NuGet（`AtomUI.Desktop.Controls` 等） | 界面长什么样：按钮、搜索框、徽标、弹窗、进度、主题 |
| AtomUI.City | 应用框架层（Host、生命周期、路由、MVVM、State、本地化、构建、生成器） | Git 子模块 `external/AtomUI.City`，固定 revision | 应用如何运转：启动关闭、页面导航、ViewModel 生命周期、状态投影、语言切换、编译期生成 |
| AtomSSH 业务模块 | 全部业务语义 | 本仓库 | 会话、连接路径、SSH 运行时、传输、凭据、持久化 |

约束声明：

- AtomUI 与 AtomUI.City 都不是业务框架。业务语义永远保留在 AtomSSH 业务模块中；City 只提供通用机制。
- 终端控件（ANSI/VT 渲染）不属于 AtomUI，也不属于 City，保持独立选型，不在本矩阵范围内。
- 本矩阵不改变 `docs/architecture/` 冻结的依赖方向；只决定 City 引用落在哪些物理项目。

## 2. 文档权威性

1. 本文记录框架迁移范围、适配建议和验证进度。
2. 自 2026-11-23 起，[产品功能能力清单](../product/features.md)和[七模块工程职责清单](../modules/overview.md#6-七模块工程职责清单)共同构成 AtomSSH 已冻结的唯一事实来源。前者确定业务范围，后者确定职责、交接与验收。评审沿用各条目原有的状态和版本范围。
3. City 能力合同和实现约束，以 City 仓库的 ADR、Feature、API、Lifecycle、Testing、Compatibility 文档为准。
4. 单项冲突、方案和实施细节，记录在本文链接的专项审计文档中。
5. 实现或框架合同与业务要求冲突时，在对应场景记录差异，并按两类基准评估适配方案。
6. 按[总纲冻结规则](../overview.md)，`docs/` 中仅[八份矩阵文件](#模块审计)开放编辑。如技术方案需要改变产品范围、模块分工或其他冻结内容，在所属模块的专项矩阵中列出基准条目、冲突和影响。只有项目负责人明确解冻相应条目后，才可修订该条目。

## 3. 能力归属铁律

City 能力的实施位置必须跟随**业务能力的所有权**，不得跟随最先发现问题、发起调用或展示结果的上层模块。

1. 如果 `AtomSSH.Desktop` 中的一段业务由 Application、Network、Session、Transfer、Infrastructure 提供，那么适用的 City 能力原则上必须落在拥有该业务语义、状态、生命周期、并发和恢复责任的上游模块，不能在 Desktop 中重新包装一套业务实现。
2. Desktop 负责窗口、视图、ViewModel、交互状态、UI 线程调度和展示投影；它只消费上游通过 City 或稳定合同提供的状态，不得接管上游业务的事实源、调度、状态机或错误恢复。
3. 判断口诀：去掉 Avalonia、窗口和 ViewModel 后，这项能力是否仍然成立？成立，通常不属于 Desktop。
4. CLI 或未来其他前端也应获得的行为，不得只实现在 Desktop。
5. 当框架接入位置与已定业务分工冲突时，保留业务所有者，评审适配边界。
6. AtomSSH 特有约束（任何采用结论不得破坏）：
   - SSH.NET 类型只能出现在 `AtomSSH.Session`；City 引用不得成为绕开该边界的通道。
   - SSH client、SFTP channel、PTY、端口转发 listener 是短生命周期运行时对象，不得注册成 City State 的长期事实，也不得进入 ViewModel。
   - `CredentialRef` 是稳定引用，档案结果和普通配置包可携带。`CredentialLease` 仅供 Session 单次认证取用，须在认证结束时释放。投影、界面结果、日志和诊断仅使用完成业务所需的引用或安全摘要，禁止包含密码、私钥和口令。
   - Core 保持零 City 引用。

## 4. 两个审计维度

AtomSSH 模块维度：

- `Core`：产品内核，模型、值对象、端口、错误、纯领域规则。
- `Application`：用户用例编排（profile、session、SFTP、transfer、network、port forward、snippet、settings、import/export）。
- `Network`：连接路径规划与诊断实现。
- `Session`：SSH 运行时（连接、认证、Host Key、PTY、SFTP channel、端口转发）。
- `Transfer`：传输调度、worker、进度、取消、历史。
- `Infrastructure`：配置、凭据、known hosts、日志、本地持久化。
- `Desktop`：City Host 与生产组合根已实现，Avalonia/AtomUI 界面接入见后续单元。
- `Engineering`：测试项目、构建、发布脚本；非业务程序集，但纳入工程能力审计。

逐场景审计时，先查阅[City 模块选用指南](../../external/AtomUI.City/docs/guides/module-selection.md)，按业务或工程场景定位候选模块，再依据固定版本的公开合同、源码和测试核实适用性。

City 能力维度：

- 运行时基础：`Core`（Host/Module/ApplicationScope）、`Mvvm`（ViewModelBase/ActivationScope/Command）、`Routing`（路由图/参数/journal）、`Presentation`（WindowSession/View 注册/Outlet/UI 命令工厂/Root-Child）。
- 应用能力：`State`（只读状态投影/Observe/OwnerWrite）、`EventBus`、`Data`（HTTP/gRPC/SignalR transport）、`Security`（应用主体/权限/Route Guard）、`Localization`（语言包/revision/切换）。
- 扩展能力：`PluginSystem`（插件包、加载及卸载）。
- 工程能力：`Build`（含内部 `Build.Tasks`，负责 RESX→locpack、manifest 和构建诊断）、`Generators`（View/Localization/DI 注册生成）、`Testing`、`Cli`、`Templates`。

## 5. 状态图例

| 标记 | 含义 |
| --- | --- |
| `已` | 已采用，已有实现和自动化证据。 |
| `审-H` | 尚未形成结论，高优先级审计。 |
| `审-M` | 尚未形成结论，中优先级审计。 |
| `审-L` | 尚未形成结论，低优先级或当前无业务触发面。 |
| `拟用`、`拟适`、`拟否` | 待整体评审的建议，分别表示直接使用、经适配或组合根使用、沿用 AtomSSH 现有合同。 |
| `定` | 采用方案已评审定案，实施和验收纳入总体方案。 |
| `适` | 审计后决定通过 adapter、组合根或标准 .NET 合同间接使用。 |
| `否` | 审计后明确不采用，并已记录原因。 |
| `阻` | 已核实 City 合同或能力缺口。可以附修复建议，处置方式待整体评审。 |
| `修` | City 修复方案已评审定案，其验收和版本升级是相应场景施工的前置条件。 |

`审-*` 只表示审计优先级，不预设结论，也不授权增加项目引用。

## 6. 当前事实基线

- Phase 12 基线为零 AtomUI、零 AtomUI.City 引用。Desktop 的实际接入范围见第 14 节。
- Phase 12 已记录构建、自动化测试与边界扫描结果。SFTP 正常路径、转发真实启停及经跳板连接内网目标仍待真实环境验证。多跳连接的验收须覆盖从选路到实际连接的完整路径。[Phase 12 验收记录](acceptance-log.md)
- 已预登记的撞名与语义冲突清单（审计相关单元时必须逐一裁决，不得绕过）：
  - `OperationResult<T>`：AtomSSH.Core 表达业务结果。已在固定 City revision 核实 `OperationExecutionResult` 表达命令执行结果。见 [Core 审计](city-audit/core.md)。
  - `ICredentialStore` / `ICredentialResolver` / `CredentialRef` / `CredentialLease`：分别核对 AtomSSH 外部 SSH 凭据与 City.Security 的应用主体语义，再决定场景是否需要该能力。
  - `IConnectionRoutePlanner` 等 Core 端口与 City Routing 的 route 概念：SSH 连接路径 ≠ 页面导航路由，语义不同，需在 `Desktop × Routing` 与 `Application × Routing` 中显式划界。

## 7. 主矩阵

### 7.1 运行时基础与交互能力

Core 行沿用零 City 引用的既有边界。`已` 指有自动化证据的接入。其余模块的待评审选型以“拟”标记，依赖尚未满足的合同标为 `阻`。

| AtomSSH \ City | Core | Mvvm | Routing | Presentation | State | EventBus | Localization |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Core | 否 | 否 | 否 | 否 | 否 | 否 | 否 |
| Application | 拟适 | 拟否 | 拟否 | 拟否 | 阻 | 拟适 | 拟否 |
| Network | 拟适 | 拟否 | 拟否 | 拟否 | 拟否 | 拟否 | 拟否 |
| Session | 拟适 | 拟否 | 拟否 | 拟否 | 拟否 | 拟否 | 拟否 |
| Transfer | 拟适 | 拟否 | 拟否 | 拟否 | 阻 | 拟适 | 拟否 |
| Infrastructure | 拟适 | 拟否 | 拟否 | 拟否 | 拟否 | 拟否 | 拟否 |
| Desktop | 已 | 拟用 | 拟用 | 拟用 | 拟适 | 拟用 | 拟用 |
| Engineering | 拟适 | 拟适 | 拟适 | 拟适 | 拟适 | 拟适 | 拟适 |

Application 与 Transfer 的 State 接入共用 [City State 写入隔离主记录](city-audit/application.md#city-state-写入隔离)。

### 7.2 数据、安全与扩展能力

| AtomSSH \ City | Data | Security | PluginSystem |
| --- | --- | --- | --- |
| Core | 否 | 否 | 否 |
| Application | 拟否 | 拟否 | 拟否 |
| Network | 拟否 | 拟否 | 拟否 |
| Session | 拟否 | 拟否 | 拟否 |
| Transfer | 拟否 | 拟否 | 拟否 |
| Infrastructure | 拟否 | 拟否 | 拟否 |
| Desktop | 拟否 | 拟否 | 拟否 |
| Engineering | 拟否 | 拟否 | 拟否 |

`Security` 列的高优先级来自第 6 节撞名清单，其业务需求和边界纳入总体方案评审。

### 7.3 工程能力

| AtomSSH \ City | Build | Generators | Testing | Cli | Templates |
| --- | --- | --- | --- | --- | --- |
| Core | 否 | 否 | 否 | 否 | 否 |
| Application | 拟否 | 拟否 | 拟否 | 拟否 | 拟否 |
| Network | 拟否 | 拟否 | 拟否 | 拟否 | 拟否 |
| Session | 拟否 | 拟否 | 拟否 | 拟否 | 拟否 |
| Transfer | 拟否 | 拟否 | 拟否 | 拟否 | 拟否 |
| Infrastructure | 拟否 | 拟否 | 拟否 | 拟否 | 拟否 |
| Desktop | 拟适 | 已 | 拟适 | 拟否 | 拟否 |
| Engineering | 拟用 | 已 | 拟用 | 拟否 | 拟否 |

Build.Tasks 随 Build 核对。Core 为 `否`，Application、Infrastructure、Network、Session、Transfer 为 `拟否`，Desktop 为 `拟适`。若采用资源包，Desktop 经 Build 的 targets 编译 RESX，工程侧验证编译产物和诊断。

### 逐模块核对依据

本轮合同审计采用 City `7f273ea9b9c2f022b9d4116b1af163641fe0dd9e`。主仓提交固定子模块到 `48fd099295de8634b528e5b3a9dfe4bc4bf3ccac`，其中包含用于查找候选模块的选用指南。两提交的 `src/`、`tests/`、`docs/modules/` 与 `docs/decisions/` 内容一致。核对原审计版本时，可从 [City 项目清单](../../external/AtomUI.City/README.md#package-model)进入合同与实现。

固定提交在 `src/` 直属项目中共有 16 个。主矩阵维持 15 个能力列（含 PluginSystem），Build 列另核对内部项目 Build.Tasks。指南列出 Build.Tasks，未单列 PluginSystem。七个业务模块共核对 **105 个能力单元，另有 7 项 Build.Tasks 判断**。Engineering 行记录跨项目工具链，单独统计。各行涉及的不同场景可在[七份专项矩阵](#模块审计)中逐项回查。

| City 项目 | 在本轮判定中采用的合同边界 | 固定版本证据 |
| --- | --- | --- |
| Core | 宿主按注册与依赖顺序启停。StopAsync 的调用方令牌控制等待，业务收尾仍需 Transfer、Session 分别交付结果。 | [合同](../../external/AtomUI.City/docs/modules/core/hosting.md) · [实现](../../external/AtomUI.City/src/AtomUI.City.Core/Hosting/DefaultApplicationHost.cs) · [测试](../../external/AtomUI.City/tests/AtomUI.City.Core.Tests/ApplicationHostModuleLifecycleTests.cs) |
| Mvvm | 激活用来管理页面查询和订阅。界面取消要经用例传递到目标尝试或任务，已受理的任务独立于页面。 | [合同](../../external/AtomUI.City/docs/modules/mvvm/api-contracts.md) · [实现](../../external/AtomUI.City/src/AtomUI.City.Mvvm/ActivationScope.cs) · [测试](../../external/AtomUI.City/tests/AtomUI.City.Mvvm.Tests/ActivationScopeTests.cs) |
| Routing | 导航提交和回执确定页面位置。SSH 选路及档案与标签的业务匹配保留独立合同。 | [合同](../../external/AtomUI.City/docs/modules/routing/api-contracts.md) · [实现](../../external/AtomUI.City/src/AtomUI.City.Routing/RouteRegistry.cs) · [测试](../../external/AtomUI.City/tests/AtomUI.City.Routing.Tests/NavigationCommitReceiptTests.cs) |
| Presentation | Outlet 在 UI 线程提交视图，关闭来源决定能否拒绝。关闭等待、视图释放和终止远端 I/O 分别处理。 | [合同](../../external/AtomUI.City/docs/modules/presentation/lifecycle.md) · [实现](../../external/AtomUI.City/src/AtomUI.City.Presentation/WindowSession.cs) · [测试](../../external/AtomUI.City/tests/AtomUI.City.Presentation.Tests/RouteOutletTests.cs) |
| State | Observe 交付现值与变化，适合页面投影。OwnerWrite 的读取与释放隔离影响 Application 和 Transfer，统一跟踪[缺口主记录](city-audit/application.md#city-state-写入隔离)。 | [合同](../../external/AtomUI.City/docs/modules/state/application-state.md) · [实现](../../external/AtomUI.City/src/AtomUI.City.State/ApplicationStateRegistry.cs) · [测试](../../external/AtomUI.City/tests/AtomUI.City.State.Tests/ApplicationStateTests.cs) |
| EventBus | 进程内送达与订阅期限适合刷新通知。部分导入、文件提交和历史修复仍以用例或仓储的结果为准。 | [合同](../../external/AtomUI.City/docs/modules/eventbus/api-contracts.md) · [实现](../../external/AtomUI.City/src/AtomUI.City.EventBus/EventChannelRuntime.cs) · [测试](../../external/AtomUI.City/tests/AtomUI.City.EventBus.Tests/EventDispatchAndFailurePolicyTests.cs) |
| Data | 请求管线服务于应用传输。本地文件原子提交、SFTP 流和跳板 TCP 诊断需要各自端口的交付语义。 | [合同](../../external/AtomUI.City/docs/modules/data/api-contracts.md) · [实现](../../external/AtomUI.City/src/AtomUI.City.Data/HttpDataTransport.cs) · [测试](../../external/AtomUI.City/tests/AtomUI.City.Data.Tests/DataPipelineTests.cs) |
| Security | 应用身份、权限及策略可用于应用授权。本产品的 SSH 凭据、主机密钥比对及单次认证均在协议端点发生。 | [合同](../../external/AtomUI.City/docs/modules/security/api-contracts.md) · [实现](../../external/AtomUI.City/src/AtomUI.City.Security/PermissionRegistry.cs) · [测试](../../external/AtomUI.City/tests/AtomUI.City.Security.Tests/PermissionRegistryTests.cs) |
| Localization | 运行时查资源和文化切换服务于 Desktop 文案。SSH 终端读写使用当次通道的有效编码。 | [合同](../../external/AtomUI.City/docs/modules/localization/api-contracts.md) · [实现](../../external/AtomUI.City/src/AtomUI.City.Localization/LocalizationService.cs) · [测试](../../external/AtomUI.City/tests/AtomUI.City.Localization.Tests/LocalizationServiceTests.cs) |
| PluginSystem | 动态插件的发现、启停及卸载有独立生命周期。冻结清单中的七个业务模块均随应用静态组装。 | [合同](../../external/AtomUI.City/docs/modules/plugins/overview.md) · [实现](../../external/AtomUI.City/src/AtomUI.City.PluginSystem/PluginRuntime.cs) · [测试](../../external/AtomUI.City/tests/AtomUI.City.PluginSystem.Tests/PluginPackageTests.cs) |
| Build | MSBuild 导入 targets，交付资源和应用清单。Desktop 如采用本地化则经该入口编译，产品运行时无需访问构建对象。 | [合同](../../external/AtomUI.City/docs/modules/build/msbuild-integration.md) · [实现](../../external/AtomUI.City/src/AtomUI.City.Build/buildTransitive/AtomUI.City.Localization.targets) · [测试](../../external/AtomUI.City/tests/AtomUI.City.Build.Tests/PackageMetadataTests.cs) |
| Build.Tasks | Build targets 加载内部任务。RESX 编译和构建诊断在构建期验收。不向七个生产模块注入任务对象。 | [合同](../../external/AtomUI.City/docs/modules/build/msbuild-integration.md) · [实现](../../external/AtomUI.City/src/AtomUI.City.Build.Tasks/CompileResxToLocPackTask.cs) · [测试](../../external/AtomUI.City/tests/AtomUI.City.Build.Tasks.Tests/ManifestTaskTests.cs) |
| Generators | 现有 Desktop 模块注册清单已经验收，视图生成有单独的生成器和测试。新增界面须验证实际映射。 | [合同](../../external/AtomUI.City/docs/modules/generators/api-contracts.md) · [实现](../../external/AtomUI.City/src/AtomUI.City.Generators/Presentation/PresentationViewRegistrarSourceBuilder.cs) · [测试](../../external/AtomUI.City/tests/AtomUI.City.Generators.Tests/PresentationViewRegistrarSourceBuilderTests.cs) |
| Testing | TestHost 和可控调度适用于宿主、导航与通知的自动化验证。远端服务器和各 OS 的窗口验收仍使用真实环境。 | [合同](../../external/AtomUI.City/docs/modules/testing/api-contracts.md) · [实现](../../external/AtomUI.City/src/AtomUI.City.Testing/TestHost.cs) · [测试](../../external/AtomUI.City/tests/AtomUI.City.Testing.Tests/TestHostTests.cs) |
| Cli | 外部命令用于创建、生成、构建项目。业务模块和八个页面没有创建 City 工程的入口。 | [合同](../../external/AtomUI.City/docs/modules/cli/api-contracts.md) · [实现](../../external/AtomUI.City/src/AtomUI.City.Cli/CliApplication.cs) · [测试](../../external/AtomUI.City/tests/AtomUI.City.Cli.Tests/CliGenerationCommandTests.cs) |
| Templates | 模板渲染和生成预览适用于创建项目。用户的命令片段、主机档案及转发规则各有独立持久化格式。 | [合同](../../external/AtomUI.City/docs/modules/templates/api-contracts.md) · [实现](../../external/AtomUI.City/src/AtomUI.City.Templates/GenerationTemplateRenderer.cs) · [测试](../../external/AtomUI.City/tests/AtomUI.City.TemplateSmokeTests/GenerationTemplateRendererTests.cs) |

宿主和工作区的所有权还分别参照[Core 独立于 UI 的决议](../../external/AtomUI.City/docs/decisions/0003-keep-core-ui-independent.md)、[激活范围内的异步工作](../../external/AtomUI.City/docs/decisions/0010-activation-scoped-structured-concurrency.md)和[父子视图的所有权](../../external/AtomUI.City/docs/decisions/0011-presentation-root-child-ownership.md)。

**审计结果。** 组合根现有 Host 注册及模块目录生成沿用既有验收。Application 与 Transfer 的共享只读投影各占一个 `阻` 单元，对应同一项 City State 缺口。Desktop 可先通过 Application 查询快照。其余拟用、拟适、拟否保持待整体评审。发布平台、托盘保活和远端复制的桌面入口等事项沿用各自的产品范围与专项记录。

## 8. 选型与实施顺序

本节给出整体评审采用的建议顺序。各场景的产品范围与技术方案通过评审后另行安排实施。

1. **内层依赖。** Core 保持纯领域模型和端口。Application、Infrastructure、Network、Session、Transfer 的服务注册和退出流程由 Desktop 通过 City Host 接线。内层继续使用 .NET 的 `CancellationToken`、DI 和异步合同。
2. **数据与安全。** 本机文件提交、SSH 凭据、Host Key、路由和远程协议保留现有业务端口。City Data 面向 HTTP/gRPC/SignalR，City Security 的应用主体与服务器登录凭据生命周期不同。当前产品没有插件加载、CLI 模板生成的运行时诉求。[City 能力列表](../../external/AtomUI.City/README.md#package-model)
3. **窗口与投影。** 建议 Desktop 采用 City Mvvm、Routing、Presentation 管理工作区、页面、回执和窗口作用域。Application/Transfer 给出已提交事实及业务 ID，组合根将变更接入 City EventBus，用例成功与否以直接返回的提交结果为准。固定 revision 的 City State 写入与释放隔离为 `阻`。建议在只读合同通过回归后接入，业务用例仍可直接查询所有者的快照。Desktop 仅持有所属窗口的订阅。[City EventBus 合同](../../external/AtomUI.City/src/AtomUI.City.EventBus/IEventBus.cs) · [State 缺口](city-audit/application.md#city-state-写入隔离)
4. **文字与工程。** Desktop 的文案可采用 City Localization 和 Build 的资源编译链，首个中文资源包即能独立验收，多语言发布范围另行确定。已有模块目录继续用 Generators，新增视图注册仍需单独验证。工程侧使用 City Testing 验证 Host、路由和窗口生命周期，保留七个原生测试项目的业务回归。工程行的“适”表示通过宿主或测试覆盖该能力。[Localization](../../external/AtomUI.City/docs/modules/localization/api-contracts.md) · [Build](../../external/AtomUI.City/docs/modules/build/api-contracts.md) · [Testing](../../external/AtomUI.City/docs/modules/testing/api-contracts.md)
5. **交付批次。** 先验证可独立交付的主机资产及凭据合同，接入 Application 和持久化入口，再接 Desktop 正常启动和主机库。其余按终端与信任、SFTP 与后台队列、转发与代理、监控与设置的顺序推进。每批记录可运行入口、回归测试和未覆盖场景。平台运行时按目标平台验收。本机主密码保险库首版待定，若更改本地保护方式需核查存量数据。完整凭据换机迁移延后。

## 9. 业务场景与讨论顺序

模块审计从洋葱模型的内层开始，顺序为 **Core → Application → Infrastructure → Network → Session → Transfer → Desktop**。七份模块记录见第 14 节。跨模块场景在总体评审时沿下列议程核对。

场景清单来自 [产品功能设计](../product/features.md)和[七模块职责清单](../modules/overview.md#6-七模块工程职责清单)。复核同时检查设计稿附带的业务与交互说明、公开端口和失败路径。下表链接模块证据，分别覆盖已核实的实现缺口、首版范围待定项和平台验收条件。一个场景可涉及多个矩阵单元，同一合同也可被多个场景复用。

| 场景 | 优先讨论的问题 |
| --- | --- |
| [应用启动和完整退出](city-audit/desktop.md#窗口确认与应用退出) | 设置校验、窗口关闭确认，[托盘保活](city-audit/desktop.md#托盘保活与设置生效)、SSH、转发和传输收尾。 |
| [工作台和功能页切换](city-audit/desktop.md#工作台路由与视图激活) | 窗口、页面导航、弹窗、页面返回及会话标签的关系。 |
| [主机与会话配置管理](city-audit/application.md#主机组织与重复连接) | 分组、批量范围、删除引用检查、重复连接和跨页更新。 |
| [打开终端、断开和重连](city-audit/session.md#会话分屏与-sftp-通道的所有权) | 会话与分屏通道的归属、连接取消、状态和 PTY 释放。 |
| [SFTP 浏览](city-audit/desktop.md#双栏-sftp-浏览和刷新) | 会话切换、双栏焦点和目录刷新，页面退出时如何处理短操作。 |
| [传输队列和历史](city-audit/transfer.md#入队取消与退出) | 提交、进度、取消、重试、退出与恢复，以及展示状态的归属。 |
| [远端复制](city-audit/transfer.md#目标文件提交与失败恢复) | 执行计划、队列接入、目标文件提交和失败恢复。 |
| [凭据、known hosts 和信任交互](city-audit/application.md#钥匙串管理入口) | [首次信任](city-audit/application.md#host-key-信任)、凭据输入、引用，以及[保险库边界](city-audit/infrastructure.md#钥匙串保险库的产品边界)。 |
| [跳板机、代理和网络诊断](city-audit/network.md#前置代理与跳板路径组合) | 代理与跳板组合、可达性结果及 SSH 路径与页面导航的边界。 |
| [端口转发](city-audit/session.md#随会话与常驻转发) | 启停与报错、规则运行归属、关联连接和窗口关闭的影响。 |
| [命令片段](city-audit/application.md#命令片段的发送目标与编码) | 当前通道目标、终端编码和批量范围。 |
| [设置、外观和语言](city-audit/desktop.md#托盘保活与设置生效) | 持久化、生效时机、首版语言范围和界面更新。 |
| [导入导出](city-audit/infrastructure.md#导入预览校验与部分提交) | 格式范围、预检、确认、部分提交后刷新与脱敏。 |
| [监控和诊断](city-audit/desktop.md#监控与诊断范围) | 按已定的 Linux 主机实时面板及本次运行事件流，核对采集状态、刷新与生命周期。 |
| [工程交付](city-audit/desktop.md#跨平台验收) | 按已定场景确定源码生成、构建、测试和发布所需合同。 |

逐场景形成结论。所有场景都要有明确方案；剩余矩阵单元按实际用途补齐采用理由，或合并记录无触发场景的理由。最后统一评审窗口与业务生命周期、数据归属、依赖方向、版本及缺陷处置，再确定施工顺序。

## 10. 每个场景的必答问题

1. **先确认场景和归属。** 用户发起什么操作，期望什么结果，现有哪些 AtomSSH 合同，哪个模块拥有业务状态和生命周期？
2. **判断是否需要 City。** 现有 AtomSSH 合同或 .NET、Avalonia、AtomUI 能力能否满足。记录采用 City 的需求与收益，或继续走现有机制的理由。
3. **按固定 revision 核实 City 能力。** 查 Feature、ADR、公开 API、源码和测试。核对正常路径、取消、并发、失败和释放行为，记录证据、能力缺口、已知缺陷或合同冲突。
4. **决定技术方案。** 明确采用方式、直接引用的项目、数据与资源归属、变更的公开合同、文档和版本依赖。若需 City 修复，按第 11 节确定处理方案和验收。
5. **回填矩阵。** 在场景记录里链接相关矩阵单元，记录决策、待定项、与其他场景的依赖和验收用例。多个场景共用一项能力时，核对各自约束是否一致。

单个场景或单元的结论用于总体方案评审。施工入口以第 13 节的总体定稿条件为准。

## 11. City 能力缺陷与处置

讨论阶段记录受影响场景、City revision、Feature ID、源码或测试证据及预期合同，待处置的单元标记为 `阻`。评审决定 City 修复、调整场景方案或采用现有合同。选择修复时，记录责任归属、修复范围、验收和版本依赖，将单元标记为 `修`。

总体方案定稿后，按计划先在 City 完成修复和验证，再升级 `external/AtomUI.City` 到通过验证的提交。AtomSSH 验证回归后继续相应场景施工。

## 12. 单元决策记录格式

每个模块单独维护一份审计文档，在本文第 14 节登记。每个场景单独成节，跨模块问题在归属模块保留主记录，其他模块链接同一场景。记录至少包含：

| 字段 | 内容 |
| --- | --- |
| 业务场景与 Matrix ID | 场景及相关单元，例如应用退出涉及 `Desktop × CITY-CORE`。 |
| AtomSSH 现状 | 关键类型、所有权、生命周期、文档约束。 |
| City 需求与证据 | 是否有采用需要、对应 Feature/ADR 和 revision、现有约束和缺陷。 |
| 冲突与收益 | 解决的问题、成本和涉及的架构约束。 |
| 决策 | 直接采用 / adapter / 组合根 / 标准 .NET 合同 / 不采用 / City 先补齐。 |
| 依赖方式 | 具体项目引用与依赖方向。 |
| 实施范围 | 用「AtomSSH 需要补齐」和「AtomUI.City 需要补齐」两列记录各方改动。某方无需改动时，该列留空。 |
| 验收证据 | 测试、构建、扫描、人工 UI 验证。 |
| 文档 | 引用所依据的 AtomSSH 冻结条目和 City 能力合同。涉及基准变更时按第 2 节登记。 |
| 状态 | 讨论中、已定案、待 City 修复，或施工与验收状态。 |

## 13. 总体定稿与施工条件

- 从[七模块职责索引](../modules/overview.md#6-七模块工程职责清单)定位冻结的职责。在对应专项矩阵记录技术方案和双方需补齐的问题，主矩阵汇总覆盖情况与结论，再确认施工顺序。
- 开始完整施工前，确认全部场景和关联单元都有评审结论，跨场景合同、缺陷处置方案、依赖顺序和验收标准已经明确。带“拟”的建议、尚在审计的单元及 `阻` 项均须记录评审结论，已定案的 `修` 项写明施工前置条件。
- 整体方案经用户确认后，按批准的依赖顺序实施 City 修复及 AtomSSH 工程改动。需要新决策时回到场景评审，同步修订总体方案。
- 每次提交应能回溯到矩阵单元；不得用"顺手重构"扩大迁移范围。
- AtomSSH 自动门禁通过后只能标记 `Automated`；涉及真实桌面交互时，必须完成人工 UI 验证才能标记 `Done`。
- 新增 AtomSSH 模块或 City 能力模块时，必须先扩展本文矩阵。
- 边界扫描依据已定稿方案核对 City 引用和各模块依赖。
- 一项迁移完成后，在对应专项矩阵登记验收证据，并更新主矩阵状态。涉及 City 合同变更时，同步相应的 City 正式文档。

## 14. 当前专项记录

### 模块审计

开放编辑的八份文件为[本主矩阵](city-migration-matrix.md)及下表逐一列出的七份模块专项矩阵。

| 模块 | 文档 | 既有事实与待评审建议 |
| --- | --- | --- |
| Core | [Core 审计](city-audit/core.md) | 25 项已确认职责逐场景核对，15 个 City 能力单元及 Build.Tasks 均为 `否` |
| Application | [Application 审计](city-audit/application.md) | 打开与批量删除按业务标识归并和复核，保存后通知刷新。只读投影跟踪 State 阻塞。 |
| Infrastructure | [Infrastructure 审计](city-audit/infrastructure.md) | 档案、条件信任写入、配置包部分提交及任务恢复沿用本地仓储合同。 |
| Network | [Network 审计](city-audit/network.md) | 候选与多跳路径由 Network 规划，TCP 观测独立于页面路由及后续 SSH 握手。 |
| Session | [Session 审计](city-audit/session.md) | 逐跳认证、通道、监听器及取消后的资源释放由 Session 管理，Host 协调应用退出。 |
| Transfer | [Transfer 审计](city-audit/transfer.md) | 队列按任务及执行管理取消、提交与重试。跨页投影与 Application 共用 State 缺口。 |
| Desktop | [Desktop 审计](city-audit/desktop.md) | 八页和三个跨页流程已核对，Host 与模块目录已有验收。共享状态及各平台真实窗口仍有验收条件。 |

本轮执行 `dotnet test AtomSSH.slnx --no-restore -m:1`，现有 70 项测试全部通过。Core 4、Application 7、Infrastructure 14、Network 7、Session 24、Transfer 9、Desktop 5。构建报告 SSH.NET 2025.1.0 的两条 NU1903 依赖告警。上述 City 证据按固定版本合同、源码和测试文件核对。新增场景的故障注入、真实 SSH/SFTP 及平台窗口验收列在相应专项记录中，留待实施验证。

### 既有实施验收

应用启动、窗口生命周期和业务运行时退出仍需纳入总体方案评审。

| Matrix ID | 文档 | 状态 |
| --- | --- | --- |
| `Desktop × CITY-CORE` | [Desktop Host 与组合根](desktop-city-core.md) | Automated |
| `Engineering × CITY-GENERATORS` | [Desktop 模块目录生成](desktop-city-core.md) | Automated（模块目录） |

## 15. 子模块与工程管理规则

- AtomUI.City 以 Git 子模块固定在 `external/AtomUI.City`；升级 revision 属于矩阵级事件，必须在专项记录中登记适配点与回归证据。
- 持续集成 checkout 主仓时必须显式 `submodules: recursive`。
- AtomUI 视觉组件经 NuGet 引入，版本记录在 `Directory.Packages.props`；视觉组件选型基线：优先语义匹配的 AtomUI 控件，不强行替换仍合适的 Avalonia 布局原语，不引入独立 DataGrid 包除非专项评估通过。

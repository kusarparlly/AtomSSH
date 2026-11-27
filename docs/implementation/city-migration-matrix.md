# AtomSSH × AtomUI.City 迁移主矩阵

> **待整体评审。** 第 7 节列出框架适配建议。用户已确定 AtomUI 作为视觉库、AtomUI.City 作为应用框架，并已确认 [Desktop 阶段的施工铁律](#施工铁律)。已验收的工程事实见第 14 节。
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
- Phase 12 记录了当时的构建、自动化测试与边界扫描结果。后续用本机协议服务验过独立 SFTP、会话转发启停，以及经过两级跳板从档案选路到目标登录的完整路径。部署环境的验收另行登记。[Phase 12 验收记录](acceptance-log.md) · [多跳连接验收](city-audit/session.md#多跳连接的身份凭据与取消)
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
| Application | 拟适 | 拟否 | 拟否 | 拟否 | 拟适 | 拟适 | 拟否 |
| Network | 拟适 | 拟否 | 拟否 | 拟否 | 拟否 | 拟否 | 拟否 |
| Session | 拟适 | 拟否 | 拟否 | 拟否 | 拟否 | 拟否 | 拟否 |
| Transfer | 拟适 | 拟否 | 拟否 | 拟否 | 拟适 | 拟适 | 拟否 |
| Infrastructure | 拟适 | 拟否 | 拟否 | 拟否 | 拟否 | 拟否 | 拟否 |
| Desktop | 已 | 拟用 | 拟用 | 拟用 | 拟适 | 拟用 | 拟用 |
| Engineering | 拟适 | 拟适 | 拟适 | 拟适 | 拟适 | 拟适 | 拟适 |

Application 与 Transfer 按现有 State 公开 API 评审接入。City 单独跟踪只读隔离缺陷，修复保持公开 API 兼容，AtomSSH 可独立推进。[City State 写入隔离主记录](city-audit/application.md#city-state-写入隔离)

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

**审计结果。** 组合根现有 Host 注册及模块目录生成沿用既有验收。其余标“拟”的框架适配建议待整体评审。平台、凭据、窗口与托盘、传输及常驻转发的结论见[首版已确认的实施决议](#首版已确认的实施决议)。

## 8. 选型与实施顺序

以下选型按各场景的评审结论落实。Desktop 阶段按本节已确认的施工铁律组织交付，开工条件见第 13 节。

1. **内层依赖。** Core 保持纯领域模型和端口。Application、Infrastructure、Network、Session、Transfer 的服务注册和退出流程由 Desktop 通过 City Host 接线。内层继续使用 .NET 的 `CancellationToken`、DI 和异步合同。
2. **数据与安全。** 本机文件提交、SSH 凭据、Host Key、路由和远程协议保留现有业务端口。City Data 面向 HTTP/gRPC/SignalR，City Security 的应用主体与服务器登录凭据生命周期不同。当前产品没有插件加载、CLI 模板生成的运行时诉求。[City 能力列表](../../external/AtomUI.City/README.md#package-model)
3. **窗口与投影。** 建议 Desktop 采用 City Mvvm、Routing、Presentation 管理工作区、页面、回执和窗口作用域。Application/Transfer 给出已提交事实及业务 ID，组合根将变更接入 City EventBus，用例成功与否以直接返回的提交结果为准。业务用例可查询所有者的快照，消费者通过现有公开 API 观察变化。Desktop 仅持有所属窗口的订阅。[City EventBus 合同](../../external/AtomUI.City/src/AtomUI.City.EventBus/IEventBus.cs) · [State 缺口](city-audit/application.md#city-state-写入隔离)
4. **文字与工程。** Desktop 的文案可采用 City Localization 和 Build 的资源编译链，首版交付简体中文和英文资源包，分别验收首次跟随系统和手动切换。已有模块目录继续用 Generators，新增视图注册仍需单独验证。工程侧使用 City Testing 验证 Host、路由和窗口生命周期，保留七个原生测试项目的业务回归。工程行的“适”表示通过宿主或测试覆盖该能力。[Localization](../../external/AtomUI.City/docs/modules/localization/api-contracts.md) · [Build](../../external/AtomUI.City/docs/modules/build/api-contracts.md) · [Testing](../../external/AtomUI.City/docs/modules/testing/api-contracts.md)

### 施工铁律

**Desktop 阶段必须按用户可独立验收的业务流程分批交付。每批按洋葱依赖组织模块内的工作，并从 Desktop 正常入口验收用户可观察的结果。**

1. **划定本批流程。** 从冻结的业务能力清单选取一条流程，写明用户从哪里进入、做什么、应看到什么结果。按七模块职责清单定位这条流程实际涉及的模块和交接点，复用已有实现，只补齐影响本批交付的缺口。
2. **先明确共享契约。** 多个流程共同依赖的契约，应在第一个使用它的流程施工前统一归属和调用约定。例如，同主机终端分屏由 Session 管理共享连接及每侧通道的释放。首版 SFTP 标签单独建立 SSH 连接，验收时分别关闭终端和 SFTP 并验证另一侧可以继续使用。[Session 专项记录](city-audit/session.md#会话分屏与-sftp-通道的所有权)
3. **按依赖接通本批流程。** 从流程所需的内层模型与端口开始，接入用例和实际服务，最后由 Desktop 完成组装和交互。Desktop 从首批参与。七模块的审计顺序不构成逐个完工的前置条件。
4. **按用户结果收口。** 每批记录可运行入口、预期与实际结果、模块回归测试以及未覆盖场景。涉及真实桌面交互的流程须从应用正常入口完成人工验收，按第 13 节登记证据后进入下一批。

**首批交付主机库的保存与恢复。** 用户正常启动 AtomSSH，在主机库新建并保存一台主机，退出并重新启动应用后，仍能找到该主机，已保存的配置与保存前一致。对引用已有凭据的主机，还须验证重启后引用仍然有效。本批核对 Core 的主机与凭据引用契约、Application 的保存和查询、Infrastructure 的持久化，并通过 Desktop 主窗口验收。

**后续交付顺序**为终端与主机信任 → SFTP 与后台传输队列 → 端口转发与代理 → 监控与设置。每个领域内继续按上述规则拆分可验收的用户流程。Windows、macOS 和 Linux 分别验收运行时行为和凭据存取，Windows 另行验证存量 DPAPI 凭据迁移。完整凭据换机迁移延后。

### 首版已确认的实施决议

下表登记本次对冻结基准中待定范围的评审结论。各模块在链接的场景中记录分工、现状和待验收行为。

| 场景 | 已确认的行为与专项记录 |
| --- | --- |
| 三平台交付 | Windows、macOS、Linux 首版同批交付，GitHub CI/CD 并行构建三端产物。AtomSSH 负责各平台真实窗口与凭据存取验收。[Desktop](city-audit/desktop.md#跨平台验收) |
| 凭据存储 | 三端使用各自的用户应用目录，Infrastructure 统一加解密，负责存量 DPAPI 凭据迁移。[Infrastructure](city-audit/infrastructure.md#跨平台安全存储) |
| 可选主密码 | 钥匙串主密码默认关闭，系统安全保管解锁密钥。用户启用后须以主密码解锁，私钥自身的口令独立生效。[钥匙串](city-audit/infrastructure.md#钥匙串保险库的产品边界) |
| 空闲锁定 | 启用主密码后，默认连续 15 分钟无用户操作即锁定，时长可调。后台活动不续时，已认证的连接继续使用，需再次读取受保护凭据时提示解锁。[Desktop](city-audit/desktop.md#06-钥匙串与主机指纹确认) |
| 有传输时关窗 | 用户关闭最后一个窗口时，展示运行和排队数，等待选择期间传输继续。选择退出后才停止受理并保存队列结果。[Desktop](city-audit/desktop.md#窗口确认与应用退出) · [Transfer](city-audit/transfer.md#入队取消与退出) |
| 从已登录终端打开 SFTP | 首版使用官方 SSH.NET，按发起终端对应的主机档案单独建立并认证 SFTP 连接。关闭终端后 SFTP 继续。复用已认证终端连接的优化移至后续版本。[Session](city-audit/session.md#会话分屏与-sftp-通道的所有权) |
| 远端到远端复制入口 | 在 SFTP 远端文件列表右键点击源文件，选择“复制到其他主机…”。选定目标主机和目录，核对两端路径及同名文件处理策略，确认后生成一条全局传输任务。[Desktop](city-audit/desktop.md#远端到远端复制的确认与定位) |
| 全局传输并发上限 | 首版允许在“设置 → SFTP 与传输”调整上限，默认 4 项。上传、下载和远端复制共用名额，每项任务占一个。调高后可立即启动等待任务，调低后在途任务继续，直到有空位才启动下一项。[Transfer](city-audit/transfer.md#全局传输并发上限) |
| 全部暂停 | 传输队列的按钮文案为“全部暂停”。点击后，所有会话中排队的任务暂停启动，正在上传、下载或远端复制的任务也暂停传输。[Transfer](city-audit/transfer.md#暂停重连与续传范围) · [Desktop](city-audit/desktop.md#03-文件浏览与全局队列) |
| 全部恢复 | 队列暂停后按钮切换为“全部恢复”。点击后恢复所有已暂停任务，包括此前在任务行单独暂停的任务。按当前并发上限调度，原 SSH 连接和文件流仍有效的任务从暂停位置继续。暂停期间断线的任务标为“已中断”，等待用户手动重试。[Transfer](city-audit/transfer.md#暂停重连与续传范围) |
| 单项暂停与恢复 | 排队和运行中的任务都可在本行暂停。运行中的任务实际暂停后让出名额，其余任务照常调度。点击“恢复”后，名额已满则等待。取得名额且原连接和文件流仍有效时，从暂停位置继续。[Transfer](city-audit/transfer.md#暂停重连与续传范围) · [Desktop](city-audit/desktop.md#03-文件浏览与全局队列) |
| 清除已完成 | 一键清除全局队列中已成功交付的任务记录，重开传输中心后仍生效。源文件、目标文件以及失败、中断、取消等其他状态的记录均保留。[Transfer](city-audit/transfer.md#重启查询重试和主机删除共用结果) |
| 同名文件处理 | 默认自动改名并保留两份文件，任务行显示最终文件名。用户可修改全局默认值或在提交时为本次任务单独选择。重试沿用任务提交时的策略。[Transfer](city-audit/transfer.md#目标文件提交与失败恢复) · [Desktop](city-audit/desktop.md#04-设置文案和窗口关闭) |
| 最小化到托盘 | 首版提供显式入口。隐藏窗口后，SSH 会话、传输和端口转发继续运行。点击托盘图标恢复原工作区。有传输时关闭最后一个窗口沿用退出确认。[Desktop](city-audit/desktop.md#托盘保活与设置生效) |
| 常驻转发随应用启动 | 每条常驻规则提供默认关闭的“随 AtomSSH 启动”开关。应用启动时尝试启用已勾选的规则。需要解锁钥匙串或确认主机指纹的规则显示等待原因，其他规则独立启动。[Application](city-audit/application.md#候选路径代理测试和转发启停) · [Session](city-audit/session.md#随会话与常驻转发) |
| 终端分屏 | 首版支持同一主机分屏，同一条 SSH 连接为每个分屏创建独立终端通道。另一台主机在独立标签中打开，跨主机分屏留待后续版本。[Session](city-audit/session.md#会话分屏与-sftp-通道的所有权) · [Desktop](city-audit/desktop.md#01-工作台与终端标签) |
| 可复用的前置代理 | 首版支持保存和测试 SOCKS5、HTTP CONNECT 代理，多台主机可引用同一代理。修改后，新连接采用已保存的新配置。SOCKS4 暂缓。[Network](city-audit/network.md#前置代理与跳板路径组合) · [Desktop](city-audit/desktop.md#07-候选路径与代理草稿) |
| OpenSSH 导入 | 首版从 `~/.ssh/config` 导入主机档案，从 `known_hosts` 导入已知主机指纹。先预览新增项和冲突，用户确认后写入。PuTTY、CSV 和粘贴 SSH 命令导入暂缓。[Infrastructure](city-audit/infrastructure.md#导入预览校验与部分提交) |
| 快速连接 | 填写主机、端口和用户名可直接打开临时终端，沿用正式连接的认证和指纹校验。仅在用户选择“保存为主机”后写入主机库。[Application](city-audit/application.md#终端用例) |
| 主机指纹询问策略 | 默认“首次信任”，可选“每次询问”。后者在每条新 SSH 连接上确认指纹。同主机终端分屏沿用已有连接。首版新建 SFTP 连接时单独执行握手和指纹策略。两种策略遇到指纹变化都拦截并展示新旧指纹。[Application](city-audit/application.md#host-key-信任) |
| 多面板共享采集 | 同一主机档案在多个面板共享一份采样，各面板独立展示、暂停和判断告警。最后一个使用它的面板暂停或移除该主机时，停止其后台采集。[Application](city-audit/application.md#显式启用的-linux-监控与事件) |
| 最近连接记录 | 主机详情按档案保留连接开始时间、持续时长和最终结果，重启可查。历史只存会话摘要。[专项记录](city-audit/infrastructure.md#独立分组档案与设置的落盘) |
| SSH 连接详情 | 可展开查看实际路径、连接时长、服务端指纹及协议库能取得的加密、密钥交换算法。同一连接的分屏共用详情。[专项记录](city-audit/session.md#host-key-与会话状态) |
| 私钥口令 | 默认只供本次认证使用，用户主动勾选才加密保存到钥匙串。输错可重输，取消只结束本次尝试。[专项记录](city-audit/desktop.md#06-钥匙串与主机指纹确认) |
| 从选区创建命令片段 | 在终端选中文字后右键创建片段，先预览并编辑，再命名保存。保存只创建片段。[专项记录](city-audit/desktop.md#跨页发送命令片段) |
| SFTP 双栏拖放 | 本机拖到远端目录即上传，反向即下载。与按钮共用提交、同名处理和全局队列，任务行显示最终目标。[专项记录](city-audit/desktop.md#双栏-sftp-浏览和刷新) |
| 删除被引用的前置代理 | 先列出受影响主机，用户选择替换代理、明确解除引用或取消。确认后才删除，现有连接继续，后续新连接按调整后的路径建立。[专项记录](city-audit/application.md#候选路径代理测试和转发启停) |
| 工作台启停转发 | 侧栏按当前会话列出转发规则。停止后保留“已停止”卡片，可原地启动，与管理页同步显示实际状态。[专项记录](city-audit/desktop.md#08-端口转发的规则和实例) |
| 告警阈值优先级 | 面板提供默认阈值，面板内的单台主机可覆盖。另一面板独立判断同一份采样。[专项记录](city-audit/application.md#显式启用的-linux-监控与事件) |
| 未启用监控时的手动连接失败 | 在本次运行的事件流记录主机、时间、失败阶段及“用户发起”来源，保留原有采集授权。[专项记录](city-audit/application.md#显式启用的-linux-监控与事件) |
| 首版语言 | 同时交付简体中文和英文。首次启动跟随系统，设置可手动切换界面语言。终端输出继续使用通道的有效编码。[专项记录](city-audit/desktop.md#04-设置文案和窗口关闭) |
| 重建钥匙串 | 遗忘主密码时，预览将清除的凭据及引用它们的主机。用户明确确认后建立空库，保留主机档案与服务器信任记录，可重新绑定凭据。[专项记录](city-audit/infrastructure.md#钥匙串保险库的产品边界) |
| 导入私钥预览 | 保存前展示算法和对应公钥的 SHA256 指纹，标为“用户密钥指纹”。加密私钥需要口令才能解析时，引导输入。[专项记录](city-audit/desktop.md#06-钥匙串与主机指纹确认) |
| 终端选择即复制 | 提供开关，默认关闭。用户仍可通过复制快捷键或右键菜单复制，并可通过菜单从选区创建命令片段。[专项记录](city-audit/desktop.md#01-工作台与终端标签) |
| 远端登录 Shell | SSH 终端使用远端账号配置的登录 Shell，本机 Shell 偏好仅限本机。[专项记录](city-audit/session.md#会话分屏与-sftp-通道的所有权) |
| 关闭 SFTP 标签的提示 | 直接关闭标签，若有关联的后台传输，显示任务数和“查看队列”入口。有传输时关闭最后一个应用窗口仍执行退出确认。[专项记录](city-audit/desktop.md#03-文件浏览与全局队列) |
| SFTP 远端可用空间 | 按当前目录所属文件系统显示可用容量，切换挂载点后更新。服务器无法提供时显示“容量不可用”，浏览和传输继续。[专项记录](city-audit/desktop.md#双栏-sftp-浏览和刷新) |
| 传输预计剩余时间 | 总大小已知且近期速率可估算时展示预计剩余时间。启动初期显示“估算中”，暂停或中断时显示对应状态，写完后尚在提交目标时显示“正在提交”。[专项记录](city-audit/transfer.md#队列与进度投影) |
| 随会话转发缺少在线会话 | 保留规则并提示“连接主机后启动”。用户确认后正常建连，连接成功再绑定该会话。需要独立运行时由用户显式选择常驻模式。[专项记录](city-audit/application.md#候选路径代理测试和转发启停) |
| 告警触发及恢复 | 默认连续 3 次有效采样越限发出一次告警，连续 2 次有效采样回到正常范围记录一次恢复。缺失样本不算正常值。[专项记录](city-audit/application.md#显式启用的-linux-监控与事件) |
| 设置保存时机 | 语言、主题、并发上限等独立设置在完成选择后立即保存并生效。主机、代理及转发规则使用显式“保存”。保存失败保留表单输入，继续使用最后成功的配置。[专项记录](city-audit/desktop.md#04-设置文案和窗口关闭) |

本轮暂缓讨论拖动调整排队顺序，首版范围与排序规则待后续评审。

登录操作系统后自动启动 AtomSSH，本轮不考虑。

主机库多级分组及删除父组的行为本轮暂不考虑。普通分组、空组和主机归组按既定职责实施。[Application 分组记录](city-audit/application.md#分组树的预览和提交)

全局命令面板（`Ctrl+K`）本轮暂缓。

### 已确认的后续评审范围

下列 12 项已确认纳入评审。表中列出需要细化的内容，已定行为以上表为准。尚未约定的参数和交互细节在对应模块矩阵细化后回填。

| 序号 | 议题 | 细化内容与产品依据 |
| --- | --- | --- |
| 1 | 工作台导航 | 跨页显示标签、同主机分屏布局和快捷键的适用范围。[产品基准](../product/features.md#工作区与全局状态) |
| 2 | 全局状态栏 | 确定连接、上下行速率、转发和错误的统计对象与时间范围。[产品基准](../product/features.md#工作区与全局状态) |
| 3 | 主机库可达性 | 周期探测、结果展示和快照时效，包括触发条件、间隔和过期提示。[产品基准](../product/features.md#主机档案与状态口径) |
| 4 | 钥匙串存储 | 保险库文件格式、凭据摘要的保护范围及更改主密码流程。[产品基准](../product/features.md#信任和钥匙串交互) |
| 5 | 已知主机维护 | 异常指纹的筛选、陈旧信任记录的判定与清理。[产品基准](../product/features.md#凭据可用性与主机身份) |
| 6 | SFTP 双栏浏览 | 路径导航、排序、权限、符号链接及操作焦点。[产品基准](../product/features.md#双栏文件管理) |
| 7 | 传输状态与历史 | 文件行的写入标记、任务历史的时间字段和结果展示。[产品基准](../product/features.md#任务归属结果和历史) |
| 8 | 代理认证与测试 | 各协议的认证方式、握手测试目标及测试结果有效期。[产品基准](../product/features.md#路由规划与诊断口径) |
| 9 | 转发规则创建 | 创建流程、规则名称、监听端口预检及默认项。[产品基准](../product/features.md#转发端点与运行结果) |
| 10 | 监控初始值 | 默认采样周期及各指标的初始阈值。连续 3 次越限、2 次正常的计数规则已定。[产品基准](../product/features.md#面板采集和指标) |
| 11 | 外观与终端偏好 | 应用字体、强调色、终端光标与右键行为，沿用已定的右键菜单操作。[产品基准](../product/features.md#设置项的生效与保存) |
| 12 | 其他桌面设置 | 编辑器偏好及“关于”页的展示范围。[产品基准](../product/features.md#设置项的生效与保存) |

## 9. 业务场景与讨论顺序

模块审计从洋葱模型的内层开始，顺序为 **Core → Application → Infrastructure → Network → Session → Transfer → Desktop**。七份模块记录见第 14 节。跨模块场景在总体评审时沿下列议程核对，工程交付遵循[施工铁律](#施工铁律)。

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

逐场景形成结论。所有场景都要有明确方案。剩余矩阵单元按实际用途补齐采用理由，或合并记录无触发场景的理由。最后统一评审窗口与业务生命周期、数据归属、依赖方向、版本及缺陷处置，据此明确各业务流程的施工前置条件。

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

- 从[七模块职责索引](../modules/overview.md#6-七模块工程职责清单)定位冻结的职责。在对应专项矩阵记录技术方案和双方需补齐的问题，主矩阵汇总覆盖情况与结论，并按[施工铁律](#施工铁律)落实到各批的用户流程、模块分工与验收入口。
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
| Application | [Application 审计](city-audit/application.md) | 打开与批量删除按业务标识归并和复核，保存后通知刷新。通过现有 State 公开 API 交付只读投影。 |
| Infrastructure | [Infrastructure 审计](city-audit/infrastructure.md) | 档案、条件信任写入、配置包部分提交及任务恢复沿用本地仓储合同。 |
| Network | [Network 审计](city-audit/network.md) | 候选与多跳路径由 Network 规划，TCP 观测独立于页面路由及后续 SSH 握手。 |
| Session | [Session 审计](city-audit/session.md) | 逐跳认证、通道、监听器及取消后的资源释放由 Session 管理，Host 协调应用退出。 |
| Transfer | [Transfer 审计](city-audit/transfer.md) | 队列按任务及执行管理取消、提交与重试。确认退出后按交付事实保存队列结果。 |
| Desktop | [Desktop 审计](city-audit/desktop.md) | 八页和三个跨页流程已核对，Host 与模块目录已有验收。共享状态及各平台真实窗口仍有验收条件。 |

本轮执行 `dotnet test AtomSSH.slnx --no-restore -m:1`，现有 70 项测试全部通过。Core 4、Application 7、Infrastructure 14、Network 7、Session 24、Transfer 9、Desktop 5。构建报告 SSH.NET 2025.1.0 的两条 NU1903 依赖告警。上述 City 证据按固定版本合同、源码和测试文件核对。新增场景的故障注入、真实 SSH/SFTP 及平台窗口验收列在相应专项记录中，留待实施验证。

### 既有实施验收

2026-11-24 按一次授权启动已定稿首版的分批施工。首批“主机库保存与恢复”已通过 Windows 原生窗口自动化，状态为 `Automated`。后续批次按第 8 节推进；各平台人工验收单独登记。[首批范围与验收证据](city-audit/desktop.md#02-主机库与批量操作)

本批之后的窗口生命周期、退出确认与发布验收结果见本节末的首版实施记录。

2026-11-24 终端与独立 SFTP 浏览达到 `Automated`。Windows 原生窗口从主机库连接终端、核实指纹、打开 SFTP 后进入子目录。再次从主机库打开保留该目录，关闭终端后仍可刷新。回环服务器统计终端和浏览共两次成功认证。协议测试另行验证单标签连续创建、改名和删除目录。[Desktop 验收](city-audit/desktop.md#双栏-sftp-浏览和刷新) · [Session 验收](city-audit/session.md#会话分屏与-sftp-通道的所有权)

同批补齐同主机终端分屏、后台传输受理与逐项取消、单项和全部暂停与恢复、覆盖前暂存、同名改名、跨主机中转和有传输时的退出确认。Windows Release 回归共 75 项通过，Core 4、Application 7、Infrastructure 15、Network 7、Session 24、Transfer 11、Desktop 7。使用官方 SSH.NET 2026.0.0 和当前固定的 City 提交 `48fd099295de8634b528e5b3a9dfe4bc4bf3ccac`。三个运行时目标均完成发布，实测 Windows 发布目录中的 EXE 正常打开主窗口并以退出码 0 关闭。上述范围记作 `Automated`，人工交互以及 macOS、Linux 实机结果分别登记。[队列与交付证据](city-audit/transfer.md#2026-11-24-windows-自动化验收) · [三平台验收](city-audit/desktop.md#跨平台验收)

| Matrix ID | 文档 | 状态 |
| --- | --- | --- |
| `Desktop × CITY-CORE` | [Desktop Host 与组合根](desktop-city-core.md) | Automated |
| `Engineering × CITY-GENERATORS` | [Desktop 模块目录生成](desktop-city-core.md) | Automated（模块目录） |

### 2026-11-24 首版实施与发布验收

按业务流程完成主机与凭据 → 终端与信任 → SFTP 和后台队列 → 代理与转发 → 监控、导入和设置的连续施工。工作台的新建与关闭标签使用当前工作区，SFTP 的 F5 上传和 F6 下载使用当前页的选中项。工作台转发侧栏与管理页展示同一运行实例。规则绑定多个候选会话时可明确选择目标。七模块记录分别列出契约、实现入口及回归依据。

| 验证环境 | 已取得的证据 | 状态 |
| --- | --- | --- |
| Windows x64 | Release 全量测试 83 项通过，0 失败、0 跳过。Core 4、Application 7、Infrastructure 17、Network 9、Session 24、Transfer 11、Desktop 11。Windows 原生窗口连接回环 SSH，验证分屏、SFTP、后台队列、双方代理协议与转发释放。发布版在全新数据目录打开主窗口并正常退出。 | Automated |
| Ubuntu x64，WSL2 / X11 | Linux 自包含发布版在新的 XDG 目录中启动，接收自身窗口的 WM_DELETE_WINDOW 后退出码为 0。另在隔离 D-Bus、GNOME Keyring 与真实回环 SSH 上执行原生窗口业务回归，验证主机保存与重启、指纹确认、独立 SFTP、队列、两种代理、随会话转发和监控复用。凭据通过 libsecret 写入、重新打开与重建。最小 Ubuntu 安装需提供 X11 会话库 libICE、libSM，系统保险库需提供 libsecret 和可用的 Secret Service。 | Automated |
| macOS arm64 | 本地交叉发布并核对 Mach-O arm64 启动文件、随包运行时、应用清单与图标。GitHub macOS 作业已配置原生窗口冒烟和当前用户系统钥匙串回归。当前工作环境没有 macOS 运行结果。 | 已构建，待原生验收 |
| 三端人工验收 | 发布版逐页视觉审查、托盘与系统桌面的实际交互依第 13 节独立登记。 | 待人工验收 |

三个发布包均随附 .NET 10.0.15。Windows 的 `AtomSSH-win-x64.zip` 和 Linux 的 `AtomSSH-linux-x64.tar.gz` 均已从最终归档解压并验证原生窗口的打开与正常关闭。macOS 的 `AtomSSH-osx-arm64.tar.gz` 包含带项目图标的 AtomSSH.app，已校验启动文件架构、执行权限、Info.plist 和 ICNS 图标。仓库的 GitHub 工作流分别执行编译、测试、发布与归档。同一已认证连接承载 SFTP、完整凭据换机迁移以及第 8 节列出的后续评审范围继续按既定版本边界管理。

[七模块施工记录索引](#14-当前专项记录) · [发布工作流](../../.github/workflows/desktop.yml) · [窗口联调](../../tests/AtomSSH.Desktop.Tests/HostLibraryWindowTests.cs) · [导入、恢复与钥匙串回归](../../tests/AtomSSH.Desktop.Tests/ReleaseWorkflowTests.cs) · [打包脚本](../../eng/package-desktop.py)

### 2026-11-26 主机删除预检与确认

Windows x64 Release 七个测试程序集实际执行 85 项，全部通过。Core 4、Application 7、Infrastructure 18、Network 9、Session 24、Transfer 11、Desktop 12。原生窗口用例覆盖主机与凭据重启恢复、批量删除预检、确认数量和仅移除可删档案；回环 SSH/SFTP 用例同批运行。应用与仓储回归覆盖重启后同时定位两种引用、确认后新增上传、保留已结束的任务历史，以及两个仓储实例并发建立跳板引用与删除。不跨文件的跳板引用更新有写锁内复核。跨存储的传输受理、运行时连接或配置引用恰好与删除提交同时发生时，仍需单独验证。[窗口验收](city-audit/desktop.md#02-主机库与批量操作) · [删除流程测试](../../tests/AtomSSH.Desktop.Tests/ReleaseWorkflowTests.cs) · [仓储并发测试](../../tests/AtomSSH.Infrastructure.Tests/InfrastructureModuleTests.cs)

同日补验传输受理与主机删除的并发窗口。Windows x64 Release 七模块共 88 项通过，零跳过。新增三例覆盖单个上传和跨主机复制在路由规划中保护主机、取消后释放占用，以及删除期间拒绝新的下载。同批原生窗口核对了折叠菜单在浅色中文和深色英文下的气泡位置；独立的指针事件回归验证了移入、换行、移出及展开关闭。运行时连接、其他配置引用及跨进程的跨文件删除保护仍待验证。[受理与删除](city-audit/application.md#2026-11-26-主机删除与引用) · [侧栏交互](city-audit/desktop.md)

### 2026-11-26 主机删除与运行时、配置写入并发

Windows x64 Release 七模块 94 项通过，零跳过（4、7、18、9、24、11、21）。确定性并发用例覆盖路由规划、取消、开始删除后的新请求、转发规则与网络节点写入、监控面板成员保存，以及经预览导入配置后主机恰好被删除的情况。真实回环用例覆盖已连接终端、独立 SFTP 和随会话转发从建立到关闭时的引用。Windows 与 Ubuntu x64（WSL2/X11）原生主机页均验证了四类同时占用的提示，Ubuntu 另验证了系统钥匙串重开。验收状态为 `Automated`。[应用竞态](city-audit/application.md#2026-11-26-主机删除与引用) · [Session 生命周期](city-audit/session.md#2026-11-26-主机删除与引用) · [窗口验收](city-audit/desktop.md#02-主机库与批量操作)

本批验证范围为同一应用宿主。多个进程共享数据目录时的跨文件引用提交仍待验证。本批发现主机删除的两次写入可能导致档案保留、原代理绑定丢失，修复及复验见下节。macOS 原生运行和第 13 节规定的人工验收仍待登记。

94 项测试通过时的归档记录如下。Windows CI 工作流已增加归档启动检查，表中的运行证据来自本地。

| 包 | SHA-256 | 当批验证 |
| --- | --- | --- |
| AtomSSH-win-x64.zip | `81a2d181f319cd6f2be803b7c50c7a18194518b3d8920522b788bbd9c3820935` | 从 ZIP 启动主窗口，发送关闭请求后进程正常退出。 |
| AtomSSH-linux-x64.tar.gz | `51981bcfa43ebd68600dbf2f8f75db5b609897be1ffb846d5061cf1e2482df92` | Ubuntu 从归档启动和关闭主窗口。独立的原生用例也验证了 SSH、独立 SFTP 和随会话转发的关闭顺序。 |
| AtomSSH-osx-arm64.tar.gz | `c69d6efc3e6456bbde17338e56c11cc24435ff449bc0d5f9caa8a89c7b8c4551` | 核对 arm64 启动器、执行权限、运行时清单、Info.plist 与 ICNS 图标。 |

### 2026-11-26 主机与前置代理绑定的原子删除

主机档案和前置代理绑定由同一次文件替换提交。旧格式读取、迁移写入失败后重试、无效数据保护、并发绑定与删除、写入进程在提交前后终止后重新开库均已自动验证。Windows x64 Release 七模块共 102 项通过，零跳过（Core 4、Application 7、Infrastructure 26、Network 9、Session 24、Transfer 11、Desktop 21）。Windows 与 Ubuntu（WSL2/X11）原生窗口验证了写入失败后的用户提示和重试结果。本轮覆盖主机及其代理绑定，多进程间的转发、监控面板、传输和活动会话引用仍需独立验收。[存储与迁移](city-audit/infrastructure.md#2026-11-26-主机删除与引用) · [主机窗口](city-audit/desktop.md#02-主机库与批量操作)

同批验证了折叠侧栏在提示打开时同步更新文案，以及从底部按钮移入已展开菜单时关闭提示。Windows 原生窗口已按浅色中文和深色英文分别核对气泡的位置。[侧栏交互验收](city-audit/desktop.md#工作台路由与视图激活)

本地验收包位于 `src/AtomSSH.Desktop/bin/Release/packages/`。归档内七模块程序集已逐份与本批发布输出比对。

| 包 | SHA-256 | 本批验证 |
| --- | --- | --- |
| AtomSSH-win-x64.zip | `b5cff3a0afdbc62bb0882d847fbda616d344b38a4ee40d74b0499d3b8c4b2f1a` | 从 ZIP 启动主窗口，发送关闭请求后进程正常退出。 |
| AtomSSH-linux-x64.tar.gz | `e35e06a92e679fbb1f5fd9cbb09c04cae8fb088da4a528eb7fa4c12e76b0ed74` | Ubuntu 从归档启动并正常关闭主窗口。 |
| AtomSSH-osx-arm64.tar.gz | `2da9166deda49efed2d5c1ad7f0358a328fa086fa5c7a62c067f4a2133b6235c` | 已核对 arm64 启动器、执行权限、运行时清单、Info.plist 与 ICNS 图标，待 macOS 原生验证。 |

### 2026-11-26 跨实例主机删除保护

同一系统用户运行本版的多个 AtomSSH 实例并共用数据目录时，主机页的预检和确认都会查询其他实例。在预检后从另一实例打开 SFTP，确认时仍会保留档案并显示浏览标识。对端仍存活却无法答复时，主机页保留档案并提示重试。对端异常退出后，下次预检按剩余的活动资源和持久引用重新判断。跨实例查询只交换使用者类型和稳定标识。[窗口入口与验收](city-audit/desktop.md#02-主机库与批量操作) · [查询与写入顺序](city-audit/application.md#2026-11-26-主机删除与引用)

Windows x64 Release 七模块实际执行 105 项，全部通过，零跳过（4、7、26、9、24、11、24）。独立进程回归覆盖正在受理的传输、转发规则、监控面板和网络节点，以及删除开始后拒绝新的面板成员引用。真实回环 SSH 环境验证了终端、独立 SFTP、随会话转发的占用与逐步释放。Ubuntu x64（WSL2/X11）另行验证了独立进程查询、存活实例超时、进程被终止、主机页复核、系统钥匙串及真实 SSH/SFTP。已核实 Windows 原生窗口的占用提示截图。本批记为 `Automated`，macOS 原生验收和三端人工交互仍待登记。[跨进程用例](../../tests/AtomSSH.Desktop.Tests/ReleaseWorkflowTests.cs) · [真实会话用例](../../tests/AtomSSH.Desktop.Tests/LoopbackSshTests.cs)

监控面板按单项保存。另一实例已删除的面板及其中的主机引用不会在保存其他面板时重新出现，同时保留其他实例新增的面板。网络空间已删除时，仓储拒绝迟到的节点保存。[存储验收](city-audit/infrastructure.md#2026-11-26-主机删除与引用)

本批本地自包含归档位于 `src/AtomSSH.Desktop/bin/Release/packages/`。Windows 和 Ubuntu 均已从归档启动并正常关闭主窗口。

| 包 | SHA-256 |
| --- | --- |
| AtomSSH-win-x64.zip | `74f586de9887c401a0d41502efa333472eea93d6ac29d8d2ce0f4435c66c62a9` |
| AtomSSH-linux-x64.tar.gz | `195208534ad9e136a91c5765dc3752c2d97e41987dd77ab2c297687a5f14928e` |
| AtomSSH-osx-arm64.tar.gz | `570e1703582e90fee155e60f27f1a00f6be946317374f93a5b9849c02a5f34d6` |

### 2026-11-26 主窗口页面路由与侧栏回归

十个页面入口使用 City 生成式路由和窗口级出口。损坏测试数据目录中的设置文件后，从主机编辑抽屉进入设置失败，City 诊断记录确认已恢复提交回执。主机页、侧栏选中项和未保存的文本均保留。连续点击两个菜单会到达最后选择的页面。离开工作台再返回后，真实回环终端继续使用原会话，SFTP 保留当前目录，传输队列可在停靠区与独立页面之间切换。[Desktop 专项记录](city-audit/desktop.md#工作台路由与视图激活) · [窗口用例](../../tests/AtomSSH.Desktop.Tests/HostLibraryWindowTests.cs)

Windows x64 Release 七模块 105 项通过，零跳过。另行运行的指针事件回归通过，已核对中文浅色与英文深色原生窗口的 AtomUI 悬停气泡。Ubuntu x64（WSL2/X11）原生窗口、系统钥匙串及回环 SSH/SFTP 用例通过。Windows 和 Ubuntu 均已从本批归档启动并正常退出。macOS arm64 已完成归档、程序集与可执行文件架构核验，原生交互和三端人工验收仍待登记。本批状态为 `Automated`。

| 本批本地归档 | SHA-256 |
| --- | --- |
| AtomSSH-win-x64.zip | `ba50f59611f406699ce7f062b11d4eb2e2b95675ec7eef2f855225d7df5e614b` |
| AtomSSH-linux-x64.tar.gz | `8f42df567463f46d8eba61cdc0a7dc504e2d7665eade85d601682aeb7e2ef89b` |
| AtomSSH-osx-arm64.tar.gz | `7bb4f7f01d17dbb3a6d6b0f7a8e58f655ba373dd1d419dd7c6d345bc9ba07cf4` |

### 2026-11-26 指纹核对期间的并发更新

Windows 和 Ubuntu（WSL2/X11）已验证终端确认期间另有写入、独立 SFTP 确认期间记录被删除，以及通过两个跳板核实目标主机。并发更新后窗口再次呈现最新差异，取消保留磁盘上的最新决定。三节点回环用例逐跳校验独立指纹并检查目标的登录日志。[信任仓库](city-audit/infrastructure.md#并行确认同一服务器指纹) · [窗口确认](city-audit/desktop.md#06-钥匙串与主机指纹确认) · [逐跳握手](city-audit/session.md#多跳连接的身份凭据与取消)

Windows x64 Release 七模块共 108 项通过，零跳过（Core 4、Application 7、Infrastructure 27、Network 9、Session 25、Transfer 11、Desktop 25）。Windows 和 Ubuntu 均已从下列本地归档正常启动、关闭。本批记为 `Automated`。macOS arm64 已核对归档内七模块程序集、启动器架构、执行权限与图标，仍待原生运行及人工验收。

| 本批本地归档 | SHA-256 |
| --- | --- |
| AtomSSH-win-x64.zip | `c49f8edf25b663f22d6018c498b6fd09efb6774cb0d2baad7538c9407cb20d04` |
| AtomSSH-linux-x64.tar.gz | `b6de474f43473259ed388fe3a4fce5d9382b462e2f385415c7df4a4a4866e67c` |
| AtomSSH-osx-arm64.tar.gz | `f533db7d92dd0c74e67deb504bafdbfd771c091c842f1a46f2a1b89150552e80` |

### 2026-11-26 新终端和分屏的逐项设置

从主机编辑器单独覆盖字号，打开终端，再从设置页修改全局编码、字号、回看行数与终端主题。新分屏采用改后的编码、主题及回看行数，字号沿用主机覆盖，原通道继续使用创建时的设置。两侧输入 `café` 后，真实回环 SSH 服务分别收到 UTF-8 和 ISO-8859-1，界面两侧都正确回显。片段页确认的 `déjà` 只发送给选定分屏。详情分别显示来自主机、全局和内置的值。[Core 解析规则](city-audit/core.md#22-设置的生效时机与终端默认值) · [窗口验收](city-audit/desktop.md#托盘保活与设置生效)

本批状态为 `Automated`。Windows x64 Release 七模块 110 项通过，零跳过（5、7、28、9、25、11、25），另行通过 Skia 指针及终端回归。Ubuntu x64（WSL2/X11）原生窗口完成同一分屏用例。归档已比对七模块程序集，Windows 和 Ubuntu 从归档启动后正常退出。macOS arm64 已核对包结构、图标、启动器和执行权限，仍待 macOS 原生运行及三端人工验收。以下归档位于 `src/AtomSSH.Desktop/bin/Release/packages/`。

| 本批本地归档 | SHA-256 |
| --- | --- |
| AtomSSH-win-x64.zip | `13dab93db17d53af3123d5bd359f7b207af520c97d3e4d94c5a80b2366c69efe` |
| AtomSSH-linux-x64.tar.gz | `9e0ad49e5928e834bb95cdf4e3cd753c328f0ec3a323dae808db9d09984a4f7a` |
| AtomSSH-osx-arm64.tar.gz | `d002e4218539b765236c349fe1f46392a0b1fb251c76101bd63392f5f3bda704` |

### 2026-11-26 加密私钥登录与逐跳凭据取用

Windows x64 与 Ubuntu x64（WSL2/X11）的原生窗口均已验证加密私钥导入、首次指纹核对、口令重输、取消、仅本次使用，以及勾选保存后重启应用服务并以同一凭据引用登录。勾选保存时，AtomSSH 在本地成功解锁私钥后加密保存该口令；远端是否接受公钥由服务器独立判定。用户取消独立 SFTP 的认证后，原终端继续使用。回环服务器在等待口令时主动断开，测试确认尝试返回网络错误并释放这次取用的凭据。[窗口记录](city-audit/desktop.md#06-钥匙串与主机指纹确认) · [密文写入与并发](city-audit/infrastructure.md#钥匙串保险库的产品边界) · [逐跳回归](city-audit/session.md#多跳连接的身份凭据与取消)

Windows 七模块 Release 共 113 项通过，零跳过（Core 5、Application 7、Infrastructure 28、Network 9、Session 26、Transfer 11、Desktop 27）。Windows 和 Ubuntu 均从最终归档启动并正常关闭。三个包均已比对七模块程序集与启动器架构，macOS 包另核对了执行权限与应用图标。GitHub 的 macOS 作业已配置进程主线程原生窗口登录回归。macOS 实际运行结果与三端人工验收仍待登记，本批状态为 `Automated`。[三平台工作流](../../.github/workflows/desktop.yml)

| 本批本地归档 | SHA-256 |
| --- | --- |
| AtomSSH-win-x64.zip | `8234b61b3baac5a8e7db4ff65e526be505af3dd7b91516ae556336ef7a390e5c` |
| AtomSSH-linux-x64.tar.gz | `93641d061e28dc15f282bf9a570b8d7bceb000b17ebfd832802e2e98137af133` |
| AtomSSH-osx-arm64.tar.gz | `dc23950347161bbc9a9ec9f1db932bd0c76ec1eb3ab632a165f39925b570a0af` |

### 2026-11-26 批量终端、标签复用与逐台确认

主机库的单台和批量入口使用窗口内的同一套打开规则。五份档案中，已登录的终端保持原会话，两份等待私钥口令，一份自动登录，一份等待核对新指纹。再次打开同一批档案沿用原标签及等待中的询问。重试、批准和取消只作用于对应尝试。启用“每次询问”后，两台主机同时显示“待确认”，可先批准其一并使用，再取消另一台。终端回显与服务端登录记录均已校验。[Application 打开规则](city-audit/application.md#单台重复打开与批量逐台连接) · [Desktop 验收](city-audit/desktop.md#02-主机库与批量操作)

本批状态为 `Automated`。Windows x64 Release 七模块共 114 项通过，零跳过（Core 5、Application 8、Infrastructure 28、Network 9、Session 26、Transfer 11、Desktop 27）。Windows 与 Ubuntu x64（WSL2/X11）均通过原生窗口回环场景，两端也分别从本批归档启动并正常退出。Windows Skia 指针回归另行通过，覆盖折叠菜单的 AtomUI 悬停提示。macOS arm64 已核对归档、启动器架构、执行权限和图标，原生运行以及三端人工验收仍待登记。

| 本批本地归档 | SHA-256 |
| --- | --- |
| AtomSSH-win-x64.zip | `f82435dace5efd9759f06c0f9ba4b751a6164e0e9a6b2c686a5da801d7ab6b3b` |
| AtomSSH-linux-x64.tar.gz | `2a0515a0e397f5eded49fe76cd1a4c1a48b35dedb69504b0d71ee837266b55d0` |
| AtomSSH-osx-arm64.tar.gz | `55b3294ca658c285aa4ac1e383f204bde98dbac607b11824dab6e0daf2ef3f5b` |

## 15. 子模块与工程管理规则

- AtomUI.City 以 Git 子模块固定在 `external/AtomUI.City`；升级 revision 属于矩阵级事件，必须在专项记录中登记适配点与回归证据。
- 持续集成 checkout 主仓时必须显式 `submodules: recursive`。
- AtomUI 视觉组件经 NuGet 引入，版本记录在 `Directory.Packages.props`；视觉组件选型基线：优先语义匹配的 AtomUI 控件，不强行替换仍合适的 Avalonia 布局原语，不引入独立 DataGrid 包除非专项评估通过。

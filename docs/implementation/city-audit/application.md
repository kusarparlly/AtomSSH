# AtomSSH.Application × AtomUI.City 审计

> **工程建议，待整体评审。** 建议经组合根发布已提交的业务变更。State 的只读合同存在已核实的缺口，处置建议待评审。 [工程职责](../../modules/application/responsibilities.md) · [七模块主矩阵](../city-migration-matrix.md#7-主矩阵)
>
> 审计基线：AtomUI.City `7f273ea9b9c2f022b9d4116b1af163641fe0dd9e`。

Application 负责用例、校验和 Core 端口编排。建议由 Desktop 组合根接入 City State，Application 继续拥有配置变更的提交与发布顺序。City 的登录主体、页面导航和命令执行合同由对应外层场景决定。 [Application 边界](../../modules/application/overview.md)

## 主机与设置同步

工作台、主机管理和设置页需要看到已提交的变更。当前服务分别读写仓储。City `Observe` 通过回调原子交付首个快照和后续变更，适合用于跨页面投影。接入依赖下方的 State 写入隔离处置。 [主机管理用例](../../../src/AtomSSH.Application/Profiles/ProfileAppService.cs) · [设置用例](../../../src/AtomSSH.Application/Settings/SettingsAppService.cs) · [导入导出用例](../../../src/AtomSSH.Application/ImportExport/ImportExportAppService.cs) · [AUC-STATE-009](../../../external/AtomUI.City/docs/modules/state/features.md#auc-state-009-atomic-observation)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 从仓储初始化主机和设置投影，在保存、删除或相关配置导入成功后更新。ViewModel 通过 Application 查询和订阅。验收覆盖首次加载、连续变更和持久化失败。 | 见本模块的 [City State 写入隔离](#city-state-写入隔离)。 |

## City State 写入隔离

关联 `Application × CITY-STATE` 和 `Transfer × CITY-STATE`，状态为 `阻`。固定 revision 的写入及释放隔离缺口已经核实。建议先修复只读合同并验证，再接入依赖该保证的投影，处置方式待整体评审。City 公开合同以 `OwnerWrite` 表达模块写入边界。源码显示 `IApplicationState.Get<T>()` 返回底层 `WritableState<T>` 实例，尽管公开返回类型为只读接口。模块归属检查在注册表的 writer 路径，底层实例的写入检查只拒绝 `ReadOnly`。该实例也实现 `IDisposable`，所以问题同时涉及共享状态的释放所有权。此条为同一问题的主记录。 [State 公开合同](../../../external/AtomUI.City/docs/modules/state/application-state.md) · [读取与 writer 实现](../../../external/AtomUI.City/src/AtomUI.City.State/ApplicationStateRegistry.cs) · [底层状态实现](../../../external/AtomUI.City/src/AtomUI.City.State/WritableState.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 组合根向消费者交付只读投影入口，Application 与 Transfer 分别拥有自己的发布顺序。依赖 `OwnerWrite` 的接入需等待 City 合同回归验证。 | 令公开读取入口返回真正的只读视图。保留受授权 writer 的写入与现有订阅行为，释放权留给状态所有者。增加合同测试，验证读取方无法取得共享状态的写入或释放能力，授权写入和订阅遵循既有合同。 |

## 终端用例

`SessionAppService` 目前负责打开、关闭和查询会话。连接测试、重连和受控终端 I/O 属于应用入口，City MVVM 可在 Desktop 管理命令和激活生命周期。 [现有会话服务](../../../src/AtomSSH.Application/Sessions/SessionAppService.cs) · [终端用例设计](../../modules/application/use-cases.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 补齐短连接测试、重连和可取消的连接尝试。建连前按尝试 ID 定位，建连后按连接 ID 查询，受控读写与尺寸调整按终端通道 ID 定位。Desktop 消费用例合同。 | |

## Host Key 信任

当前 Session 会拒绝未知或已变更的 Host Key。用户确认所需的信息和后续记录应通过 Application 用例交付。Desktop 可通过 City 的窗口级交互显示确认。 [Host Key 校验](../../../src/AtomSSH.Session/HostKeys/SshNetHostKeyVerifier.cs) · [安全生命周期](../../architecture/lifecycle.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 定义结构化信任请求、确认后的持久化和重新连接行为。验收覆盖拒绝、首次信任及 Host Key 变更拦截。 | |

## 主机组织与重复连接

主机库设计稿描述树形分组、批量动作和优先激活已有标签。当前分组模型只有名称，打开终端用例每次进入新建连接路径。删除用例先检查引用再调用仓储，两步之间仍可有新的会话或任务引用。批量打开与批量删除已逐项确认，批量编辑延后。分组树的范围和删组行为列入本轮建议。City Routing 可定位页面，连接复用和引用一致性由 AtomSSH 决定。 [主机库交互说明](../../design/atomssh/02-host-manager.html) · [分组模型](../../../src/AtomSSH.Core/Profiles/SshProfile.cs) · [主机用例](../../../src/AtomSSH.Application/Profiles/ProfileAppService.cs) · [会话用例](../../../src/AtomSSH.Application/Sessions/SessionAppService.cs) · [产品范围](../../product/features.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 实现按档案 ID 和用途匹配打开请求，归并进行中的默认请求。批量连接沿用单机打开规则，逐台确认、取消和重试。批量删除需汇总预检结果、固定确认范围、处理新引用并逐项回报。分组使用稳定 ID。树形扩展建议待整体评审，包括删除父组后直属主机移入未分组、直属子组提升一级。[分组树建议](../../modules/application/responsibilities.md#4-分组树与删除父组) · [重复打开规则](../../modules/application/responsibilities.md#1-从主机库重复打开终端或-sftp) · [批量删除规则](../../modules/application/responsibilities.md#2-批量删除主机档案的预检与确认范围) · [批量打开规则](../../modules/application/responsibilities.md#3-批量打开终端的标签复用与逐台结果) | |

## 钥匙串管理入口

钥匙串设计需要列出凭据摘要、查看引用关系和删除确认。当前 `ICredentialStore` 提供保存与删除，Application 尚缺供 GUI 查询和管理凭据的用例。凭据解析后的材料仍用于协议执行边界。City 可以在 Desktop 提供表单命令和确认交互。 [钥匙串交互说明](../../design/atomssh/06-keychain.html) · [凭据端口](../../../src/AtomSSH.Core/Ports/Repositories.cs) · [生命周期约束](../../architecture/lifecycle.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 提供安全的凭据摘要查询和管理用例，明确引用关系和删除政策。删除涉及活动会话或运行中传输时按生命周期合同校验。验收覆盖列表刷新、引用变化、拒绝删除，以及材料不进入投影或诊断。 | |

## 命令片段的发送目标与编码

现有用例以会话 ID 获取终端通道，统一用 UTF-8 编码片段。工作台设计稿同时描述当前分屏发送及多主机流程，产品功能文档将多会话广播延后。终端设置还支持选择编码。City MVVM 可以承载命令与确认，发送的目标和编码属于业务合同。 [片段用例](../../../src/AtomSSH.Application/CommandSnippets/CommandSnippetAppService.cs) · [终端配置模型](../../../src/AtomSSH.Core/Terminal/TerminalModels.cs) · [工作台交互说明](../../design/atomssh/01-terminal-workbench.html) · [产品范围](../../product/features.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 接入已定的单行填入、显式执行和多行预览。发起时确定目标通道，使用其实际编码和最终确认的内容。验收覆盖取消预览、切换分屏、目标断开和非 UTF-8 会话。[Core 职责清单第 21 项](../../modules/core/responsibilities.md#21-命令片段的填入与执行) | |

## City 能力逐项核对

[City 合同、源码与测试](../city-migration-matrix.md#逐模块核对依据)

| City 能力 | 矩阵结论 | 在本模块的适用范围 |
| --- | --- | --- |
| Core | 拟适 | 组合根已注册应用服务。建议把启动、退出与后台监控的生存期交给 Host 衔接，Application 负责按业务顺序收尾。 |
| State | 阻 | 跨页面读取主机、配置、任务和监控的快照需要受限的读入口。保留查询用例，依赖只读隔离的部分跟踪本文件主记录。 |
| EventBus | 拟适 | 保存、部分导入或任务状态提交后发出刷新通知。调用方先拿逐项结果，重开页面向所有者查询当前事实。 |
| Mvvm、Presentation、Routing | 拟否 | 表单、窗口和页面导航在 Desktop。用例保存档案选择、尝试、通道及 SSH 选路条件。 |
| Security、Data | 拟否 | SSH 凭据摘要、服务端信任、本地配置包和 SFTP 交付依赖各自的 Core 端口。 |
| Localization、PluginSystem | 拟否 | 用例返回错误类别及安全参数；文案由 Desktop 查找。业务流程未要求动态加载插件。 |
| Build（含 Build.Tasks）、Generators、Testing、Cli、Templates | 拟否 | 此程序集暴露用例和 .NET 注册扩展，无 UI 资源或脚手架产物。Host 集成测试在工程侧，业务竞态用受控仓储和运行时替身验证。 |

### 单台重复打开与批量逐台连接

冻结职责第 1、3 项。现有入口读取档案并规划后直接打开终端。City.Routing 可以在桌面激活页面。City.Mvvm 的 StartUniqueAsync 遇到同一激活范围的重复键会拒绝第二次调用。本用例要求第二个入口取得第一次尝试或已有标签的标识。Application 需要按档案与用途合并请求。[City 同键命令测试](../../../external/AtomUI.City/tests/AtomUI.City.Mvvm.Tests/ActivationScopeTests.cs) [打开终端](../../../src/AtomSSH.Application/Sessions/SessionAppService.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 用档案、用途及显式新建动作匹配。批量点击时固定 ID 集合，等待信任的 B 不阻塞 A。连续双击 A 只保留一次打开尝试，显式新建得到独立连接。 |  |

### 单台与批量删除的确认范围

冻结职责第 2 项。当前 DeleteAsync 检查单个档案。订阅事件可能晚到，提交时须读回仓储引用及 Session、Transfer 状态。 [删除档案](../../../src/AtomSSH.Application/Profiles/ProfileAppService.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 返回逐项可删状态与阻塞对象，仅复核用户确认过的 ID。预检后 A 开始传输则保留 A，B 中途解除阻塞也不追加进本次删除。部分写入按逐项结果通知刷新。 |  |

### 分组树的预览和提交

第 4 项仍为整体评审建议。City.State 可展示已提交的组树，事务和确认范围由 Application、Infrastructure 负责。 [决议 2](../../modules/core/responsibilities.md#2-主机分组的身份与档案归属)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 若采纳层级方案，列出直属主机和子组并在提交时复核。直属主机移回未分组，直属子组提升一级，后代保留原归属。并发移动使预览过期时重新确认。 |  |

### 档案保存、查询与复制

第 5 项的主机查询组合所属组、探测及凭据摘要。Core 执行离线规则，Application 读取外部引用，持久化成功后才通知其他页面。 [决议 1](../../modules/core/responsibilities.md#1-ssh-主机档案的数据校验) · [决议 3](../../modules/core/responsibilities.md#3-主机档案的复制与引用)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 在当前分组内筛选并标出失效引用，保存副本后返回新 ID。手工保存和普通配置包导入复用字段校验，包内仅缺本机凭据时保留用户确认后补配的入口。 |  |

### SFTP 操作受理与提交后的任务归属

目录用例已有档案和路径参数，传输提交目前先存描述，再等待调度器。City.Mvvm 取消页面等待的范围止于本次界面操作。 [SFTP 用例](../../../src/AtomSSH.Application/Sftp/SftpAppService.cs) · [任务提交](../../../src/AtomSSH.Application/Transfers/TransferAppService.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 固定浏览请求、端点、冲突策略及规划结果。队列持久接管后即可返回任务 ID。手动重试先查询交付情况，显式断开先列受影响的任务和规则。离开页面仍可从全局队列查询原任务。 |  |

### 候选路径、代理测试和转发启停

用例把所选路径交给 Session。随会话和常驻转发采用不同的连接归属。框架的页面路由可显示选择界面，SSH 选路由 Network 完成。 [转发服务](../../../src/AtomSSH.Application/PortForwarding/PortForwardAppService.cs) · [决议 18](../../modules/core/responsibilities.md#18-多条连接路径的选择与跳板校验)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 预览、测试及建连传递同一次选择。若纳入代理草稿测试，回执关联当时的输入。保存规则与启动分别返回结果。绑定所选会话失败时保留已保存规则。 |  |

### 设置保存和配置包部分成功

现有设置入口和导入入口分别调用仓储或导入服务。City.EventBus 可通知成功项重新查询，不能替代全包预检与提交结果。 [设置用例](../../../src/AtomSSH.Application/Settings/SettingsAppService.cs) · [导入用例](../../../src/AtomSSH.Application/ImportExport/ImportExportAppService.cs) · [决议 24](../../modules/core/responsibilities.md#24-普通配置包的导入预检与部分写入)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 先验证全部区段并绑定覆盖集合，写入前复核。部分成功只通知已生效项。EventBus 通道可以拒绝投递或替换排队通知。若通知发生在写入成功之后，仍返回实际保存结果，页面重新进入时按已持久化的数据恢复。[City 事件投递合同](../../../external/AtomUI.City/docs/modules/eventbus/api-contracts.md)保存设置失败时仍读取旧值，已开的终端继续使用原编码。 |  |

### 显式启用的 Linux 监控与事件

后台采集跨页面存活。建议 Host 衔接调度生存期，Application 管理面板、启用范围及本次运行的事件。可通过查询刷新，若采用共享 State 投影则受前述隔离条件约束。 [决议 25](../../modules/core/responsibilities.md#25-linux-主机监控的采集授权与告警)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 按启用主机请求 Session 独立采集，关联原采样和时间，分别记录网络、认证及指标结果。测点持续越限只记一次，暂停后迟到结果不重启采集，退出时等待本轮工作收尾。 |  |

## 冻结职责与场景记录

下表回查本模块在 Core 逐项决议中承担的职责。模块自身的分工与评审状态见页首的工程职责清单。

| 参与的 Core 决议 | 本模块的审计记录 |
| --- | --- |
| [决议 1](../../modules/core/responsibilities.md#1-ssh-主机档案的数据校验)、[决议 3](../../modules/core/responsibilities.md#3-主机档案的复制与引用)、[决议 5](../../modules/core/responsibilities.md#5-主机可达性快照与周期刷新)、[决议 20](../../modules/core/responsibilities.md#20-主机详情中的本地登录凭据可用性) | [保存、查询、凭据摘要及复制](#档案保存查询与复制) |
| [决议 2](../../modules/core/responsibilities.md#2-主机分组的身份与档案归属) | [稳定组及待评审的组树扩展](#分组树的预览和提交) |
| [决议 4](../../modules/core/responsibilities.md#4-删除主机档案时的引用检查)、[决议 14](../../modules/core/responsibilities.md#14-传输任务的当前状态与主机删除保护) | [删除时复核引用和当前任务状态](#单台与批量删除的确认范围) |
| [决议 6](../../modules/core/responsibilities.md#6-路径预览与单次连接采用的路径)、[决议 18](../../modules/core/responsibilities.md#18-多条连接路径的选择与跳板校验)、[决议 19](../../modules/core/responsibilities.md#19-端口转发规则的本地复用与运行归属)、[决议 23](../../modules/core/responsibilities.md#23-连接诊断的节点阶段与实际结果) | [固定路由条件、分段诊断及规则与实例](#候选路径代理测试和转发启停) |
| [决议 7](../../modules/core/responsibilities.md#7-ssh-服务端主机指纹与信任确认) | [用户确认后按原记录条件保存与重试](#host-key-信任) |
| [决议 9](../../modules/core/responsibilities.md#9-ssh-连接与远端终端通道的归属)、[决议 10](../../modules/core/responsibilities.md#10-关闭最后一个终端标签后的连接释放)、[决议 11](../../modules/core/responsibilities.md#11-连接尝试的标识取消与重试) | [按尝试、通道与连接发起、取消或断开](#终端用例) |
| [决议 12](../../modules/core/responsibilities.md#12-sftp-传输队列的任务受理与逐任务取消)、[决议 15](../../modules/core/responsibilities.md#15-远端到远端复制的本机流式中转)、[决议 16](../../modules/core/responsibilities.md#16-sftp-文件浏览与操作的目标归属)、[决议 17](../../modules/core/responsibilities.md#17-传输中断后的手动重试与交付核实) | [文件操作、单端或双端任务及手动重试](#sftp-操作受理与提交后的任务归属) |
| [决议 21](../../modules/core/responsibilities.md#21-命令片段的填入与执行) | [固定用户确认的目标和文本](#命令片段的发送目标与编码) |
| [决议 22](../../modules/core/responsibilities.md#22-设置的生效时机与终端默认值)、[决议 24](../../modules/core/responsibilities.md#24-普通配置包的导入预检与部分写入) | [有效配置及部分提交后的通知](#设置保存和配置包部分成功) |
| [决议 25](../../modules/core/responsibilities.md#25-linux-主机监控的采集授权与告警) | [启用、调度和运行内告警](#显式启用的-linux-监控与事件) |

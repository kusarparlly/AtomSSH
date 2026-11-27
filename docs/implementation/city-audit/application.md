# AtomSSH.Application × AtomUI.City 审计

> **工程建议，待整体评审。** 建议经组合根发布已提交的业务变更。City 单独跟踪 State 的只读隔离缺陷，AtomSSH 按现有公开 API 推进。 [工程职责](../../modules/application/responsibilities.md) · [七模块主矩阵](../city-migration-matrix.md#7-主矩阵)
>
> 审计基线：AtomUI.City `7f273ea9b9c2f022b9d4116b1af163641fe0dd9e`。

Application 负责用例、校验和 Core 端口编排。建议由 Desktop 组合根接入 City State，Application 继续拥有配置变更的提交与发布顺序。City 的登录主体、页面导航和命令执行合同由对应外层场景决定。 [Application 边界](../../modules/application/overview.md)

## 主机与设置同步

工作台、主机管理和设置页需要看到已提交的变更。当前服务分别读写仓储。City `Observe` 通过回调原子交付首个快照和后续变更，适合用于跨页面投影。页面仅持有自己的订阅。 [主机管理用例](../../../src/AtomSSH.Application/Profiles/ProfileAppService.cs) · [设置用例](../../../src/AtomSSH.Application/Settings/SettingsAppService.cs) · [导入导出用例](../../../src/AtomSSH.Application/ImportExport/ImportExportAppService.cs) · [AUC-STATE-009](../../../external/AtomUI.City/docs/modules/state/features.md#auc-state-009-atomic-observation)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 从仓储初始化主机和设置投影，在保存、删除或相关配置导入成功后更新。ViewModel 通过 Application 查询和订阅。验收覆盖首次加载、连续变更和持久化失败。 | |

## City State 写入隔离

关联 `Application × CITY-STATE` 和 `Transfer × CITY-STATE`。本条保留已人工标记的 City 缺陷及原审计证据。City 独立修复并保持公开 API 兼容，AtomSSH 使用现有 API 推进。City 公开合同以 `OwnerWrite` 表达模块写入边界。源码显示 `IApplicationState.Get<T>()` 返回底层 `WritableState<T>` 实例，尽管公开返回类型为只读接口。模块归属检查在注册表的 writer 路径，底层实例的写入检查只拒绝 `ReadOnly`。该实例也实现 `IDisposable`，所以问题同时涉及共享状态的释放所有权。此条为同一问题的主记录。 [State 公开合同](../../../external/AtomUI.City/docs/modules/state/application-state.md) · [读取与 writer 实现](../../../external/AtomUI.City/src/AtomUI.City.State/ApplicationStateRegistry.cs) · [底层状态实现](../../../external/AtomUI.City/src/AtomUI.City.State/WritableState.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 组合根向消费者交付只读投影入口，Application 与 Transfer 分别拥有自己的发布顺序。页面通过 `Observe` 取得订阅并在停用时释放自己的句柄。 | 令公开读取入口返回真正的只读视图。保留受授权 writer 的写入与现有订阅行为，释放权留给状态所有者。增加合同测试，验证读取方无法取得共享状态的写入或释放能力，授权写入和订阅遵循既有合同。 |

## 终端用例

`SessionAppService` 目前负责打开、关闭和查询会话。连接测试、重连和受控终端 I/O 属于应用入口，City MVVM 可在 Desktop 管理命令和激活生命周期。 [现有会话服务](../../../src/AtomSSH.Application/Sessions/SessionAppService.cs) · [终端用例设计](../../modules/application/use-cases.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 补齐短连接测试、重连和可取消的连接尝试。建连前按尝试 ID 定位，建连后按连接 ID 查询，受控读写与尺寸调整按终端通道 ID 定位。Desktop 消费用例合同。 | |
| 快速连接接收主机、端口和用户名，沿用相同的认证、服务器指纹校验及失败处理。验收成功建立临时会话后，主机库仍无对应的新档案。用户主动选择“保存为主机”后才持久化档案。[临时连接基准](../../product/features.md#标签连接尝试与终端通道) | |

## Host Key 信任

当前 Session 会拒绝未知或已变更的 Host Key。用户确认所需的信息和后续记录应通过 Application 用例交付。Desktop 可通过 City 的窗口级交互显示确认。 [Host Key 校验](../../../src/AtomSSH.Session/HostKeys/SshNetHostKeyVerifier.cs) · [安全生命周期](../../architecture/lifecycle.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 默认采用“首次信任”，遇到未知端点时请求确认，之后匹配已存指纹的连接可直接继续。用户选择“每次询问”后，每条新 SSH 连接（含重连）均请求确认。两种策略遇到变化都先拦截并展示新旧指纹，确认写入前复核原记录。验收拒绝后保留原记录，同主机终端分屏沿用已有握手。新建 SFTP 标签时，按其独立 SSH 握手重新执行指纹策略。[信任策略基准](../../product/features.md#凭据可用性与主机身份) | |

2026-11-26 已验证同一端点的信任记录在确认期间被替换或删除的情形。前台交互重新展示最新比对，保留本次观察到的公钥、节点和尝试标识。用户取消后，保留另一窗口已提交的结果。“每次询问”的批准以用户实际核实的完整记录为依据。[确认用例](../../../src/AtomSSH.Application/Sessions/HostKeyReview.cs) · [握手回归](../../../tests/AtomSSH.Session.Tests/SessionModuleTests.cs)

## 主机组织与重复连接

主机库按档案与用途决定打开或激活哪个标签。City Routing 定位工作台页面，Application 在该窗口的作用域内归并打开请求。批量删除另行固定可删范围，并在提交时复核引用。批量编辑、多级分组及删除父组本轮暂缓。[主机库交互说明](../../design/atomssh/02-host-manager.html) · [打开请求](../../../src/AtomSSH.Application/Sessions/WorkspaceOpenService.cs) · [删除用例](../../../src/AtomSSH.Application/Profiles/ProfileAppService.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 实现按档案 ID 和用途匹配打开请求，归并进行中的默认请求。批量连接沿用单机打开规则，逐台确认、取消和重试。批量删除需汇总预检结果、固定确认范围、处理新引用并逐项回报。分组使用稳定 ID。[分组树建议](../../modules/application/responsibilities.md#4-分组树与删除父组) · [重复打开规则](../../modules/application/responsibilities.md#1-从主机库重复打开终端或-sftp) · [批量删除规则](../../modules/application/responsibilities.md#2-批量删除主机档案的预检与确认范围) · [批量打开规则](../../modules/application/responsibilities.md#3-批量打开终端的标签复用与逐台结果) | |

批量连接在点击时固定所选档案，对每种打开结果分别激活、重连或建连。单台主机等待私钥口令、核对指纹或取消时，其他主机仍可继续。再次提交同一批档案会复用等待中的标签和原来的询问。[逐台结果](#单台重复打开与批量逐台连接) · [窗口入口](../../../src/AtomSSH.Desktop/Hosts/HostLibraryWindow.axaml.cs)

## 钥匙串管理入口

钥匙串设计需要列出凭据摘要、查看引用关系和删除确认。当前 `ICredentialStore` 提供保存与删除，Application 尚缺供 GUI 查询和管理凭据的用例。凭据解析后的材料仍用于协议执行边界。City 可以在 Desktop 提供表单命令和确认交互。 [钥匙串交互说明](../../design/atomssh/06-keychain.html) · [凭据端口](../../../src/AtomSSH.Core/Ports/Repositories.cs) · [生命周期约束](../../architecture/lifecycle.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 提供安全的凭据摘要查询和管理用例，明确引用关系和删除政策。删除涉及活动会话或运行中传输时按生命周期合同校验。验收覆盖列表刷新、引用变化、拒绝删除，以及材料不进入投影或诊断。 | |

## 命令片段的发送目标与编码

片段预览固定目标通道。确认发送时，Application 使用该通道创建时确定的编码，编码无法表达的字符会返回失败。按会话打开已保存片段的用例沿用相同规则。多会话广播延后。[片段用例](../../../src/AtomSSH.Application/CommandSnippets/CommandSnippetAppService.cs) · [终端配置模型](../../../src/AtomSSH.Core/Terminal/TerminalChannelSettings.cs) · [工作台交互说明](../../design/atomssh/01-terminal-workbench.html) · [产品范围](../../product/features.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 接入已定的单行填入、显式执行和多行预览。发起时确定目标通道，使用其实际编码和最终确认的内容。验收覆盖取消预览、切换分屏、目标断开和非 UTF-8 会话。[Core 职责清单第 21 项](../../modules/core/responsibilities.md#21-命令片段的填入与执行) | |

## City 能力逐项核对

[City 合同、源码与测试](../city-migration-matrix.md#逐模块核对依据)

| City 能力 | 矩阵结论 | 在本模块的适用范围 |
| --- | --- | --- |
| Core | 拟适 | 组合根已注册应用服务。建议把启动、退出与后台监控的生存期交给 Host 衔接，Application 负责按业务顺序收尾。 |
| State | 拟适 | 跨页查询与订阅按业务所有者的快照进行，页面仅消费只读投影。 |
| EventBus | 拟适 | 保存、部分导入或任务状态提交后发出刷新通知。调用方先拿逐项结果，重开页面向所有者查询当前事实。 |
| Mvvm、Presentation、Routing | 拟否 | 表单、窗口和页面导航在 Desktop。用例保存档案选择、尝试、通道及 SSH 选路条件。 |
| Security、Data | 拟否 | SSH 凭据摘要、服务端信任、本地配置包和 SFTP 交付依赖各自的 Core 端口。 |
| Localization、PluginSystem | 拟否 | 用例返回错误类别及安全参数；文案由 Desktop 查找。业务流程未要求动态加载插件。 |
| Build（含 Build.Tasks）、Generators、Testing、Cli、Templates | 拟否 | 此程序集暴露用例和 .NET 注册扩展，无 UI 资源或脚手架产物。Host 集成测试在工程侧，业务竞态用受控仓储和运行时替身验证。 |

### 单台重复打开与批量逐台连接

冻结职责第 1、3 项。默认打开优先激活同档案、同用途的就绪标签，其次激活正在连接或待确认的标签。只剩已断开的标签时，复用其位置并受理一次重连。显式新建会分配独立标签。关闭时立即撤销登记，晚到状态按原标签标识丢弃。单元回归覆盖同一窗口十二个并发打开请求、不同窗口与用途的隔离，以及关闭后的晚到通知。[打开请求](../../../src/AtomSSH.Application/Sessions/WorkspaceOpenService.cs) · [Application 回归](../../../tests/AtomSSH.Application.Tests/ApplicationModuleTests.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 主机库按档案与用途匹配标签。从已登录终端打开 SFTP 时取得该终端的主机档案与本次所选路径，新建 SFTP 时向 Session 请求单独认证的连接。[通道归属](session.md#会话分屏与-sftp-通道的所有权) 批量点击时固定 ID 集合，等待信任的 B 不阻塞 A。连续双击 A 只保留一次打开尝试，显式新建得到独立连接。 |  |

### 单台与批量删除的确认范围

冻结职责第 2 项。当前 DeleteAsync 检查单个档案。订阅事件可能晚到，提交时须读回仓储引用及 Session、Transfer 状态。 [删除档案](../../../src/AtomSSH.Application/Profiles/ProfileAppService.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 返回逐项可删状态与阻塞对象，仅复核用户确认过的 ID。预检后 A 开始传输则保留 A，B 中途解除阻塞也不追加进本次删除。部分写入按逐项结果通知刷新。 |  |

### 分组树的预览和提交

多级分组和删除父组的方案本轮暂缓。当前按已确认的普通分组职责施工。 [决议 2](../../modules/core/responsibilities.md#2-主机分组的身份与档案归属)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 支持建立空组、按稳定组 ID 移入或移出主机。验收改名后主机仍属原组，移走最后一台主机后该组仍可用。 |  |

### 档案保存、查询与复制

第 5 项的主机查询组合所属组、探测及凭据摘要。Core 执行离线规则，Application 读取外部引用，持久化成功后才通知其他页面。 [决议 1](../../modules/core/responsibilities.md#1-ssh-主机档案的数据校验) · [决议 3](../../modules/core/responsibilities.md#3-主机档案的复制与引用)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 在当前分组内筛选并标出失效引用，保存副本后返回新 ID。手工保存和普通配置包导入复用字段校验，包内仅缺本机凭据时保留用户确认后补配的入口。 |  |

### SFTP 操作受理与提交后的任务归属

目录用例可从指定档案和路线取得标签专属 SFTP 浏览连接。传输提交先保存描述，再等待调度器登记任务。受理后页面可立即切换或关闭。City.Mvvm 取消页面等待的范围止于本次界面操作。 [SFTP 用例](../../../src/AtomSSH.Application/Sftp/SftpAppService.cs) · [任务提交](../../../src/AtomSSH.Application/Transfers/TransferAppService.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 固定浏览请求、端点、冲突策略及规划结果。队列持久接管后即可返回任务 ID。手动重试先查询交付情况，显式断开先列受影响的任务和规则。离开页面仍可从全局队列查询原任务。 |  |

### 候选路径、代理测试和转发启停

用例把所选路径交给 Session。随会话和常驻转发采用不同的连接归属。框架的页面路由可显示选择界面，SSH 选路由 Network 完成。 [转发服务](../../../src/AtomSSH.Application/PortForwarding/PortForwardAppService.cs) · [决议 18](../../modules/core/responsibilities.md#18-多条连接路径的选择与跳板校验)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 预览、测试及建连传递同一次选择。主机按代理 ID 引用配置，新建连接解析已保存的配置。测试结果关联实际参与测试的参数。保存规则与启动分别返回结果。绑定所选会话失败时保留已保存规则。 |  |
| 删除被引用的前置代理时，列出受影响主机，由用户选择替换或明确解除引用，也可取消。提交前复核引用，确认的调整与代理删除保持一致。验收取消后引用保持原样，同意后现有 SSH 连接继续，新连接解析更新后的路径。[代理引用与删除](../../product/features.md#路由规划与诊断口径) | |
| 启动随会话规则时若无在线会话，保留规则并提示“连接主机后启动”。确认后走正常建连流程，成功后按新会话实例绑定。取消或建连失败时保留规则，改用常驻模式需由用户显式选择。[转发规则](../../product/features.md#规则与会话生命周期) | |
| 将“随 AtomSSH 启动”的选择随常驻规则保存，默认关闭，旧规则按关闭处理。应用启动时逐条发起已勾选规则的启动用例。验收 A 等待解锁或指纹确认时，B 仍能建立监听，未勾选的 C 保持停止。[常驻规则产品约定](../../product/features.md#转发端点与运行结果) | |

### 设置保存和配置包部分成功

现有设置入口和导入入口分别调用仓储或导入服务。City.EventBus 可通知成功项重新查询，不能替代全包预检与提交结果。 [设置用例](../../../src/AtomSSH.Application/Settings/SettingsAppService.cs) · [导入用例](../../../src/AtomSSH.Application/ImportExport/ImportExportAppService.cs) · [决议 24](../../modules/core/responsibilities.md#24-普通配置包的导入预检与部分写入)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 先验证全部区段并绑定覆盖集合，写入前复核。部分成功只通知已生效项。EventBus 通道可以拒绝投递或替换排队通知。若通知发生在写入成功之后，仍返回实际保存结果，页面重新进入时按已持久化的数据恢复。[City 事件投递合同](../../../external/AtomUI.City/docs/modules/eventbus/api-contracts.md)保存设置失败时仍读取旧值，已开的终端继续使用原编码。 |  |

### 显式启用的 Linux 监控与事件

后台采集跨页面存活。建议 Host 衔接调度生存期，Application 管理面板、启用范围及本次运行的事件。可通过查询刷新，也可订阅已提交的只读快照。 [决议 25](../../modules/core/responsibilities.md#25-linux-主机监控的采集授权与告警)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 按启用主机请求 Session 独立采集，关联原采样和时间，分别记录网络、认证及指标结果。测点持续越限只记一次，暂停后迟到结果不重启采集，退出时等待本轮工作收尾。 |  |
| 按已启用的主机档案共享采集，按面板分别判断阈值。验收两个面板都加入 A 时，两者从同一份样本计算各自告警。暂停一个面板后另一个仍更新。最后一个使用 A 的面板暂停或将其移除时，停止 A 的采集并释放对应占用。[多面板采集基准](../../product/features.md#面板采集和指标) | |
| 计算阈值时先取本面板为该主机设置的覆盖值，其次取面板默认值。验收面板默认 80%、主机覆盖 90% 时，85% 的同一读数在采用 80% 和 90% 的面板分别得到各自的结果。示例数值只用于验收。 | |
| 按该面板、主机及指标的有效采样判断。默认连续 3 次越限记一次告警，持续越限期间去重，连续 2 次回到正常范围记一次恢复。验收单次尖峰不报警，指标缺失不作为正常样本触发恢复。[事件规则](../../product/features.md#告警与事件) | |
| 手动连接未启用监控或尚未加入面板的主机失败时，记入本次运行的事件流，包含主机、时间、失败阶段和“用户发起”。验收可查询该事件且未启动后台采集。[告警与事件](../../product/features.md#告警与事件) | |

## 冻结职责与场景记录

下表回查本模块在 Core 逐项决议中承担的职责。模块自身的分工与评审状态见页首的工程职责清单。

| 参与的 Core 决议 | 本模块的审计记录 |
| --- | --- |
| [决议 1](../../modules/core/responsibilities.md#1-ssh-主机档案的数据校验)、[决议 3](../../modules/core/responsibilities.md#3-主机档案的复制与引用)、[决议 5](../../modules/core/responsibilities.md#5-主机可达性快照与周期刷新)、[决议 20](../../modules/core/responsibilities.md#20-主机详情中的本地登录凭据可用性) | [保存、查询、凭据摘要及复制](#档案保存查询与复制) |
| [决议 2](../../modules/core/responsibilities.md#2-主机分组的身份与档案归属) | [普通分组及暂缓的树形扩展](#分组树的预览和提交) |
| [决议 4](../../modules/core/responsibilities.md#4-删除主机档案时的引用检查)、[决议 14](../../modules/core/responsibilities.md#14-传输任务的当前状态与主机删除保护) | [删除时复核引用和当前任务状态](#单台与批量删除的确认范围) |
| [决议 6](../../modules/core/responsibilities.md#6-路径预览与单次连接采用的路径)、[决议 18](../../modules/core/responsibilities.md#18-多条连接路径的选择与跳板校验)、[决议 19](../../modules/core/responsibilities.md#19-端口转发规则的本地复用与运行归属)、[决议 23](../../modules/core/responsibilities.md#23-连接诊断的节点阶段与实际结果) | [固定路由条件、分段诊断及规则与实例](#候选路径代理测试和转发启停) |
| [决议 7](../../modules/core/responsibilities.md#7-ssh-服务端主机指纹与信任确认) | [用户确认后按原记录条件保存与重试](#host-key-信任) |
| [决议 9](../../modules/core/responsibilities.md#9-ssh-连接与远端终端通道的归属)、[决议 10](../../modules/core/responsibilities.md#10-关闭最后一个终端标签后的连接释放)、[决议 11](../../modules/core/responsibilities.md#11-连接尝试的标识取消与重试) | [按尝试、通道与连接发起、取消或断开](#终端用例) |
| [决议 12](../../modules/core/responsibilities.md#12-sftp-传输队列的任务受理与逐任务取消)、[决议 15](../../modules/core/responsibilities.md#15-远端到远端复制的本机流式中转)、[决议 16](../../modules/core/responsibilities.md#16-sftp-文件浏览与操作的目标归属)、[决议 17](../../modules/core/responsibilities.md#17-传输中断后的手动重试与交付核实) | [文件操作、单端或双端任务及手动重试](#sftp-操作受理与提交后的任务归属) |
| [决议 21](../../modules/core/responsibilities.md#21-命令片段的填入与执行) | [固定用户确认的目标和文本](#命令片段的发送目标与编码) |
| [决议 22](../../modules/core/responsibilities.md#22-设置的生效时机与终端默认值)、[决议 24](../../modules/core/responsibilities.md#24-普通配置包的导入预检与部分写入) | [有效配置及部分提交后的通知](#设置保存和配置包部分成功) |
| [决议 25](../../modules/core/responsibilities.md#25-linux-主机监控的采集授权与告警) | [启用、调度和运行内告警](#显式启用的-linux-监控与事件) |

## 2026-11-26 主机删除与引用

删除流程在引用复核通过后向主机仓储提交一次删除。仓储一并处理该档案的前置代理绑定。写入失败时界面可以重新预检并重试，期间原有主机仍可按原代理配置使用。[主机用例](../../../src/AtomSSH.Application/Profiles/ProfileAppService.cs)

受理会先在本实例登记占用，再检查该主机是否正在被删除。删除提交先取得该档案的独占权，再查询本实例和同一数据目录内其他实例的待受理及活动引用，最后核对持久配置和任务。已接入的引用包括终端、SFTP、转发、监控面板、网络节点及传输。其他实例仍存活却无法答复时，返回可重试的失败并保留档案。监控面板每次只提交用户编辑的面板，以仓储返回的最新列表更新采集任务。[受理与实例查询](../../../src/AtomSSH.Application/Profiles/ProfileReferenceCoordinator.cs) · [独立进程与监控配置回归](../../../tests/AtomSSH.Desktop.Tests/ReleaseWorkflowTests.cs)

主机删除预检汇总档案、面板、节点、会话、SFTP 浏览、转发和任务引用。批量确认只接收预检时获准的标识，各档案提交前独立复核。同一宿主内，传输受理与删除共享短期登记，覆盖从读取档案到任务发布之间的间隙。取消受理会释放登记。回归覆盖先受理上传或双端复制、以及先开始删除两种顺序。[应用用例](../../../src/AtomSSH.Application/Profiles/ProfileAppService.cs) · [并发回归](../../../tests/AtomSSH.Desktop.Tests/ReleaseWorkflowTests.cs)

同一宿主内，终端、SFTP、转发实例从路由规划前开始登记占用。按已保存档案重连时重新读档，临时快速连接仍使用当次输入。网络节点、监控面板和转发规则写入前登记并确认主机仍在。普通配置包的逐项确认和整包写入也检查依赖，允许引用同包新建的主机。测试在读取档案或规划路由时暂停操作，分别验证先受理、先删除、取消以及实际发布后的引用。[并发用例](../../../tests/AtomSSH.Desktop.Tests/ReleaseWorkflowTests.cs)

## 2026-11-24 首版实施与回归

同一规则的启停与删除检查使用当前实例状态。随会话规则绑定在线连接，常驻规则单独建连。监控按主机共享采样，各面板独立管理阈值与暂停。连续三次越限触发告警，连续两次正常恢复。

普通配置包先整体校验，再按依赖顺序列出可选条目。每次写入前重读本机内容，报告预览后发生的变化。缺少本地凭据的档案可经确认写入。回归覆盖无效设置导致预检失败、本地修改得到保留以及其他条目独立写入。[导入用例](../../../src/AtomSSH.Application/ImportExport/PackageReview.cs) · [跨模块回归](../../../tests/AtomSSH.Desktop.Tests/ReleaseWorkflowTests.cs)

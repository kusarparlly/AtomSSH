# AtomSSH.Core × AtomUI.City 审计

> 选型结论：核心端口全部沿用 .NET 和 AtomSSH 值对象。 [工程职责](../../modules/core/responsibilities.md) · [七模块主矩阵](../city-migration-matrix.md#7-主矩阵)
>
> 审计基线：AtomUI.City `7f273ea9b9c2f022b9d4116b1af163641fe0dd9e`。

Core 定义领域模型、值对象、结果和跨模块端口。现有项目仅使用 .NET 基础类型，15 个 City 能力单元的审计结论均为 `否`。 [Core 边界](../../modules/core/overview.md) · [项目配置](../../../src/AtomSSH.Core/AtomSSH.Core.csproj) · [City 能力清单](../../../external/AtomUI.City/README.md#package-model)

## City 能力逐项核对

[City 合同、源码与测试](../city-migration-matrix.md#逐模块核对依据)

| City 能力 | 判定依据 |
| --- | --- |
| Core | Host、DI 与应用生命周期由生产组合根承担。Core 端口表达业务合同。 |
| Mvvm | `OperationResult<T>` 表达业务值或 `SshError`。City `OperationExecutionResult` 表达命令执行状态、耗时和异常。 |
| Routing、Presentation | `ConnectionRoute` 表达 SSH 目标与跳板链。页面路由、窗口和视图生命周期由 Desktop 负责。 |
| State、EventBus | Core 定义业务快照。发布、订阅及状态所有权由运行时和用例模块负责。 |
| Data、Security | AtomSSH 使用自身的仓储和 SSH 凭据端口，支持按连接解析凭据。City 能力面向应用传输和应用账号。 |
| Localization、PluginSystem | 本地化、插件发现和卸载属于应用运行时。 |
| Build、Generators、Testing、Cli、Templates | Build 含内部 Build.Tasks，构建任务由 MSBuild 加载。Generators 负责生成注册，Testing 服务 City 宿主测试，Cli 与 Templates 用于搭建工程。Core 以现有领域契约测试验证。 |

命令执行合同与 SSH 路径的证据分别见 [City MVVM API](../../../external/AtomUI.City/docs/modules/mvvm/api-contracts.md)、[City Routing](../../../external/AtomUI.City/docs/modules/routing/overview.md)、[业务结果](../../../src/AtomSSH.Core/Results/OperationResult.cs) 与 [连接路径模型](../../../src/AtomSSH.Core/Network/NetworkModels.cs)。

## 凭据对象的诊断格式化

用合成凭据验证，凭据材料和 lease 的默认 `ToString()` 会带出明文，封装它们的 `OperationResult<CredentialLease>` 也会输出该内容。证据限于对象格式化。City Security 的应用账号凭据合同与这个格式化问题无关。 [凭据模型](../../../src/AtomSSH.Core/Credentials/Credentials.cs) · [City 凭据合同](../../../external/AtomUI.City/src/AtomUI.City.Security/ICredentialStore.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 为凭据材料和 lease 提供安全字符串表示。使用合成凭据验证直接格式化和经 `OperationResult` 间接格式化时只输出安全摘要。 | |

## 已确认职责的逐场景匹配

Core 的 25 项职责分别核对下列最相关的 City 单元，其余 City 单元沿用上方能力表的排除理由。业务合同保持零 City 引用。各「决议」链接包含工程分工、代码现状及验收条件。

### 1. SSH 主机档案的数据校验

核对 Core、Mvvm。名称、地址、用户名、端口及自引用均可离线判断。Host 启停和表单验证的生存期与档案规则无关。 [决议 1](../../modules/core/responsibilities.md#1-ssh-主机档案的数据校验) · [档案模型](../../../src/AtomSSH.Core/Profiles/SshProfile.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 将字段校验收回 Core，手工保存与导入调用同一规则。端口 70000 在各入口定位到同一字段，合法档案离线可保存。 |  |

### 2. 主机分组的身份与档案归属

核对 State、Data。稳定分组 ID 需要跨重启保留，应用内的观察值无法表达持久身份。 [决议 2](../../modules/core/responsibilities.md#2-主机分组的身份与档案归属) · [档案和分组模型](../../../src/AtomSSH.Core/Profiles/SshProfile.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 定义独立分组身份和可空的归属引用。改名保持 ID，最后一台主机移走后仍能读回空组。多级分组本轮暂缓。 |  |

### 3. 主机档案的复制与引用

核对 State、Security。复制单位是档案配置。可共享的是凭据、跳板及分组的引用标识。 [决议 3](../../modules/core/responsibilities.md#3-主机档案的复制与引用) · [档案模型](../../../src/AtomSSH.Core/Profiles/SshProfile.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 为副本分配新档案 ID，复制配置并沿用所选引用。改动副本后原档案和已存在的会话继续使用各自的数据。 |  |

### 4. 删除主机档案时的引用检查

核对 State、EventBus。删除依据是按档案查到的实际配置引用及占用。通知只能使展示刷新。 [决议 4](../../modules/core/responsibilities.md#4-删除主机档案时的引用检查) · [档案模型](../../../src/AtomSSH.Core/Profiles/SshProfile.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 定义可定位的阻塞项，包含跨主机传输的源和目标、跳板及监控等引用。传输完成后按最新状态复核，已结束的历史仍可查询。 |  |

### 5. 主机可达性快照与周期刷新

核对 State、Data。快照记录一次已发生的探测。是否启用周期刷新、观察多久由对应功能决定。 [决议 5](../../modules/core/responsibilities.md#5-主机可达性快照与周期刷新) · [网络模型](../../../src/AtomSSH.Core/Network/NetworkModels.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 补测量端点、观测范围、时间和耗时，区分取消、未测和超时。只测通跳板时目标仍显示未验证。 |  |

### 6. 路径预览与单次连接采用的路径

核对 Routing、State。SSH 路径由本次尝试实际使用的节点构成。页面导航历史无法表示协议事实。 [决议 6](../../modules/core/responsibilities.md#6-路径预览与单次连接采用的路径) · [路径模型](../../../src/AtomSSH.Core/Network/NetworkModels.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 分别表达拟用路径与连接实例的实际路径。编辑档案后再查询旧连接仍返回原路径。 |  |

### 7. SSH 服务端主机指纹与信任确认

核对 Security、Mvvm。SSH 服务端身份按尝试、节点与端点确认，应用主体权限不参与比对。 [决议 7](../../modules/core/responsibilities.md#7-ssh-服务端主机指纹与信任确认) · [主机信任模型](../../../src/AtomSSH.Core/Hosts/KnownHostEntry.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 信任请求带上实际端点、算法、新旧指纹及原记录依据。确认期间并行决定改变原记录时重新核实，取消保留旧值。 |  |

### 8. 登录凭据的引用与单次认证使用期限

核对 Security、State。认证材料只在一次认证期限内使用，之后的重连重新解析引用。已有格式化问题另有主记录。 [决议 8](../../modules/core/responsibilities.md#8-登录凭据的引用与单次认证使用期限) · [凭据模型](../../../src/AtomSSH.Core/Credentials/Credentials.cs) · [凭据格式化](#凭据对象的诊断格式化)

### 9. SSH 连接与远端终端通道的归属

核对 Presentation、Core。一个 SSH 连接能承载多条终端通道，窗口对象无法代表远端使用者。 [决议 9](../../modules/core/responsibilities.md#9-ssh-连接与远端终端通道的归属) · [Core 运行时接口](../../../src/AtomSSH.Core/Ports/RuntimePorts.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 分别定义连接和通道标识及操作端口。关闭或 resize 一侧分屏时，另一通道继续使用原尺寸和连接。首版同一标签的分屏共用一条 SSH 连接，每个分屏拥有独立终端通道。 |  |

### 10. 关闭最后一个终端标签后的连接释放

核对 Core、Presentation。Host 知道应用启停，连接能否释放取决于 Session 掌握的实际使用者。 [决议 10](../../modules/core/responsibilities.md#10-关闭最后一个终端标签后的连接释放) · [会话用例](../../../src/AtomSSH.Application/Sessions/SessionAppService.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 定义按连接实例查询占用及分别关闭通道、断开连接的合同。关闭最后一个终端后转发仍能使用连接，最终一个使用者退出后释放一次。 |  |

### 11. 连接尝试的标识、取消与重试

核对 Mvvm、Core。用户在握手前就能取消。业务尝试标识独立于桌面命令的执行标识。 [决议 11](../../modules/core/responsibilities.md#11-连接尝试的标识取消与重试) · [建连用例](../../../src/AtomSSH.Application/Sessions/SessionAppService.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 在等待网络前返回尝试 ID，结果携带该 ID。取消 A 后 B 成功，A 晚到的结果仅允许收尾 A。 |  |

### 12. SFTP 传输队列的任务受理与逐任务取消

核对 Core、Mvvm、EventBus。队列接管后，本次执行与页面等待各有取消范围。 [决议 12](../../modules/core/responsibilities.md#12-sftp-传输队列的任务受理与逐任务取消) · [提交用例](../../../src/AtomSSH.Application/Transfers/TransferAppService.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 区分提交受理、执行中取消和已停止，按任务及执行关联令牌与进度。A、B 并行时取消 B，A 保持读写。 |  |

### 13. 覆盖传输的旧文件保护与提交结果

核对 Data、State。字节进度无法证明目标已安全替换。上传和双端复制的提交点在远端，下载在本地。 [决议 13](../../modules/core/responsibilities.md#13-覆盖传输的旧文件保护与提交结果) · [SFTP 文件读写](../../../src/AtomSSH.Session/Sftp/SshNetSftpFileTransfer.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 定义提交结果及实际目标。覆盖中途取消保留旧文件，提交不明可以核实，已交付但写历史失败只补记。 |  |

### 14. 传输任务的当前状态与主机删除保护

核对 State、EventBus。单一当前状态供队列、历史及删除检查共用，投影仅用于读取。 [决议 14](../../modules/core/responsibilities.md#14-传输任务的当前状态与主机删除保护) · [传输模型](../../../src/AtomSSH.Core/Transfers/TransferModels.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 将描述上的旧初始状态与最新执行结果区分。描述仍为排队而结果已完成时，删除检查采用后者。 |  |

### 15. 远端到远端复制的本机流式中转

核对 Data、Core。LocalRelay 使用两个 SFTP 端点和一项任务。City 的应用传输没有这项双端文件提交语义。 [决议 15](../../modules/core/responsibilities.md#15-远端到远端复制的本机流式中转) · [双端规划](../../../src/AtomSSH.Application/Transfers/TransferAppService.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 表达固定的两端、单次执行和实际交付结果。中途失败标出源读或目标写，分块转发的已传字节和完成提交分别确认。 |  |

### 16. SFTP 文件浏览与操作的目标归属

核对 Routing、Mvvm。现有远端目录与文件操作已接收档案和路径。保留 Core 合同，界面的请求顺序由 Desktop 处理。 [决议 16](../../modules/core/responsibilities.md#16-sftp-文件浏览与操作的目标归属) · [文件项模型](../../../src/AtomSSH.Core/Sftp/SftpModels.cs)

### 17. 传输中断后的手动重试与交付核实

核对 Data、State。手动重试先读取交付事实，重试资格和执行次数归原任务。 [决议 17](../../modules/core/responsibilities.md#17-传输中断后的手动重试与交付核实) · [重试用例](../../../src/AtomSSH.Application/Transfers/TransferAppService.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 表达未交付、待核实及已交付。保留原 ID、目标和策略，新执行从零起算，旧执行的通知不能覆盖新结果。 |  |

### 18. 多条连接路径的选择与跳板校验

核对 Routing。多个 SSH 跳板候选、缺失与循环是选路结果，页面路由只负责呈现选择入口。 [决议 18](../../modules/core/responsibilities.md#18-多条连接路径的选择与跳板校验) · [规划请求与路径模型](../../../src/AtomSSH.Core/Network/NetworkModels.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 补候选或配置错误结果。显式选择失效时返回原因，有两个可用候选时等待选择，同一次预览、测试和建连沿用有效选择。 |  |

### 19. 端口转发规则的本地复用与运行归属

核对 Core、State。规则 ID 可持久保存。活跃实例和所属连接只在运行期间有效。 [决议 19](../../modules/core/responsibilities.md#19-端口转发规则的本地复用与运行归属) · [规则仓库](../../../src/AtomSSH.Infrastructure/PortForwarding/JsonPortForwardProfileRepository.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 补规则生命周期、具体连接绑定及独立的启停结果。端口占用时仍可查已保存的规则。手动停止的规则保持停止。 |  |

### 20. 主机详情中的本地登录凭据可用性

核对 Security、Data。主机详情展示本地就绪程度，只有 SSH 认证可以确定服务器是否接受凭据。 [决议 20](../../modules/core/responsibilities.md#20-主机详情中的本地登录凭据可用性) · [凭据模型](../../../src/AtomSSH.Core/Credentials/Credentials.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 定义无需解密的就绪摘要，区分缺少条目、缺少材料、类型不符和按次输入口令。原私钥移动后导入副本仍可按引用判断。 |  |

### 21. 命令片段的填入与执行

核对 Mvvm、Presentation。命令片段的业务动作及目标由发起时的通道决定。 [决议 21](../../modules/core/responsibilities.md#21-命令片段的填入与执行) · [片段模型](../../../src/AtomSSH.Core/CommandSnippets/CommandSnippet.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 表达填入或执行、通道 ID、需确认标记及最终文本。多行先本机预览，取消时零写入，确认后按通道编码发送。 |  |

### 22. 设置的生效时机与终端默认值

核对 Localization、State。应用文案切换、应用主题生效和 SSH 通道编码选择分别处理。 [决议 22](../../modules/core/responsibilities.md#22-设置的生效时机与终端默认值) · [全局设置](../../../src/AtomSSH.Core/Settings/ApplicationSettings.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 定义逐项有效值和来源，次序为档案覆盖、已保存的全局值、内置默认值。修改全局编码后，已开的通道仍按创建时的编码收发。 |  |

2026-11-26 五项终端设置分别记录有效值及来源。未设置的项可以继承，显式设置为零的回看行数也可以保留。既有配置文件中明确保存的值继续作为全局值，未写入的字段采用内置值。修改其他设置并重启后，两者仍可区分。[解析规则](../../../src/AtomSSH.Core/Terminal/TerminalChannelSettings.cs) · [旧配置回归](../../../tests/AtomSSH.Infrastructure.Tests/InfrastructureModuleTests.cs)

### 23. 连接诊断的节点、阶段与实际结果

核对 Data、Routing。TCP、代理握手、主机指纹及认证是不同的实际观测阶段。 [决议 23](../../modules/core/responsibilities.md#23-连接诊断的节点阶段与实际结果) · [诊断模型](../../../src/AtomSSH.Core/Network/NetworkModels.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 定义节点、阶段、耗时及未验证原因。入口 TCP 成功而目标指纹被拦截时，可同时呈现两项结果。 |  |

### 24. 普通配置包的导入预检与部分写入

核对 Data、EventBus。配置包确认范围和部分提交结果是本地业务合同。 [决议 24](../../modules/core/responsibilities.md#24-普通配置包的导入预检与部分写入) · [配置包与结果模型](../../../src/AtomSSH.Core/ImportExport/ImportExportModels.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 表达包版本、条目、覆盖依据及实际写入/失败/未处理项。取消预览零写入，提交部分失败仅重试未完成项。 |  |

### 25. Linux 主机监控的采集授权与告警

核对 Core、State、EventBus。持久面板与本次运行的样本、阈值告警各有时限。 [决议 25](../../modules/core/responsibilities.md#25-linux-主机监控的采集授权与告警) · [运行时端口](../../../src/AtomSSH.Core/Ports/RuntimePorts.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 表达成员启用、采样时间、不可用原因及按主机、指标、挂载点归属的告警。连续越限只记一次，恢复后再次越限才产生下一次告警。 |  |

## 2026-11-26 主机删除与引用

档案删除成功时同时移除该档案的前置代理绑定。删除被拒、提交失败或在提交前取消时，档案和绑定均保留。共享代理资产与其他档案的绑定继续可用。[仓储端口](../../../src/AtomSSH.Core/Ports/Repositories.cs)

同一用户的多个实例共用数据目录时，删除提交也要核实其他实例的活动引用。实例间以主机标识、使用者类型和使用者标识对应同一条引用。无法核实和删除正在进行各有可重试的结果。会话快照、传输路径与凭据继续留在所属模块。[实例间引用端口](../../../src/AtomSSH.Core/Profiles/ProfileDeletionReview.cs)

删除预检按主机返回档案是否存在和全部阻止删除的引用。每条引用携带类型、所有者标识和可选名称。跨主机复制分别标识源端和目标端。仓储提交时发现新引用，也能返回同一结构供界面展示。[删除结果契约](../../../src/AtomSSH.Core/Profiles/ProfileDeletionReview.cs)

终端、浏览和转发端口接受发起阶段分配的实例标识，使删除预检可以在路由规划、运行时登记及关闭阶段识别同一使用者。直接调用运行时的调用方也可由运行时分配标识。[运行时端口](../../../src/AtomSSH.Core/Ports/RuntimePorts.cs)

## 2026-11-24 首版实施与回归

主机档案包含标签与稳定分组标识。TCP 探测记录实际端点、阶段、时间、耗时与错误。SSH 快照提供开始时间、协商算法及服务端指纹。随会话转发记录所属会话和启动时采用的规则。传输进度包含执行次数、执行进程、提交阶段、实际交付路径和历史显示标记。[传输契约](../../../src/AtomSSH.Core/Transfers/TransferModels.cs) · [设置校验](../../../src/AtomSSH.Core/Settings/SettingsValidation.cs)

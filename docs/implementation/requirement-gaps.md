# AtomSSH 需求实现缺口

本文按八份桌面设计稿的顺序，记录当前工程与[业务功能能力清单](../product/features.md)、[七模块职责](../modules/overview.md)之间的差距。框架审计见 [City 迁移矩阵](city-migration-matrix.md)。

当前 `AtomSSH.Desktop` 已实现 City Host 组装、生产模块注册、启动检查、启停和失败回滚。可执行入口启动 Host 后停止。八页均缺少桌面界面、导航与交互接线。下表另外指出各页仍缺的应用和运行时行为。`未实现` 表示缺少该能力的生产路径，`部分实现` 表示已具备某些模型、用例或运行时能力。 [Desktop 入口](../../src/AtomSSH.Desktop/Program.cs) · [Host 既有验收](desktop-city-core.md)

第三轮复核覆盖八张 PNG、对应 HTML 附注和生产调用路径。「未实现」「部分实现」说明工程现状。表内另行标明首版待定和延后范围。真实服务器与窗口交互的验收范围见文末。

## 01 终端工作台

[图面与交互说明](../design/atomssh/01-terminal-workbench.html)

| 关联需求 | 已有实现 | 缺失行为 | 源码或审计证据 |
| --- | --- | --- | --- |
| [新建标签、连接状态和重连](../product/features.md#标签连接尝试与终端通道) | `OpenTerminalAsync` 规划路径后等待握手和 Shell 创建，成功后分配并登记会话 ID。失败经本次调用返回，快照只查询已登记会话。 | **部分实现**。建连前缺少可查询和取消的尝试 ID、分段状态与失败结果。重试应创建新尝试，关闭或晚到结果按原尝试处理。显式断开时的任务确认见[传输中心](#03-传输中心)。 | [会话用例](../../src/AtomSSH.Application/Sessions/SessionAppService.cs) · [会话登记和快照](../../src/AtomSSH.Session/Connections/SshNetSessionRuntime.cs) |
| [连接取消与资源清理](../product/features.md#标签连接尝试与终端通道) | 建连前检查取消，再进入同步握手。关闭已创建的会话时，`CloseAsync` 先移除登记，随后释放终端和连接。 | **部分实现**。缺少握手中的取消或有界等待。关闭时若终端释放抛错，后续连接释放会被跳过，原会话 ID 已无法查到该资源。需要保留清理失败的归属并处理其余资源，避免成功尝试与取消互相覆盖。 | [连接器](../../src/AtomSSH.Session/Connections/SshNetClientConnector.cs) · [会话关闭和释放](../../src/AtomSSH.Session/Connections/SshNetSessionRuntime.cs) · [取消与释放审计](city-audit/session.md#连接取消与分段释放) |
| [终端渲染与分屏](../product/features.md#工作台交互) | Session 为每个活动会话创建一个 PTY，通道提供输入、输出和 resize。 | **部分实现**。缺少终端渲染、剪贴板、滚屏及 GUI 的受控 I/O。每个终端通道须可独立标识，输入、输出及尺寸更新作用于该通道。可调整或独立关闭的分屏、同机分屏布局及跨机布局属首版待定。 | [终端通道](../../src/AtomSSH.Session/Terminal/SshNetTerminalChannel.cs) · [会话和通道审计](city-audit/session.md#会话分屏与-sftp-通道的所有权) |
| [会话拓扑与协商结果](../product/features.md#工作台交互) | 路径计划用于建连，连接时校验 Host Key。登记的会话保留档案 ID、连接与通道。 | **部分实现**。缺少按连接展示实际采用路径、按尝试与节点查询已验证阶段、指纹判定和实际失败原因的合同。展示协商算法、详细阶段耗时和会话时长属首版待定。详见[代理与路径](#07-代理)。 | [会话快照合同](../../src/AtomSSH.Core/Terminal/TerminalModels.cs) · [会话运行时](../../src/AtomSSH.Session/Connections/SshNetSessionRuntime.cs) |
| [片段发送与确认](../product/features.md#片段发送与确认) | 可列出、保存、删除片段，按指定会话 ID 使用 UTF-8 发送。 | **部分实现**。缺少片段管理界面及在发起时固定目标通道、按其实际编码发送的流程。单行填入、显式执行、标记片段执行前确认及多行预览须落实。多主机选取和确认、临时结果标签、失败重跑及转为常驻分屏延后。 | [片段用例](../../src/AtomSSH.Application/CommandSnippets/CommandSnippetAppService.cs) · [目标和编码审计](city-audit/application.md#命令片段的发送目标与编码) |
| [工作台快捷操作](../product/features.md#工作台交互) | Host 入口负责启停，会话用例以已保存的档案 ID 发起连接。 | **未实现**。标题栏缺少从已保存档案发起连接的入口。临时地址连接、Ctrl+K 面板及其主机或设置项定位、Ctrl+T 新建和 Ctrl+W 关闭标签属于首版待定。 | [Desktop 入口](../../src/AtomSSH.Desktop/Program.cs) · [会话打开入口](../../src/AtomSSH.Application/Sessions/SessionAppService.cs) |
| [跨页保活与状态口径](../product/features.md#工作区与全局状态) | Session、Transfer、端口转发各自提供查询，Desktop 目前只装配 Host。 | **部分实现**。缺少跨页保留工作台上下文、从主机库激活已有标签及返回原工作位置。全局状态栏的会话数、分向速率、转发与错误统计及其展示位置属首版待定。 | [Desktop 入口](../../src/AtomSSH.Desktop/Program.cs) · [运行时端口](../../src/AtomSSH.Core/Ports/RuntimePorts.cs) · [视图激活审计](city-audit/desktop.md#工作台路由与视图激活) |
| [SSH 连接与终端通道各自的状态](../product/features.md#标签连接尝试与终端通道) | `ReadAsync` 返回读取字节数，`ResizeAsync` 已调用远端尺寸变更。会话快照只根据 `Client.IsConnected` 映射状态。 | **部分实现**。缺少通道就绪、结束或 I/O 失败的独立状态及向工作台报告的路径。例如 Shell 已退出但 SSH 连接仍在时，需恢复该终端的操作入口。尺寸更新、输入焦点及每通道滚屏还需关联到实际活跃通道。 | [终端读写与尺寸](../../src/AtomSSH.Session/Terminal/SshNetTerminalChannel.cs) · [快照状态生成](../../src/AtomSSH.Session/Connections/SshNetSessionRuntime.cs) |
| [确认的片段内容与发送结果](../product/features.md#发送目标与执行确认) | `SendAsync` 以片段 ID 查当前内容，向会话通道发送文本并返回写入结果。 | **部分实现**。缺少所选目标与已确认命令内容的绑定。若确认期间片段被编辑，仅凭 ID 再读取会得到新内容。还缺少区分「已写入终端」与可归属的远端执行结果的合同。执行确认和多目标流程采用各自的产品范围。 | [片段发送实现](../../src/AtomSSH.Application/CommandSnippets/CommandSnippetAppService.cs) · [终端输入端口](../../src/AtomSSH.Core/Ports/RuntimePorts.cs) |
| [快发的插入与提交方式](../product/features.md#发送目标与执行确认) | 片段完整写入终端流。若文本末尾没有 LF，`SendAsync` 会追加 LF。 | **部分实现**。需落实单行默认填入、显式执行及标记片段的执行前确认。含换行的文本须先在本机预览，实际写入与最终确认的内容、目标通道和编码一致。 | [片段文本和换行处理](../../src/AtomSSH.Application/CommandSnippets/CommandSnippetAppService.cs) · [终端通道输入](../../src/AtomSSH.Session/Terminal/SshNetTerminalChannel.cs) · [Core 第 21 项](../modules/core/responsibilities.md#21-命令片段的填入与执行) |

## 02 主机库

[图面与交互说明](../design/atomssh/02-host-manager.html)

| 关联需求 | 已有实现 | 缺失行为 | 源码或审计证据 |
| --- | --- | --- | --- |
| [主机列表、详情和分组](../product/features.md#主机库交互) | 主机档案可列出、读取、保存和删除。分组只有名称。 | **部分实现**。新建和编辑抽屉、档案复制、主机标签、按设计字段搜索与筛选。已确认的空组、稳定组 ID、改名保留成员及兼容旧组名尚缺。分组树方案待整体评审，现有存储也无法表达子组提升和直属主机归入未分组。 | [主机用例](../../src/AtomSSH.Application/Profiles/ProfileAppService.cs) · [分组树评审场景](../modules/application/responsibilities.md#4-分组树与删除父组) · [主机模型](../../src/AtomSSH.Core/Profiles/SshProfile.cs) |
| [连接测试和激活已有标签](../product/features.md#主机档案与状态口径) | 有按需 TCP 诊断和打开终端用例，每次打开终端会请求新建连接。 | **部分实现**。缺少用户可查询的连接测试结果。打开用例需按档案 ID 和用途定位原标签、归并进行中的默认请求，并支持显式新建独立连接。 | [TCP 诊断](../../src/AtomSSH.Network/Diagnostics/TcpNetworkDiagnosticsService.cs) · [打开终端](../../src/AtomSSH.Application/Sessions/SessionAppService.cs) · [Application 第 1 项](../modules/application/responsibilities.md#1-从主机库重复打开终端或-sftp) |
| [批量打开终端](../product/features.md#主机库交互) | 现有打开入口一次接收一份档案。 | **部分实现**。需固定勾选范围，逐台复用默认打开规则，按档案关联标签和独立的连接尝试。等待确认或失败时，其他主机仍能继续，重试仅作用于对应档案。 | [现有单机入口](../../src/AtomSSH.Application/Sessions/SessionAppService.cs) · [Application 第 3 项](../modules/application/responsibilities.md#3-批量打开终端的标签复用与逐台结果) |
| [删除和引用保护](../product/features.md#主机档案与状态口径) | 删除用例接收单个档案 ID，逐类检查跳板、会话、转发与传输，在找到首项阻塞时返回。网络清单节点可保存档案 ID。 | **部分实现**。需补齐全部阻塞对象的预检，覆盖网络清单与监控面板引用。批量删除还需固定用户确认的档案集合，防止并发新引用与实际删除相冲突，并逐项返回结果。 | [删除检查](../../src/AtomSSH.Application/Profiles/ProfileAppService.cs) · [网络清单节点](../../src/AtomSSH.Core/Network/NetworkModels.cs) · [Application 第 2 项](../modules/application/responsibilities.md#2-批量删除主机档案的预检与确认范围) |
| [空态引导与外部导入](../product/features.md#兼容格式与导入结果) | 已有导入用例和配置冲突模型，入口面向 AtomSSH 配置包。 | **部分实现**。首次使用时的导入引导。待定格式缺少解析及输入入口，涉及拖入 `known_hosts`、粘贴 SSH 命令、OpenSSH config、PuTTY 注册表及 CSV。也缺少外部记录的拆分归组和重名处理。凭据迁移见 [钥匙串](#06-钥匙串)。 | [导入用例](../../src/AtomSSH.Application/ImportExport/ImportExportAppService.cs) · [导入审计](city-audit/infrastructure.md#导入预览校验与部分提交) |
| [应用配置包导入结果](../product/features.md#兼容格式与导入结果) | 自有配置包可导入和导出，会阻止不支持的包版本。预览跳过设置区段，提交先写主机，再读取并写入设置和后续区段。结果只含冲突和已导入区段数。 | **部分实现**。包内设置数据损坏时，可能先写入主机才收到失败。缺少全部区段与引用的提交前校验，部分失败或取消时也缺少逐项已写入结果和可重试项。页面需根据实际提交结果刷新。 | [配置包预览与写入顺序](../../src/AtomSSH.Infrastructure/ImportExport/LocalImportExportService.cs) · [导入结果模型](../../src/AtomSSH.Core/ImportExport/ImportExportModels.cs) · [导入审计](city-audit/infrastructure.md#导入预览校验与部分提交) |
| [主机探测结果与扫描汇总](../product/features.md#主机档案与状态口径) | TCP 探测失败返回错误，成功从 `CheckEndpointAsync` 返回空错误。`NetworkDiagnosticResult` 保存路径和错误集合。 | **部分实现**。缺少按档案、路径和时间记录探测结果的快照，应区分可达、不可达、未探测和已过期。周期刷新、最近扫描及在线／离线汇总属首版待定。 | [TCP 探测结果](../../src/AtomSSH.Network/Diagnostics/TcpNetworkDiagnosticsService.cs) · [诊断结果合同](../../src/AtomSSH.Core/Network/NetworkModels.cs) |
| [最近会话的档案归属](../product/features.md#主机档案与状态口径) | 运行时登记会话对应的档案，关闭时从内存移除此项。快照无开闭时间。 | **未实现**。缺少首版待定的按档案查询最近会话记录，以及开始时间、持续时长和最终状态的来源。 | [会话登记和关闭](../../src/AtomSSH.Session/Connections/SshNetSessionRuntime.cs) · [会话快照](../../src/AtomSSH.Core/Terminal/TerminalModels.cs) |
| [档案引用与凭据就绪](../product/features.md#主机档案与状态口径) | `SaveAsync` 检查基础字段、凭据引用是否为空及单个跳板是否存在。凭据是否存在、材料是否匹配认证方式在连接过程中才发现。 | **部分实现**。缺少按字段反馈凭据就绪、失效或认证类型不匹配的查询和校验。主机详情和连接测试还缺少来自同一已保存引用的状态。多级跳板校验见 [代理与路径](#07-代理)。 | [档案保存校验](../../src/AtomSSH.Application/Profiles/ProfileAppService.cs) · [凭据解析及材料兼容](../../src/AtomSSH.Session/Connections/SshNetConnectionInfoFactory.cs) · [凭据仓储](../../src/AtomSSH.Infrastructure/Credentials/LocalCredentialStore.cs) |
| [完成任务后的引用判定](../product/features.md#主机档案与状态口径) | 任务描述在提交时保存，调度器另写最新进度。删除检查对任务描述内的状态和活动状态 ID 取并集。 | **部分实现**。例如以 `Pending` 提交的任务在最新进度中变为 `Succeeded` 后，原描述仍可能使删除被拦。引用判定需要以任务的有效状态为准，并保留已完成的历史。 | [删除判定的 IsTransferBlocking](../../src/AtomSSH.Application/Profiles/ProfileAppService.cs) · [提交与任务保存](../../src/AtomSSH.Application/Transfers/TransferAppService.cs) · [独立进度写入](../../src/AtomSSH.Transfer/Scheduling/SftpTransferTaskScheduler.cs) |
| [普通配置导入的缺失凭据引用](../product/features.md#导入前预览与结果归属) | 导出配置包包含主机档案及其 `CredentialRef`，导出路径未读取钥匙串材料。预览查已有档案 ID，导入分段写入。 | **部分实现**。需在预览时校验目标设备上的凭据引用。缺失凭据时允许确认导入档案，导入后在主机详情提示补配。 | [Core 第 24 项](../modules/core/responsibilities.md#24-普通配置包的导入预检与部分写入) · [配置包导出与预览](../../src/AtomSSH.Infrastructure/ImportExport/LocalImportExportService.cs) · [凭据引用](../../src/AtomSSH.Core/Profiles/SshProfile.cs) |
| [包内重复与覆盖确认](../product/features.md#导入前预览与结果归属) | 主机预览将包内各条目与仓库现有 ID 比对。提交逐项保存，仓库按 ID 替换；导入选项以整个配置包选择是否覆盖。 | **部分实现**。目标库原先没有该 ID 时，包内的同 ID 主机可连续写入并由后者覆盖，即使选择遇到冲突即停止。选择覆盖后，重新预览发现的新冲突也缺少再次确认的边界。需要检出包内重复项并绑定已确认的覆盖对象。 | [PreviewImportAsync 与 ImportAsync](../../src/AtomSSH.Infrastructure/ImportExport/LocalImportExportService.cs) · [按 ID 保存档案](../../src/AtomSSH.Infrastructure/Profiles/JsonSshProfileRepository.cs) |

## 03 传输中心

[图面与交互说明](../design/atomssh/03-transfer-center.html)

| 关联需求 | 已有实现 | 缺失行为 | 源码或审计证据 |
| --- | --- | --- | --- |
| [双栏、标签和目录刷新](../product/features.md#浏览上下文与文件状态) | 可按档案和路径执行远端查询、创建、删除和重命名，操作返回列表或成功／失败。 | **部分实现**。缺少 SFTP 标签、目录的加载与错误状态及文件操作目标绑定。切换标签后旧查询和刷新仍须归属原目录。双栏的独立排序、面包屑、统计、拖放及 F5 上传、F6 下载等增强交互属首版待定。 | [SFTP 用例](../../src/AtomSSH.Application/Sftp/SftpAppService.cs) · [双栏审计](city-audit/desktop.md#双栏-sftp-浏览和刷新) |
| [终端和 SFTP 会话复用](../product/features.md#双栏文件管理) | SFTP 工厂根据 profile 和 route 建立独立客户端。 | **未实现 · 首版待定**。终端与 SFTP 标签跨用途共用底层 SSH 连接及认证的策略待定。同一档案、同一用途再次打开时应优先激活现有标签或显示正在进行的尝试，见[主机库](#02-主机库)。 | [SFTP 客户端工厂](../../src/AtomSSH.Session/Sftp/SshNetSftpClientFactory.cs) · [会话和通道审计](city-audit/session.md#会话分屏与-sftp-通道的所有权) |
| [入队、进度和并发占用](../product/features.md#队列和断线处理) | 任务描述先保存，再等待固定的四个执行名额之一。进度从开始和终态写入，`BytesPerSecond` 始终写空。上传、下载及 LocalRelay 的完成字节值取自源大小或流长度数据。 | **部分实现**。缺少受理后立即返回任务 ID、排队原因和复制过程的实际字节计数，源长度变化时需独立核对结果。全局队列须展示各任务进度，状态栏分向汇总、并发占用和文件栏写入标识属首版待定。 | [传输提交](../../src/AtomSSH.Application/Transfers/TransferAppService.cs) · [大小和复制处理](../../src/AtomSSH.Session/Sftp/SshNetSftpFileTransfer.cs) · [进度写入](../../src/AtomSSH.Transfer/Scheduling/SftpTransferTaskScheduler.cs) |
| [取消、重试和关闭](../product/features.md#队列和断线处理) | 支持单项取消和重试。取消请求可直接写 `Cancelled`。SFTP 适配器可能将取消转换为错误结果，调度器对返回的失败尝试写 `Failed`，与抛出取消异常的路径不同。 | **部分实现**。每项任务需独立取消并等待实际 I/O 停止，由 Transfer 确认唯一终态。手动重试前须查询最新状态及交付结果，隔离各次执行。主动断开时需支持等待或强制断开。退出按实际交付收尾。暂停和优先级首版待定，按字节续传延后。 | [适配器异常映射](../../src/AtomSSH.Session/Sftp/SshNetSftpFileTransfer.cs) · [错误类别](../../src/AtomSSH.Session/Errors/SshNetErrorMapper.cs) · [取消和终态分支](../../src/AtomSSH.Transfer/Scheduling/SftpTransferTaskScheduler.cs) · [已确认的重试规则](../modules/core/responsibilities.md#17-传输中断后的手动重试与交付核实) |
| [目标冲突与结果](../product/features.md#队列和断线处理) | 有覆盖、存在时失败和改名策略。当前流写入最终目标路径，覆盖下载先打开并截断旧文件。 | **部分实现**。缺少保护旧文件、清理未提交临时文件和按目标实际提交结果报告终态的完整路径。任务行就地选择覆盖、跳过或改名及跳过的展示口径属首版待定。 | [SFTP 文件写入](../../src/AtomSSH.Session/Sftp/SshNetSftpFileTransfer.cs) · [目标文件审计](city-audit/transfer.md#目标文件提交与失败恢复) |
| [远端到远端复制](../product/features.md#远端复制与队列) | 有两端路径规划和 `LocalRelay` 流式中转。打开源或目标失败时直接转发适配器错误，后续读写共用一条复制错误路径。 | **部分实现**。选取并确认两端路径和冲突策略，保留源端读取、目标端写入及提交阶段的失败归属。当前流刷新后即写成功，尚无独立的目标提交结果。目录递归、远端命令及 rsync 沿用延后范围。 | [远端复制用例](../../src/AtomSSH.Application/Transfers/TransferAppService.cs) · [ExecuteRemoteCopyAsync](../../src/AtomSSH.Transfer/Scheduling/SftpTransferTaskScheduler.cs) |
| [远端权限、链接目标和磁盘容量](../product/features.md#浏览上下文与文件状态) | `ToSftpItem` 填充大小与时间，可识别链接类型，`Permissions` 固定传空字符串。文件项和浏览端口分别缺少链接目标和容量查询。 | **部分实现**。缺少首版待定的权限真实值、链接指向及当前文件系统占用。还需区分未知数据、服务端不支持与查询失败，避免空值被当成有效权限或容量。 | [SFTP 文件项投影](../../src/AtomSSH.Session/Sftp/SshNetSftpBrowser.cs) · [文件项合同](../../src/AtomSSH.Core/Sftp/SftpModels.cs) · [浏览端口](../../src/AtomSSH.Core/Ports/RuntimePorts.cs) |
| [任务描述与实际执行配置](../product/features.md#任务归属结果和历史) | Application 保存描述和传给调度器的路径。等待执行后，调度器重新读取档案。重复 ID 在调度器检查，描述已由仓储按 ID 写入。 | **部分实现**。档案在等待期间被修改时，可能用旧路径搭配新认证参数。重复 ID 的提交可能先覆盖原描述，再收到已排队错误。缺少源、目标及冲突策略的一致提交边界，不能保证队列展示和执行所用配置对应。 | [保存和提交顺序](../../src/AtomSSH.Application/Transfers/TransferAppService.cs) · [档案重读与任务 ID 检查](../../src/AtomSSH.Transfer/Scheduling/SftpTransferTaskScheduler.cs) · [任务仓储](../../src/AtomSSH.Infrastructure/Transfers/JsonTransferStores.cs) |
| [对话框的受影响任务范围](../product/features.md#任务归属结果和历史) | SFTP 任务记录主机档案 ID，远端复制记录两个档案 ID。调度器取消以任务 ID 为单位。 | **部分实现**。缺少任务到实际连接的绑定。显式断开时须列出受影响任务、支持等待传完或强制断开并逐项反馈，其他连接继续。单独关闭 SFTP 标签时是否展示同样的提示属首版待定。 | [任务和执行计划](../../src/AtomSSH.Core/Transfers/TransferModels.cs) · [任务取消](../../src/AtomSSH.Transfer/Scheduling/SftpTransferTaskScheduler.cs) |
| [实际写入路径与任务时间线](../product/features.md#任务归属结果和历史) | 重命名策略在文件适配器计算实际路径，上传与下载只返回字节数。任务描述有创建时间，进度没有开始和完成时间。 | **部分实现**。任务结果需保留改名后的实际目标路径。按目标主机和完整路径联动标记文件、显示入队与起止时间、用时及剩余时间属首版待定。 | [实际目标路径和返回值](../../src/AtomSSH.Session/Sftp/SshNetSftpFileTransfer.cs) · [任务与进度合同](../../src/AtomSSH.Core/Transfers/TransferModels.cs) |
| [重启后的队列和历史](../product/features.md#任务归属结果和历史) | 任务描述与进度分别持久化，`ListStateAsync` 只读取进度仓储。Host 启动检查目录和设置。 | **部分实现**。缺少按 ID 合并任务与进度的读取路径、重启时识别残留排队或运行中任务，以及对已完成、失败、取消和中断任务的可查结果。首版待定的「清除已完成」需只处理相应历史。 | [队列查询](../../src/AtomSSH.Application/Transfers/TransferAppService.cs) · [任务和状态仓储](../../src/AtomSSH.Infrastructure/Transfers/JsonTransferStores.cs) · [Host 初始化](../../src/AtomSSH.Desktop/Composition/AtomSSHDesktopModule.cs) |
| [前台等待与已接受任务的生命周期](../product/features.md#任务归属结果和历史) | 创建用例将调用方的令牌传给调度器。`RunScheduledAsync` 用链接令牌等待执行名额并执行 I/O。 | **部分实现**。若调用方令牌随页面退出而取消，已保存的任务也会收到取消请求。缺少前台等待、队列明确接受和用户取消任务之间的边界。 | [提交令牌](../../src/AtomSSH.Application/Transfers/TransferAppService.cs) · [链接令牌的作用范围](../../src/AtomSSH.Transfer/Scheduling/SftpTransferTaskScheduler.cs) |
| [远端改名的目录及并发冲突](../product/features.md#任务归属结果和历史) | 上传和远端中转共用远端改名方法。目标为根目录下的绝对路径时，路径拆分得到空目录，重名候选变为相对路径。远端检查是否存在后另行打开写入。 | **部分实现**。改名后应保留原父目录和绝对路径形式。重名候选在检查后被占用时需重新按策略处置；当前 `Rename` 即使再次发现候选存在，也不会像 `FailIfExists` 一样停止。 | [CreateUniqueRemotePath、UploadAsync 和 OpenWriteAsync](../../src/AtomSSH.Session/Sftp/SshNetSftpFileTransfer.cs) |
| [文件结果成功但状态未落盘](../product/features.md#任务归属结果和历史) | 上传或下载成功后，调度器将保存进度的结果直接作为操作结果。LocalRelay 在流释放之前尝试写成功状态。 | **部分实现**。文件已写而终态保存失败时，调用会收到仓储错误，已存进度可能仍是运行中。LocalRelay 在写成功后若释放失败，也可能出现成功记录与调用异常并存。需要可核对实际文件结果，并区分传输失败和结果记录失败。 | [各类执行和终态保存](../../src/AtomSSH.Transfer/Scheduling/SftpTransferTaskScheduler.cs) · [流释放](../../src/AtomSSH.Session/Sftp/SshNetSftpFileStreamLease.cs) |
| [远端复制的真实源和目标](../product/features.md#远端复制与队列) | `ValidateRemoteCopyTask` 检查档案 ID 不同和路径非空。打开源时读取文件属性后直接尝试开流。 | **部分实现**。缺少明确的源文件类型校验。两个档案实际指向同一远端文件时仍可通过校验，采用覆盖策略会尝试读写同一文件。需要在写入前判定已能确认的同一源目标并反馈原因。 | [ValidateRemoteCopyTask](../../src/AtomSSH.Application/Transfers/TransferAppService.cs) · [远端开流](../../src/AtomSSH.Session/Sftp/SshNetSftpFileTransfer.cs) |

## 04 设置

[图面与交互说明](../design/atomssh/04-settings.html)

| 关联需求 | 已有实现 | 缺失行为 | 源码或审计证据 |
| --- | --- | --- | --- |
| [分组导航与设置表单](../product/features.md#设置与窗口行为) | 有设置的读取与保存用例。Host 启动时检查数据目录与设置读取结果。 | **部分实现**。缺少分组导航与表单滚动联动、编辑结果反馈及高风险操作确认。从命令面板定位并高亮设置项属首版待定。 | [设置用例](../../src/AtomSSH.Application/Settings/SettingsAppService.cs) · [Host 启动检查](../../src/AtomSSH.Desktop/Composition/AtomSSHDesktopModule.cs) |
| [外观与模块默认值](../product/features.md#设置项的生效与保存) | 全局设置只含主题名称、默认编码与日志目录。调度器的并发上限固定。 | **部分实现**。缺少系统主题跟随与运行时切换。首版待定的强调色、应用字体、编辑器偏好、传输并发与默认冲突策略、钥匙串超时、已知主机策略等需要对应字段和生效路径。 | [设置模型](../../src/AtomSSH.Core/Settings/ApplicationSettings.cs) · [传输调度器](../../src/AtomSSH.Transfer/Scheduling/SftpTransferTaskScheduler.cs) |
| [语言、自启与托盘](../product/features.md#设置与窗口行为) | 当前入口运行 Host 启停。 | **未实现**。语言切换、开机自启、托盘入口、恢复窗口与关窗保活属于待定项。应用退出时统一协调会话、转发和传输收尾的生产路径也缺失。 | [Desktop 入口](../../src/AtomSSH.Desktop/Program.cs) · [窗口及设置审计](city-audit/desktop.md#托盘保活与设置生效) · [应用退出审计](city-audit/desktop.md#窗口确认与应用退出) |
| [启动和配置错误](../product/features.md#12-设置与诊断) | Host 能为坏配置返回脱敏摘要。部分仓储错误详情包含完整路径，Application 有直接转交仓储结果的路径。 | **部分实现**。错误界面和日志入口，以及面向用户的配置诊断信息与内部日志字段的脱敏边界。 | [配置仓储](../../src/AtomSSH.Infrastructure/Storage/JsonFileStore.cs) · [配置错误审计](city-audit/infrastructure.md#配置错误的诊断脱敏) |
| [新终端的有效默认值](../product/features.md#设置项的生效与保存) | 已有全局默认编码及档案上保存的终端设置。建连时只读取档案的初始尺寸，并固定 PTY 类型为 `xterm-256color`。 | **部分实现**。需实现逐项按档案显式覆盖值、全局值、内置默认值取值及查询来源。创建通道时固定配置，渲染、回看、键入与片段发送使用该通道的有效设置，编辑器编码单独处理。 | [Core 第 22 项](../modules/core/responsibilities.md#22-设置的生效时机与终端默认值) · [终端档案](../../src/AtomSSH.Core/Terminal/TerminalModels.cs) · [创建终端](../../src/AtomSSH.Session/Connections/SshNetSessionRuntime.cs) · [片段编码](../../src/AtomSSH.Application/CommandSnippets/CommandSnippetAppService.cs) |
| [设置读取、保存与导入的一致校验](../product/features.md#设置项的生效与保存) | `SettingsAppService.SaveAsync` 检查主题非空与编码可用；`GetAsync` 直接读仓储。配置包导入直接写设置仓储。 | **部分实现**。语法正确但含无效编码的设置可能经导入写入，后续启动也只检查读取是否成功。需要对读、改、导入采用共同的有效性规则，并区分字段错误、损坏、缺省值。 | [编辑校验](../../src/AtomSSH.Application/Settings/SettingsAppService.cs) · [导入写入](../../src/AtomSSH.Infrastructure/ImportExport/LocalImportExportService.cs) · [启动检查](../../src/AtomSSH.Desktop/Composition/AtomSSHDesktopModule.cs) |
| [即改即存与快速连续编辑](../product/features.md#设置项的生效与保存) | 仓储按整个设置对象写入，写入完成后返回结果。 | **部分实现**。待定的即改即存缺少以设置项为单位的编辑与提交次序。快速修改多个控件时需合并到正确的最新版本，避免旧的全量表单覆盖较新的值。保存失败还需保留实际已提交的值和重试入口。 | [设置保存用例](../../src/AtomSSH.Application/Settings/SettingsAppService.cs) · [整份设置写入](../../src/AtomSSH.Infrastructure/Configuration/JsonApplicationSettingsRepository.cs) |
| [缺省配置与存量文件版本](../product/features.md#设置项的生效与保存) | `JsonFileStore` 写入固定 SchemaVersion。读取包裹对象只判断版本字段和数据字段是否存在。原样读取和包裹读取均把反序列化的空值回落到默认值。 | **部分实现**。已有文件中放入未支持的版本与可解析数据时，版本不会导致读取失败；内容为 JSON `null` 时也可能被当成默认设置。需要区分兼容的旧配置、缺失文件、未知版本和无效数据。 | [JsonFileStore 读写及版本处理](../../src/AtomSSH.Infrastructure/Storage/JsonFileStore.cs) · [设置的缺省值](../../src/AtomSSH.Infrastructure/Configuration/JsonApplicationSettingsRepository.cs) |
| [日志目录的实际生效](../product/features.md#设置项的生效与保存) | 设置可保存 `LogDirectory`，启动创建数据根目录下的默认日志目录。Host 读取设置用于启动检查，可提供启动诊断。 | **部分实现**。生产路径缺少应用日志对配置目录的使用与实际路径回报。单次保存成功仅表明设置写入，尚无法确认日志已改用所选目录或说明目录不可用的错误。 | [日志目录字段](../../src/AtomSSH.Core/Settings/ApplicationSettings.cs) · [默认目录创建](../../src/AtomSSH.Infrastructure/Configuration/AtomSshDataDirectory.cs) · [Host 初始化](../../src/AtomSSH.Desktop/Composition/AtomSSHDesktopModule.cs) |

## 05 监控

首版范围已确定为显式启用的 Linux 主机实时面板、近期趋势和本次运行的事件流。面板配置落盘，样本和事件留在内存。以下条目仍是工程实现缺口。[Core 第 25 项](../modules/core/responsibilities.md#25-linux-主机监控的采集授权与告警) · [图面与交互说明](../design/atomssh/05-monitor.html)

| 关联需求 | 已有实现 | 缺失行为 | 源码或审计证据 |
| --- | --- | --- | --- |
| [非交互 SSH 采集与调度](../product/features.md#面板采集和指标) | Network 有按需 TCP 诊断，Session 提供交互式终端 I/O。 | **未实现**。需按主机启用状态调度，复用合适连接或建立受控后台连接，通过独立非交互通道采集。需要指纹确认或凭据输入时等待用户处理。用户暂停与离线挂起需要独立状态，晚到结果仍归属原采样。 | [运行时端口](../../src/AtomSSH.Core/Ports/RuntimePorts.cs) · [终端会话运行时](../../src/AtomSSH.Session/Connections/SshNetSessionRuntime.cs) |
| [阈值判定及当前告警](../product/features.md#告警与事件) | 现有运行结果可返回连接错误，生产注册里没有监控阈值或告警服务。 | **未实现**。缺少主机和面板阈值、越限、严重级别、恢复及当前告警与历史事件的分别统计。持续越限只产生一次越限事件，恢复后再次越限才产生新告警。是否按持续时长触发及默认阈值待定。 | [Desktop 生产模块](../../src/AtomSSH.Desktop/Composition/AtomSSHDesktopModule.cs) · [监控与诊断审计](city-audit/desktop.md#监控与诊断范围) |
| [面板成员与汇总范围](../product/features.md#面板采集和指标) | 可列出主机档案，模型保存组名，诊断当前没有成功延迟值可供汇总。 | **未实现**。缺少面板与成员的持久化关系、按面板汇总有效样本和告警的读取能力，以及分组筛选和详情定位。平均值需要保留样本是否有效，当前也无从查询被删除档案关联的监控面板。 | [主机查询](../../src/AtomSSH.Application/Profiles/ProfileAppService.cs) · [业务仓储端口](../../src/AtomSSH.Core/Ports/Repositories.cs) · [TCP 诊断结果](../../src/AtomSSH.Network/Diagnostics/TcpNetworkDiagnosticsService.cs) |
| [采样新鲜度、趋势与磁盘明细](../product/features.md#面板采集和指标) | TCP 诊断只返回路径和错误，终端可读取字节流。 | **未实现**。缺少 CPU 相邻样本计算、短期采样窗口、内存和磁盘挂载点指标、有效数据时间及不可采集原因。离线卡片无法展示最后成功采样而保持「离线」状态，在线状态也无法反映 SSH 或采集失败。 | [TCP 诊断](../../src/AtomSSH.Network/Diagnostics/TcpNetworkDiagnosticsService.cs) · [采集能力边界](city-audit/desktop.md#监控与诊断范围) |
| [跨页事件的来源与时间查询](../product/features.md#告警与事件) | 连接及诊断返回各自调用的错误，SSH 会话查询只包含当前已登记实例。 | **未实现**。缺少统一的事件身份、发生时间、主机和来源。工作台及代理失败、离线恢复和阈值变化暂不能汇入同一面板，不能按时间范围查询或从事件定位主机。 | [会话返回边界](../../src/AtomSSH.Application/Sessions/SessionAppService.cs) · [路径结果](../../src/AtomSSH.Core/Network/NetworkModels.cs) |

## 06 钥匙串

[图面与交互说明](../design/atomssh/06-keychain.html)

| 关联需求 | 已有实现 | 缺失行为 | 源码或审计证据 |
| --- | --- | --- | --- |
| [凭据摘要、录入和引用](../product/features.md#信任和钥匙串交互) | 底层能保存、删除和解析本地凭据，主机用 ID 引用。`ICredentialStore` 只有保存与删除操作。 | **部分实现**。Application 缺少凭据列表、可搜索的安全摘要、重命名及与主机引用数量联查。还缺录入流程与删除时的引用确认。解析登录材料的入口无法承接摘要查询。 | [凭据端口](../../src/AtomSSH.Core/Ports/Repositories.cs) · [管理入口审计](city-audit/application.md#钥匙串管理入口) |
| [本地保险库与锁定](../product/features.md#凭据可用性与主机身份) | Windows DPAPI 加密材料，元数据和密文分开保存。删除先去掉元数据，解析只读密文；第二步失败后，原引用仍可能解析到材料。 | **部分实现**。保存和删除需要可确认的提交及失败恢复。首版待定的单文件主密码保险库缺少未初始化、已锁定、已解锁等状态，以及按状态控制新材料解析、空态引导、更改密码和重置。非 Windows 安全存储另待适配。 | [保存、删除及解析顺序](../../src/AtomSSH.Infrastructure/Credentials/LocalCredentialStore.cs) · [保险库审计](city-audit/infrastructure.md#钥匙串保险库的产品边界) · [跨平台存储](city-audit/infrastructure.md#跨平台安全存储) |
| [本地加密凭据迁移](../product/features.md#导入前预览与结果归属) | 自有配置包处理普通配置，保留部分资产引用。 | **未实现**。延后范围内 OpenSSH／PuTTY 凭据材料的解析与转换、`.atomvault` 用原主密码解锁与预检、确认冲突及引用再绑定。外部主机档案的格式支持见 [主机库](#02-主机库)。 | [现有配置包实现](../../src/AtomSSH.Infrastructure/ImportExport/LocalImportExportService.cs) · [保险库审计](city-audit/infrastructure.md#钥匙串保险库的产品边界) |
| [凭据及诊断脱敏](../product/features.md#5-凭据与安全) | 有加密存储和错误脱敏器。默认对象格式化仍可包含凭据内容。 | **部分实现**。为材料及 lease 提供安全摘要并覆盖封装结果的格式化。 | [格式化审计](city-audit/core.md#凭据对象的诊断格式化) |
| [私钥录入校验和安全摘要字段](../product/features.md#凭据可用性与主机身份) | 凭据元数据只有引用、类别和名称。仓储检查类别匹配后加密写入，私钥解析发生在建立认证方式时。 | **部分实现**。粘贴或导入时缺少私钥材料的有效性校验，目前无效内容可保存，到认证时才收到解析错误。摘要中展示公钥算法、SHA256 指纹、添加时间与来源属首版待定。 | [凭据元数据合同](../../src/AtomSSH.Core/Credentials/Credentials.cs) · [凭据写入](../../src/AtomSSH.Infrastructure/Credentials/LocalCredentialStore.cs) · [建立私钥认证方式](../../src/AtomSSH.Session/Connections/SshNetConnectionInfoFactory.cs) |
| [私钥口令按次提供](../product/features.md#凭据可用性与主机身份) | `PrivateKeyWithPassphrase` 要求解析出的材料已有非空口令，私钥材料的口令随保存写入加密载荷。 | **部分实现**。本地就绪检查须能识别「连接时需输入私钥口令」。连接中获取、取消、重输口令，以及区分仅本次使用和显式保存的完整交互属首版待定。 | [私钥认证兼容校验](../../src/AtomSSH.Session/Connections/SshNetConnectionInfoFactory.cs) · [私钥材料](../../src/AtomSSH.Core/Credentials/Credentials.cs) · [密文载荷](../../src/AtomSSH.Infrastructure/Credentials/LocalCredentialStore.cs) |
| [基于本次尝试的 Host Key 确认与清理](../product/features.md#凭据可用性与主机身份) | 验证器按主机和端口读取信任记录。未知或变更返回错误，指纹差异写入错误详情。信任仓储提供查找和保存。 | **部分实现**。缺少可交给确认用例的本次尝试、节点和结构化指纹，以及确认后保存并重试的路径。仓储端口也缺少列举、筛选和清理记录的操作。需要在后续重试和档案展示中反映真实信任状态。 | [Host Key 验证](../../src/AtomSSH.Session/HostKeys/SshNetHostKeyVerifier.cs) · [信任端口](../../src/AtomSSH.Core/Ports/Repositories.cs) · [用例审计](city-audit/application.md#host-key-信任) |
| [并行连接与信任更新的一致性](../product/features.md#凭据可用性与主机身份) | 单例验证器在 `PrepareAsync` 以主机和端口为键保存待用记录，`Verify` 读取同一共享项。信任仓储保存时按端点替换已有项。 | **部分实现**。同一端点的并行尝试会使用同一个准备项，另一次准备可改写前一次所读取的记录。持久化也缺少按确认时最新指纹或记录变化校验的更新合同。需要隔离连接尝试，并在信任记录已经变化时重新确认。 | [共享的信任准备项](../../src/AtomSSH.Session/HostKeys/SshNetHostKeyVerifier.cs) · [生产验证器注册](../../src/AtomSSH.Session/DependencyInjection/SessionServiceCollectionExtensions.cs) · [已知主机写入](../../src/AtomSSH.Infrastructure/HostKeys/JsonHostKeyTrustStore.cs) |

## 07 代理

[图面与交互说明](../design/atomssh/07-proxy.html)

| 关联需求 | 已有实现 | 缺失行为 | 源码或审计证据 |
| --- | --- | --- | --- |
| [前置代理资产及引用](../product/features.md#路径诊断与前置代理) | 主机档案支持 SSH 跳板和凭据引用，现有路径模型表达目标及跳板。 | **未实现 · 首版待定**。代理条目的模型、仓储、管理用例、主机代理引用、代理凭据及删除保护。 | [主机模型](../../src/AtomSSH.Core/Profiles/SshProfile.cs) · [前置代理审计](city-audit/network.md#前置代理与跳板路径组合) |
| [前置代理与实际连接](../product/features.md#路径诊断与前置代理) | 连接器按直连或 SSH 跳板路径建连，可以消费显式传入的多跳路径。 | **部分实现**。既有路径的实际执行和分阶段诊断仍有缺口。前置代理位于首个 SSH 节点前时的协议握手、认证及对应错误归属以该功能纳入首版为前提，支持的协议范围待定。 | [路径模型](../../src/AtomSSH.Core/Network/NetworkModels.cs) · [生产连接器](../../src/AtomSSH.Session/Connections/SshNetClientConnector.cs) |
| [代理草稿测试与结果归属](../product/features.md#路由规划与诊断口径) | `INetworkDiagnosticsService` 只接受 `ConnectionRoute`，生产实现对 SSH 节点做 TCP 探测。 | **未实现 · 首版待定**。缺少针对未保存表单的协议握手与认证探测、失败类型及测量结果。也没有保存后列表状态与实际配置版本的绑定，改地址或凭据后无法判断旧测试是否仍有效。 | [诊断端口](../../src/AtomSSH.Core/Ports/RuntimePorts.cs) · [生产 TCP 诊断](../../src/AtomSSH.Network/Diagnostics/TcpNetworkDiagnosticsService.cs) |
| [多级跳板与路径候选](../product/features.md#路由规划与诊断口径) | 显式档案路径只取一个跳板，保存检查直接自引用。从清单规划时每个空间取首个候选跳板，多个匹配空间会返回歧义错误。 | **部分实现**。缺少沿档案引用形成完整的多级路径、校验缺失或循环，以及空间内多候选时让用户明确选路。现有规划无法向预览说明被忽略的后续跳板或同空间备选项。 | [创建单跳和清单回退](../../src/AtomSSH.Network/Routes/ConnectionRoutePlanner.cs) · [档案跳板校验](../../src/AtomSSH.Application/Profiles/ProfileAppService.cs) |
| [路径阶段、未验证节点及取消](../product/features.md#路由规划与诊断口径) | TCP 诊断从本机探测各跳板。对跳板路径不探测目标；调用方取消也会落入通用异常分支。 | **部分实现**。现有结构既不标出后续阶段未知，也不能报告经上一跳验证目标的结果。取消会被误作不可达错误。需要独立的逐段验证状态、失败归属和取消结果。工作台会话的实际路径见 [终端工作台](#01-终端工作台)。 | [DiagnoseAsync 与取消分支](../../src/AtomSSH.Network/Diagnostics/TcpNetworkDiagnosticsService.cs) · [诊断覆盖审计](city-audit/network.md#诊断覆盖和取消) |
| [预览、执行和重试的选路一致性](../product/features.md#路由规划与诊断口径) | 规划请求可接受优选跳板和网络空间 ID。Application 的网络清单规划、会话创建、SFTP、传输重试与转发入口构造请求时只传档案。 | **部分实现**。当规划器提示指定空间或跳板时，这些入口无法传入对应选择。缺少让已确认的选择贯穿预览、建立连接、文件传输和重试的业务合同。 | [路径选择模型](../../src/AtomSSH.Core/Network/NetworkModels.cs) · [网络清单规划入口](../../src/AtomSSH.Application/Network/NetworkInventoryAppService.cs) · [终端连接入口](../../src/AtomSSH.Application/Sessions/SessionAppService.cs) · [传输重试](../../src/AtomSSH.Application/Transfers/TransferAppService.cs) |

## 08 端口转发

[图面与交互说明](../design/atomssh/08-portforward.html)

| 关联需求 | 已有实现 | 缺失行为 | 源码或审计证据 |
| --- | --- | --- | --- |
| [规则管理、启停与页面操作](../product/features.md#规则与会话生命周期) | 支持规则读写、删除和单项启停。本地、远程及动态 SOCKS 根据规则经独立 SSH 连接运行。 | **部分实现**。缺少规则管理页的新建、搜索、类型筛选和逐条启停。分步向导、一次保存并启动及工作台卡片上的启停属首版待定，全部启停延后。 | [转发用例](../../src/AtomSSH.Application/PortForwarding/PortForwardAppService.cs) · [转发运行时](../../src/AtomSSH.Session/PortForwarding/SshNetPortForwardRuntime.cs) |
| [随会话与常驻规则](../product/features.md#转发端点与运行结果) | 转发规则只存档案 ID，单项实例使用独立 SSH 客户端并可释放。 | **部分实现**。缺少随会话规则与实际连接的绑定、断线后停止、原会话重连后只恢复仍应启用的规则，以及常驻专用连接与退出收尾。应用启动后自动启用常驻规则属首版待定。 | [转发模型](../../src/AtomSSH.Core/PortForwarding/PortForwardModels.cs) · [随会话转发审计](city-audit/session.md#随会话与常驻转发) · [整应用退出](city-audit/session.md#整应用退出) |
| [按规则查询失败与停止状态](../product/features.md#转发端点与运行结果) | 启动成功后才登记实例；端口占用等失败只从本次调用返回。停止时移除实例，`ListAsync` 只枚举仍登记的实例。 | **部分实现**。虽然状态合同含 `Failed` 和 `LastError`，刷新列表仍无法查到失败规则及原因。缺少按规则合并已保存配置、最新启动结果和运行实例的读取能力，工作台与状态栏也无法从同源数据获得活跃和错误数。 | [启动、停止与实例列表](../../src/AtomSSH.Session/PortForwarding/SshNetPortForwardRuntime.cs) · [状态合同](../../src/AtomSSH.Core/PortForwarding/PortForwardModels.cs) |
| [监听端点与保存并启动结果](../product/features.md#转发端点与运行结果) | 保存时校验端点参数与 SSH 档案是否存在。实际绑定在运行时执行。动态类型允许传入最终被忽略的远端参数。 | **部分实现**。缺少按类型说明实际监听端、分别回报保存与启动结果及展示真实绑定失败原因。保存前探测本机端口属首版待定。远程监听以服务端实际绑定为准。 | [ValidateProfile 与保存](../../src/AtomSSH.Application/PortForwarding/PortForwardAppService.cs) · [按类型创建监听](../../src/AtomSSH.Session/PortForwarding/SshNetPortForwardRuntime.cs) |
| [重复启停与有效规则](../product/features.md#转发端点与运行结果) | 启动接收调用方给定的整条规则，每次成功生成新的实例 ID。删除先查询活动实例，再删除配置。 | **部分实现**。缺少按规则 ID 确定有效配置和启停归属的边界。重复点击或从两处同时启动直接进入建连与绑定；另有新实例时，删除检查与删除之间的状态可能变化。需确保重复操作得到一致结果。 | [启动与删除用例](../../src/AtomSSH.Application/PortForwarding/PortForwardAppService.cs) · [实例登记](../../src/AtomSSH.Session/PortForwarding/SshNetPortForwardRuntime.cs) |
| [停止失败后的状态和资源归属](../product/features.md#转发端点与运行结果) | `StopAsync` 先按 ID 移除实例，再按顺序停止监听、释放监听和释放连接。遇到异常会返回错误。 | **部分实现**。如果停止监听抛错，后两步会跳过；实例已不在列表，再次以相同 ID 停止直接返回成功。缺少清理未完成时仍可查的规则状态和可继续释放的资源归属。 | [StopAsync 和 RuntimePortForwardInstance.Dispose](../../src/AtomSSH.Session/PortForwarding/SshNetPortForwardRuntime.cs) · [连接及关联资源释放](../../src/AtomSSH.Session/Connections/SshNetClientConnection.cs) |

## 真实服务器与框架依赖

- **既有运行时的手工验收**。SFTP、真实转发启停及跳板机连接内网目标仍按既有记录补测。真实桌面交互需在接线后单独验收。 [既有验收记录](acceptance-log.md)
- **此前代码审计的自动化基线**。当时在工作区执行 `dotnet test .\AtomSSH.slnx --no-restore --verbosity minimal`，70 项全部通过。Desktop 测试覆盖生产注册、启动、失败回滚和可执行入口。上述失败分支的审计依据各行所引源码。远端权限、容量、代理握手和各平台窗口仍须按实际环境验收。 [Desktop Host 测试](../../tests/AtomSSH.Desktop.Tests/DesktopHostTests.cs) · [既有验收记录](acceptance-log.md)
- **构建依赖告警**。本轮从现有还原结果构建时，NuGet 对 `SSH.NET` 2025.1.0 报出两条 `NU1903` 高严重性告警，编号为 `GHSA-mggc-4xg6-vcxf` 和 `GHSA-q939-rpr3-3284`。 [Session 包引用](../../src/AtomSSH.Session/AtomSSH.Session.csproj)
- **共享状态**。固定 revision 的 City State 读取接口缺少写入和释放隔离。Application 和 Transfer 共用一项框架缺口。建议修复后接入投影，处置方式待整体评审。[State 写入隔离主记录](city-audit/application.md#city-state-写入隔离)
- **目标平台**。Linux 和 macOS 若纳入发布范围，需分别取得凭据存储及真实窗口验收证据。相应框架能力边界见 [Desktop 平台审计](city-audit/desktop.md#跨平台验收)。

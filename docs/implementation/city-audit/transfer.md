# AtomSSH.Transfer × AtomUI.City 审计

> **工程建议，待整体评审。** 建议通过 Host 协调退出，通过 EventBus 通知已提交的队列变化。队列投影使用现有 State 公开 API。 [工程职责](../../modules/transfer/responsibilities.md) · [七模块主矩阵](../city-migration-matrix.md#7-主矩阵)
>
> 审计基线：AtomUI.City `7f273ea9b9c2f022b9d4116b1af163641fe0dd9e`。

Transfer 拥有调度、任务状态与终态，Application 请求 Network 规划所需远端路径，并生成执行计划。建议由 Desktop 将 City Host 的停止信号交给 Application 协调退出，Transfer 停止受理并等待任务收尾，队列和进度通过 City State 分发只读快照。仓储提供持久化事实，ViewModel 通过 Application 消费查询和订阅。 [传输运行时设计](../../modules/transfer/runtime.md) · [任务与状态](../../modules/transfer/tasks-and-state.md)

## 入队、取消与退出

Application 保存任务描述，Transfer 持久记录初态后即返回受理结果。每次执行拥有独立取消源。确认退出后 City Host 经 Application 请求 Transfer 停止受理，等待在途任务停止并收尾。 [提交用例](../../../src/AtomSSH.Application/Transfers/TransferAppService.cs) · [调度器](../../../src/AtomSSH.Transfer/Scheduling/SftpTransferTaskScheduler.cs) · [应用退出合同](../../architecture/lifecycle.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 任务被接受入队后即返回任务 ID。分别报告运行中和排队的任务数。用户等待或撤销关窗确认时继续调度，选择“确认退出”后停止受理新任务，等待 worker 收尾并保存队列状态。等待中与执行中的任务均支持逐项取消。确认未交付的未完成任务记为 `Interrupted`，提交结果未知时核实目标，已交付而记录失败时修复历史。Host 停止等待被取消时，由业务收尾路径继续等待实际 I/O 并保存结果，同一任务只收尾一次。验收覆盖取消和完成竞态、退出后的任务可解释性、由 Application 重试时重新规划路径。 | |

## 队列与进度投影

Transfer 发出已提交的脱敏快照，页面进入或重新订阅时先读取完整队列。现有实现主要在开始及终态写进度。City `Observe` 可承载投影订阅，延迟通知队列达到容量时会丢弃最旧通知并诊断。队列发布和订阅使用现有公开 API。City 缺陷在 [Application 主记录](application.md#city-state-写入隔离)独立跟踪。 [调度器](../../../src/AtomSSH.Transfer/Scheduling/SftpTransferTaskScheduler.cs) · [传输快照模型](../../../src/AtomSSH.Core/Transfers/TransferModels.cs) · [City State 观察合同](../../../external/AtomUI.City/docs/modules/state/api-contracts.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 明确进度发布时机，保护业务事实与展示投影的一致性。展示使用完整投影或能在出现版本缺口时重新同步的变更。验收覆盖等待中任务可见、执行中的更新、订阅落后、关页释放及重进页面恢复。 | |
| 有总大小和足够的近期传输速率时提供剩余时间估算。验收启动初期显示“估算中”，暂停、中断显示实际状态，字节写完且目标提交中显示“正在提交”，最终交付后再报告成功。[任务进度与结果](../../product/features.md#任务归属结果和历史) | |

## 重试资格与终态提交

重试目前接收调用方传入的任务对象，检查路径后重新规划，未查询最新持久化状态来判定重试资格。取消和 worker 的执行分支都写入任务状态，取消分支还会把进度记为零。City State 可以展示最终事实，Transfer 依据实际执行与交付结果确认唯一终态，Infrastructure 持久化，Application 查询最新状态并按资格编排重试。 [重试用例](../../../src/AtomSSH.Application/Transfers/TransferAppService.cs) · [取消与终态写入](../../../src/AtomSSH.Transfer/Scheduling/SftpTransferTaskScheduler.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 按最新状态和交付结果判断能否重试，重新规划本次执行。Transfer 统一收尾。已发出取消请求的任务须等实际读写结束后确定终态。验收覆盖旧快照、重复重试、取消与成功竞态及已传字节数。 | |

## 目标文件提交与失败恢复

所有目标先写入同目录的独占临时文件，下载由本机移动文件完成交付，上传和远端复制由 Session 请求服务器改名。覆盖既有远端文件须由服务器支持安全替换。Transfer 保存交付字节数与最终路径，远端提交应答不明时标为待核实并阻止直接重试。 [SFTP 读写实现](../../../src/AtomSSH.Session/Sftp/SshNetSftpFileTransfer.cs) · [远端复制执行](../../../src/AtomSSH.Transfer/Scheduling/SftpTransferTaskScheduler.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 落实已确认的目标提交、旧文件保护、冲突竞争和未提交临时文件清理规则。验收覆盖覆盖中途断线、取消、远端复制的目标失败，以及队列成功状态与实际文件提交一致。 | |
| 上传、下载和远端复制默认使用自动改名，保留目标原文件，并回报新文件的实际路径。全局可选自动改名、覆盖或遇同名时报错。提交时固定本次选定的策略，重试继续使用该策略。验收更改全局默认值后，新任务采用新值，已提交任务及其重试仍使用原值。[冲突策略模型](../../../src/AtomSSH.Core/Transfers/TransferModels.cs) · [产品设置范围](../../product/features.md#设置项的生效与保存) | |

## 全局传输并发上限

首版已确认提供可配置的全局并发上限，默认 4 项。所有会话的上传、下载和远端到远端复制共用名额，一次远端复制的源端读取和目标端写入合计占一个名额。设置可调整上限。Desktop 通过 Application 保存设置，Transfer 按保存成功的上限调度等待任务。[产品设置范围](../../product/features.md#设置项的生效与保存) · [现有调度器](../../../src/AtomSSH.Transfer/Scheduling/SftpTransferTaskScheduler.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 验收跨会话的混合队列。已有 4 项运行时将上限降到 2，全部在途任务继续，剩余 1 项运行时才可补入 1 项。已有 2 项运行时将上限升到 4，立即从可运行的等待任务中补入最多 2 项。 | |

## 暂停、重连与续传范围

首版支持暂停或恢复单个任务，也支持对跨会话的全局队列执行“全部暂停”和“全部恢复”。两种操作均覆盖排队和执行中的上传、下载及远端复制。本轮暂缓讨论拖动调整排队顺序。断线后的按字节续传和复杂并发调度延后。[传输中心交互说明](../../design/atomssh/03-transfer-center.html) · [队列产品约定](../../product/features.md#队列和断线处理) · [传输运行时设计](../../modules/transfer/runtime.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| Transfer 暂停派发排队任务，并将暂停请求传到每个在途任务的实际读写。任务实际停止传输后才报告已暂停。验收跨主机的混合队列：2 项正在传输、3 项排队时点击“全部暂停”，排队项均未启动，两项在途任务暂停后已传字节保持稳定。暂停与完成同时发生时，已交付的任务保留完成结果。 | |
| 点击“全部恢复”后，原 SSH 连接和文件流仍有效的任务从原字节位置继续，原排队任务有并发名额时启动。验收同一队列中 A 暂停于 60%、B 在暂停期间断线、C 原先排队的情形。A 从 60% 继续，B 单独标为“已中断”并等待手动重试，C 按当前并发上限调度。 | |
| 验收先单独暂停 A，再点击“全部暂停”和“全部恢复”。A 与其他已暂停任务一起回到可调度队列。若并发名额已满，A 显示等待名额，有空位后按原进度继续。 | |
| 单项操作按任务 ID 生效。排队项可暂停，有空位时调度其余可运行任务。验收并发上限为 2，A、B 正在传输，C 正在排队。暂停 A，等其读写停下并让出名额后启动 C，B 持续传输。此时恢复 A，A 等待名额，取得名额且原 SSH 连接和文件流仍有效时从原进度继续。 | |
| 首版断线后由用户手动从头重试。需落实重试前的交付核实、路径重新规划及每次执行的进度与状态保存。[Core 职责清单第 17 项](../../modules/core/responsibilities.md#17-传输中断后的手动重试与交付核实) | |

## 2026-11-24 Windows 自动化验收

| AtomSSH 实际结果 | AtomUI.City 实际结果 |
| --- | --- |
| 上传、下载和本机中转进入后台队列。排队项可以独立取消，取消某一运行项后其余任务继续。暂停在途项等到分块读写停下，让出并发名额；恢复后使用原文件流和偏移。队列与删除预检优先读取同一份执行状态。[调度回归](../../../tests/AtomSSH.Transfer.Tests/TransferModuleTests.cs) | 队列状态成功写入后经 EventBus 唤醒窗口订阅，重新打开页面时从 Application 读取当前状态。[事件接线](../../../src/AtomSSH.Desktop/Transfers/TransferNotifications.cs) |
| 真实回环 SFTP 验证覆盖前取消保留旧文件、远端和本机同名自动改名，以及队列所报交付路径与内容相符。窗口测试验证了暂停队列中提交下载、关闭浏览标签、取消退出确认、全部恢复及下载完成。[回环文件验收](../../../tests/AtomSSH.Desktop.Tests/LoopbackSshTests.cs) · [窗口验收](../../../tests/AtomSSH.Desktop.Tests/HostLibraryWindowTests.cs) | 窗口使用 City Presentation 作用域管理队列订阅。退出确认撤销后窗口仍可接收队列事件。 |

跨主机中转的协议验收使用两个分别生成主机密钥的回环 SFTP 服务器。在 A 选择文件并提交到 B 的同名目标后，队列返回改名后的实际路径，从 B 下载该路径读到与 A 相同的内容。[双端回环测试](../../../tests/AtomSSH.Desktop.Tests/LoopbackSshTests.cs)

## City 能力逐项核对

[City 合同、源码与测试](../city-migration-matrix.md#逐模块核对依据)

| City 能力 | 矩阵结论 | 在本模块的适用范围 |
| --- | --- | --- |
| Core | 拟适 | 已注册调度器。建议将 Host 停止交给 Application 协调，再由 Transfer 拒绝新任务、等待在途 I/O 及独立的终态保存。 |
| State | 拟适 | 队列重开需取得现值和后续进度。采用只读投影时用 Observe 接续初始值和后续通知。直接查询方案在重新激活或遇到通知缺口时重新读取完整快照。可按任务 ID 查询持久化事实。 |
| EventBus | 拟适 | 任务接管、交付或中断后发布脱敏通知。订阅丢失、窗口退订和队列重建都可重新查询，通知不会推进任务。 |
| Data、Routing、Security | 拟否 | SFTP 使用 Session 的端口。路径由 Network 规划，认证材料由 Session 按次取得。City 请求的自动重试不具有目标提交核实能力。 |
| Mvvm、Presentation、Localization | 拟否 | 页面激活控制订阅。受理后的任务、取消、队列进度与历史独立于窗口和文字语言。 |
| PluginSystem、Build（含 Build.Tasks）、Generators、Testing、Cli、Templates | 拟否 | 调度器通过普通 DI 和可控的文件 I/O 替身验证。运行时没有动态 worker 插件、编译资源或脚手架需求。 |

### 队列中的并发取消与迟到终态

调度器按任务 ID 只允许一项在途执行。单项取消从排队等待传到该任务的实际读写，等待 worker 收尾后才返回。worker 统一写终态，保留已写字节与已确认的交付结果。桌面通知在持久化成功后发出。 [调度器](../../../src/AtomSSH.Transfer/Scheduling/SftpTransferTaskScheduler.cs) · [决议 12](../../modules/core/responsibilities.md#12-sftp-传输队列的任务受理与逐任务取消)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 受理后由队列拥有每次执行的取消源，贯穿等待、打开、读写和提交。排队取消不打开文件，运行中取消要等本项 I/O 停止。终态及已传字节只由收尾写入。A、B 并行取消 B，A 不受影响。 |  |

### 一次远端复制的双端进度与文件交付

LocalRelay 当前分别打开源读流与目标写流，CopyToAsync 后 FlushAsync，再据源长度记录完成。City.Data 的流进度不能说明远端文件是否已提交。 [远端复制执行](../../../src/AtomSSH.Transfer/Scheduling/SftpTransferTaskScheduler.cs) · [决议 13](../../modules/core/responsibilities.md#13-覆盖传输的旧文件保护与提交结果) · [决议 15](../../modules/core/responsibilities.md#15-远端到远端复制的本机流式中转)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 在同一任务、同一执行令牌下分块计实际字节，保留出错端和阶段。目标替换成功后确认交付。若替换时断线，先核实实际文件。写历史失败只补记。覆盖上传、下载也按各自目标提交结果收尾。 |  |

### 重启查询、重试和主机删除共用结果

任务描述含初始 Status，TransferProgress 另存状态，RetryAsync 当前回到 SubmitAsync。队列重建后仍由 Transfer 确定一次执行是否有资格重传。 [任务合同](../../../src/AtomSSH.Core/Transfers/TransferModels.cs) · [决议 14](../../modules/core/responsibilities.md#14-传输任务的当前状态与主机删除保护) · [决议 17](../../modules/core/responsibilities.md#17-传输中断后的手动重试与交付核实)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 按 ID 返回最新执行次数及结果，供队列、历史、删除预检和重试共用。连接恢复后等待手动重试。相同任务重复点击只产生一次执行。上一轮迟到的进度不能复活已完成任务。 |  |
| “清除已完成”按已确认成功交付的终态清理全局队列历史。验收混合状态的队列：清理后重新打开传输中心，成功记录已移除，其余记录（含失败、中断和取消）仍可查询，两端文件仍在。[产品历史清理范围](../../product/features.md#任务归属结果和历史) | |

## 冻结职责与场景记录

下表回查本模块在 Core 逐项决议中承担的职责。模块自身的分工与评审状态见页首的工程职责清单。

| 参与的 Core 决议 | 本模块的审计记录 |
| --- | --- |
| [决议 4](../../modules/core/responsibilities.md#4-删除主机档案时的引用检查)、[决议 14](../../modules/core/responsibilities.md#14-传输任务的当前状态与主机删除保护)、[决议 17](../../modules/core/responsibilities.md#17-传输中断后的手动重试与交付核实) | [阻塞引用与重试资格采用同一最新状态](#重启查询重试和主机删除共用结果) |
| [决议 12](../../modules/core/responsibilities.md#12-sftp-传输队列的任务受理与逐任务取消) | [逐任务、逐次执行取消](#队列中的并发取消与迟到终态) |
| [决议 13](../../modules/core/responsibilities.md#13-覆盖传输的旧文件保护与提交结果)、[决议 15](../../modules/core/responsibilities.md#15-远端到远端复制的本机流式中转) | [确认文件交付和单任务双端读写](#一次远端复制的双端进度与文件交付) |
| [决议 22](../../modules/core/responsibilities.md#22-设置的生效时机与终端默认值) | [重试保留提交时的冲突策略](#暂停重连与续传范围) |

## 2026-11-26 主机删除与引用

路由规划暂停期间，由第二个进程请求删除。上传显示上传任务标识，跨主机复制的源端、目标端分别显示同一任务标识及对应角色。取消后两个主机均可删除；查询不传递远端文件路径。[传输受理与独立进程回归](../../../tests/AtomSSH.Desktop.Tests/ReleaseWorkflowTests.cs)

主机删除预检按任务标识关联描述与最新进度，排队、运行、暂停和中断均可阻止删除。跨主机复制占用源和目标两端；已取消任务的历史在主机删除后保留。Application 负责在同一宿主接收传输到任务可查询期间保护档案。[传输受理](../../../src/AtomSSH.Application/Transfers/TransferAppService.cs) · [跨模块回归](../../../tests/AtomSSH.Desktop.Tests/ReleaseWorkflowTests.cs)

## 2026-11-24 首版实施与回归

新尝试先原子取得执行权，运行、排队和暂停状态记录持有者。启动恢复通过文件租约判断其他进程是否仍在执行。意外中断发生在目标提交阶段时，用户核对目标后可确认成功或允许重试。清除成功项仅改变可见性，实际交付路径仍可查询。

恢复回归覆盖在途所有者、孤立的排队项、提交阶段中断、核实后的重复操作以及重启后的历史过滤。[队列调度](../../../src/AtomSSH.Transfer/Scheduling/SftpTransferTaskScheduler.cs) · [恢复验证](../../../tests/AtomSSH.Desktop.Tests/ReleaseWorkflowTests.cs)

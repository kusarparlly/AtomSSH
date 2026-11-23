# AtomSSH.Transfer × AtomUI.City 审计

> **工程建议，待整体评审。** 建议通过 Host 协调退出，通过 EventBus 通知已提交的队列变化。State 投影的适用条件见写入隔离主记录。 [工程职责](../../modules/transfer/responsibilities.md) · [七模块主矩阵](../city-migration-matrix.md#7-主矩阵)
>
> 审计基线：AtomUI.City `7f273ea9b9c2f022b9d4116b1af163641fe0dd9e`。

Transfer 拥有调度、任务状态与终态，Application 请求 Network 规划所需远端路径，并生成执行计划。建议由 Desktop 将 City Host 的停止信号交给 Application 协调退出，Transfer 停止受理并等待任务收尾，队列和进度通过 City State 分发只读快照。仓储提供持久化事实，ViewModel 通过 Application 消费查询和订阅。 [传输运行时设计](../../modules/transfer/runtime.md) · [任务与状态](../../modules/transfer/tasks-and-state.md)

## 入队、取消与退出

Application 先保存任务描述再等待调度器，现有提交调用会等到执行返回。调度器支持单项取消，但当前运行时合同缺少整应用退出入口。 [提交用例](../../../src/AtomSSH.Application/Transfers/TransferAppService.cs) · [调度器](../../../src/AtomSSH.Transfer/Scheduling/SftpTransferTaskScheduler.cs) · [应用退出合同](../../architecture/lifecycle.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 任务被接受入队后即返回任务 ID。补齐等待中与执行中的取消、退出时停止接受新任务、等待 worker 释放资源及按交付结果收尾：确认未交付的未完成任务记为 `Interrupted`，提交结果未知时核实目标，已交付而记录失败时修复历史。Host 停止等待被取消时，由业务收尾路径继续等待实际 I/O 并保存结果，同一任务只收尾一次。验收覆盖取消和完成竞态、退出后的任务可解释性、由 Application 重试时重新规划路径。 | |

## 队列与进度投影

Transfer 发出已提交的脱敏快照，页面进入或重新订阅时先读取完整队列。现有实现主要在开始及终态写进度。City `Observe` 可承载投影订阅，延迟通知队列达到容量时会丢弃最旧通知并诊断。关联 `Transfer × CITY-STATE`，状态为 `阻`。固定 revision 的隔离缺口见 Application 主记录，修复后接入队列投影是待评审建议。 [调度器](../../../src/AtomSSH.Transfer/Scheduling/SftpTransferTaskScheduler.cs) · [传输快照模型](../../../src/AtomSSH.Core/Transfers/TransferModels.cs) · [City State 观察合同](../../../external/AtomUI.City/docs/modules/state/api-contracts.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 明确进度发布时机，保护业务事实与展示投影的一致性。展示使用完整投影或能在出现版本缺口时重新同步的变更。验收覆盖等待中任务可见、执行中的更新、订阅落后、关页释放及重进页面恢复。 | 共用 [City State 写入隔离主记录](application.md#city-state-写入隔离)。 |

## 重试资格与终态提交

重试目前接收调用方传入的任务对象，检查路径后重新规划，未查询最新持久化状态来判定重试资格。取消和 worker 的执行分支都写入任务状态，取消分支还会把进度记为零。City State 可以展示最终事实，Transfer 依据实际执行与交付结果确认唯一终态，Infrastructure 持久化，Application 查询最新状态并按资格编排重试。 [重试用例](../../../src/AtomSSH.Application/Transfers/TransferAppService.cs) · [取消与终态写入](../../../src/AtomSSH.Transfer/Scheduling/SftpTransferTaskScheduler.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 按最新状态和交付结果判断能否重试，重新规划本次执行。Transfer 统一收尾。已发出取消请求的任务须等实际读写结束后确定终态。验收覆盖旧快照、重复重试、取消与成功竞态及已传字节数。 | |

## 目标文件提交与失败恢复

下载直接打开最终本地路径，覆盖模式使用 `FileMode.Create`。上传和远端复制也直接打开最终远端路径写入。中途失败或取消时，当前路径缺少回滚或隔离部分文件的步骤。框架状态只负责展示结果。下载的提交点在本地目标。上传和远端复制由 Session 执行远端提交。Transfer 按各自目标的实际交付结果确定终态。 [SFTP 读写实现](../../../src/AtomSSH.Session/Sftp/SshNetSftpFileTransfer.cs) · [远端复制执行](../../../src/AtomSSH.Transfer/Scheduling/SftpTransferTaskScheduler.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 落实已确认的目标提交、旧文件保护、冲突竞争和未提交临时文件清理规则。验收覆盖覆盖中途断线、取消、远端复制的目标失败，以及队列成功状态与实际文件提交一致。 | |

## 暂停、重连与续传范围

传输中心采用断线后手动重试。暂停、拖动排序及可配置并发为首版待定方案。当前调度器采用固定并发上限，产品功能文档和运行时设计将断点续传与复杂并发延后。City Host 可触发运行时启停，暂停和续传需要明确的任务语义。 [传输中心交互说明](../../design/atomssh/03-transfer-center.html) · [产品范围](../../product/features.md) · [传输运行时设计](../../modules/transfer/runtime.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 首版断线后由用户手动从头重试。需落实重试前的交付核实、路径重新规划及每次执行的进度与状态保存。暂停、排序和并发配置的范围仍待定，按字节断点续传延后。[Core 职责清单第 17 项](../../modules/core/responsibilities.md#17-传输中断后的手动重试与交付核实) | |

## City 能力逐项核对

[City 合同、源码与测试](../city-migration-matrix.md#逐模块核对依据)

| City 能力 | 矩阵结论 | 在本模块的适用范围 |
| --- | --- | --- |
| Core | 拟适 | 已注册调度器。建议将 Host 停止交给 Application 协调，再由 Transfer 拒绝新任务、等待在途 I/O 及独立的终态保存。 |
| State | 阻 | 队列重开需取得现值和后续进度。采用只读投影时用 Observe 接续初始值和后续通知。直接查询方案在重新激活或遇到通知缺口时重新读取完整快照。共享只读投影跟踪 Application 的隔离主记录，当前可按任务 ID 查询持久化事实。 |
| EventBus | 拟适 | 任务接管、交付或中断后发布脱敏通知。订阅丢失、窗口退订和队列重建都可重新查询，通知不会推进任务。 |
| Data、Routing、Security | 拟否 | SFTP 使用 Session 的端口。路径由 Network 规划，认证材料由 Session 按次取得。City 请求的自动重试不具有目标提交核实能力。 |
| Mvvm、Presentation、Localization | 拟否 | 页面激活控制订阅。受理后的任务、取消、队列进度与历史独立于窗口和文字语言。 |
| PluginSystem、Build（含 Build.Tasks）、Generators、Testing、Cli、Templates | 拟否 | 调度器通过普通 DI 和可控的文件 I/O 替身验证。运行时没有动态 worker 插件、编译资源或脚手架需求。 |

### 队列中的并发取消与迟到终态

调度器以任务 ID 拒绝并行登记，等待执行名额时使用关联令牌。当前 CancelAsync 自行写零字节的 Cancelled，执行路径也可写终态。SFTP 适配器以失败结果返回取消时，调度器的失败分支又可能写 Failed。State 的发布顺序只能跟随已提交的结果。 [调度器](../../../src/AtomSSH.Transfer/Scheduling/SftpTransferTaskScheduler.cs) · [决议 12](../../modules/core/responsibilities.md#12-sftp-传输队列的任务受理与逐任务取消)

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

## 冻结职责与场景记录

下表回查本模块在 Core 逐项决议中承担的职责。模块自身的分工与评审状态见页首的工程职责清单。

| 参与的 Core 决议 | 本模块的审计记录 |
| --- | --- |
| [决议 4](../../modules/core/responsibilities.md#4-删除主机档案时的引用检查)、[决议 14](../../modules/core/responsibilities.md#14-传输任务的当前状态与主机删除保护)、[决议 17](../../modules/core/responsibilities.md#17-传输中断后的手动重试与交付核实) | [阻塞引用与重试资格采用同一最新状态](#重启查询重试和主机删除共用结果) |
| [决议 12](../../modules/core/responsibilities.md#12-sftp-传输队列的任务受理与逐任务取消) | [逐任务、逐次执行取消](#队列中的并发取消与迟到终态) |
| [决议 13](../../modules/core/responsibilities.md#13-覆盖传输的旧文件保护与提交结果)、[决议 15](../../modules/core/responsibilities.md#15-远端到远端复制的本机流式中转) | [确认文件交付和单任务双端读写](#一次远端复制的双端进度与文件交付) |
| [决议 22](../../modules/core/responsibilities.md#22-设置的生效时机与终端默认值) | [重试保留提交时的冲突策略](#暂停重连与续传范围) |

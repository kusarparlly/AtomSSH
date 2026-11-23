# AtomSSH.Transfer 任务与状态

> 文档状态：阶段性冻结
>
> 冻结时间：2026-06-16
>
> 冻结范围：当前文档定义的传输任务和状态语义
>
> 变更规则：调整传输状态机时必须同步更新本文档。

## 1. 任务描述

第一版传输任务分为两类描述：

- `SftpTransferTask`：本机与远端之间的上传 / 下载任务。
- `RemoteCopyTask`：两台远端机器之间的复制任务。

`SftpTransferTask` 保存：

- task ID
- profile ID
- 方向：upload / download
- local path
- remote path
- overwrite policy
- created time

`RemoteCopyTask` 保存：

- task ID
- source profile ID
- target profile ID
- remote source path
- remote target path
- remote copy mode
- overwrite policy
- created time

任务不能保存 SSH client、SFTP client、凭据明文或完整 profile 快照。

持久化任务描述只保存 profile ID 和路径等业务意图，不保存运行时连接对象。执行任务时必须由 Application 先完成路径规划，并提交运行时执行计划：

- 上传执行计划包含远端目标档案的 `ConnectionRoute`，下载执行计划包含远端源档案的 `ConnectionRoute`。本机路径随任务固定。
- 远端复制执行计划包含 source profile 和 target profile 各自的 `ConnectionRoute`。
- 执行计划可在提交或用户手动重试时重新生成。恢复应用后先查询任务及交付结果。
- Transfer worker 只消费执行计划，不调用 `IConnectionRoutePlanner`，不读取 network inventory。

## 2. 远端到远端传输

第一版采用 `LocalRelay`。Transfer 通过有界内存缓冲从源端分块读取并写向目标端，本机无需保存完整文件。两端共用一个任务 ID 和一次执行的取消令牌，队列展示一份进度和最终结果。目标端先写本任务的临时文件，提交到最终路径后才报告完成。读写失败时指出源端或目标端及失败阶段。[Core 职责清单第 15 项](../core/responsibilities.md#15-远端到远端复制的本机流式中转)

`RemoteCommand`、`scp` 和 `rsync` 编排只作为模型预留和后续增强。任务必须记录模式，不能由 worker 隐式猜测。

## 3. 状态

Transfer 按任务 ID 统一维护当前执行状态，由 Infrastructure 持久化。队列、历史、重试判断和主机删除预检共用这一状态。旧任务描述若带有初始状态，已保存的后续执行状态优先。[Core 职责清单第 14 项](../core/responsibilities.md#14-传输任务的当前状态与主机删除保护)

第一版状态：

- Pending
- Running
- Succeeded
- Failed
- Cancelled
- Interrupted

`Interrupted` 用于因退出或断线而停止、已确定未交付的任务。提交结果未知时先核实目标，已交付但终态未保存时修复历史。Transfer 确认每次执行的最终结果，Infrastructure 按任务 ID 保存，Application 查询最新状态决定重试资格。

## 4. 队列和历史

队列和历史都通过不可变快照查询。UI 不直接访问 Transfer 内部队列。

## 5. 首版手动重试

传输失败或中断后，确认文件尚未交付时，由用户在原任务行点击「重试」。连接恢复后等待用户操作。沿用原任务 ID、源、目标及冲突策略，由 Application 按当前有效配置重新规划路径。Transfer 为本次执行分配独立的执行次数和取消源，从 0 字节开始传输，仅接受属于当前执行的进度和结果。重复点击只受理一次。[Core 职责清单第 17 项](../core/responsibilities.md#17-传输中断后的手动重试与交付核实)

若目标文件已提交而历史写入失败，只修复记录。若在最终替换期间断线，队列显示「提交结果待核实」，核实目标文件后再补记完成或开放重试。覆盖传输仍按目标提交规则保护旧文件。

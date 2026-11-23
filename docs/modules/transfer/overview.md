# AtomSSH.Transfer 模块设计

> 文档状态：阶段性冻结
>
> 冻结时间：2026-06-16
>
> 冻结范围：当前文档定义的 Transfer 模块边界、目录规划和实现约束
>
> 变更规则：实现阶段不得随意修改本文件；如需调整 Transfer 边界，必须同步更新 architecture 和 modules 文档。

## 1. 模块定位

`AtomSSH.Transfer` 管理 SFTP 上传下载任务生命周期，包括任务队列、执行 worker、进度、取消、失败、重试和历史。它还负责远端到远端文件传递任务的执行编排。

Transfer 不负责 UI 展示，不负责保存 profile，也不持有长期 SSH client。

## 2. 边界规则

Transfer 允许包含：

- 传输任务调度器。
- Worker 和执行批次。
- 进度聚合。
- 状态更新。
- 失败、取消、重试策略。
- 远端到远端传输执行模式；第一版只实现本机中转 `LocalRelay`。

Transfer 禁止包含：

- Avalonia、AtomUI、ViewModel。
- Application 用例服务。
- 具体 UI 列表状态。
- 凭据明文。
- 把 SFTP client 持久化到任务对象。

## 3. 推荐目录

```text
src/AtomSSH.Transfer/
  Queue/
  Workers/
  Scheduling/
  Progress/
  Policies/
  DependencyInjection/
```

## 4. 设计约束

- Transfer 只依赖 Core。
- Transfer 通过 Core 定义、Session 实现的可取消 SFTP I/O 端口执行任务，连接、通道与认证资源由 Session 管理。
- 路径由 Application 在提交或受理手动重试前规划，并随执行计划传入 Transfer。应用重启时先读回任务状态并核实交付情况。
- 远端到远端任务必须保存源档案 ID、目标档案 ID、源路径、目标路径和传递模式。
- 本机中转使用有界内存缓冲区流式读写单个源文件。为安全提交可在目标目录使用临时文件，失败或取消时清理。
- `RemoteCommand`、`scp` 和 `rsync` 编排只允许作为模型预留，不得在第一版 Transfer Runtime 中实现执行路径。
- Transfer 只能消费已经规划好的 `ConnectionRoute` 描述，不能依赖 `AtomSSH.Network` 项目，不能把路径规划作为 worker 的隐式副作用。
- UI 只能通过 Application 查询传输快照。
- 退出时按实际交付收尾。确认未交付的未完成任务记为 `Interrupted`，提交结果未知时核实目标，已经交付而历史未保存时修复记录。

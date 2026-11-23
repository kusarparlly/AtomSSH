# AtomSSH 生命周期设计

> 文档状态：阶段性冻结
>
> 冻结时间：2026-06-16
>
> 冻结范围：当前文档定义的业务对象、运行时服务、凭据、会话、端口转发、传输任务和模块启动停止生命周期
>
> 变更规则：实现阶段不得随意修改本文档定义的生命周期边界；如需调整，必须同步更新 architecture 和 modules 文档。

生命周期文档回答一个问题：某个对象应该活多久，由谁创建，由谁释放，能不能持久化。

## 1. 生命周期分类

| 类型 | 例子 | 生命周期 |
| --- | --- | --- |
| 持久化业务对象 | `SshProfile`、`CredentialRef`、`PortForwardProfile`、`TerminalProfile` | 保存到本地仓储，跨应用重启存在。 |
| 值对象 | `SshProfileId`、`RemotePath`、`LocalPath`、`HostName` | 不由 DI 管理，不可变。 |
| 用例请求 / 结果 | `OpenTerminalRequest`、`ListSftpItemsResult` | 单次调用内存在，不持有外部资源。 |
| 连接与通道 | SSH 连接、PTY 通道、SFTP 通道 | Session 分别管理连接及每个通道的创建与释放。通道可先于连接结束。 |
| 传输任务 | `SftpTransferTask`、`RemoteCopyTask` | 任务描述可持久化，执行 worker 不持久化。 |
| UI 状态 | 工作台标签、当前目录、选中项、加载状态 | 工作台上下文归窗口或工作区，跨页保留。目录结果按标签和请求更新，页面退订只结束其展示。 |
| 技术服务 | 仓储、凭据存储、日志服务 | 由 DI 管理，生命周期按职责单独决定。 |

## 2. SSH 会话生命周期

- `SshProfile` 是持久化配置，不代表一个活动连接。
- 活动 SSH 连接由 Session Runtime 创建，不能保存到 Application 或 ViewModel。
- 每个终端分屏对应一条远端终端通道，同一 SSH 连接可以承载多个通道。Session Runtime 在最后一个实际使用者结束后释放连接。占用按连接实例判断，包括终端、SFTP 浏览、正在使用该连接的传输任务、运行中的随会话转发和独立监控通道。
- SFTP 浏览可以使用独立 SFTP channel；不得假定它和终端 PTY 必须共享同一个 channel。
- 监控仅为显式启用的主机调度采集。Session 在合适的已有连接上打开独立非交互通道，或建立受控后台连接。采集占用计入连接的实际使用者，结束采集时释放其资源。[Core 职责清单第 25 项](../modules/core/responsibilities.md#25-linux-主机监控的采集授权与告警)
- 连接断开、认证失败、host key 变化必须转换为 Core 错误模型后向外传播。
- 应用退出时由 Desktop 触发收尾，Application 协调停止接收新操作。Transfer 核实关联任务的文件交付结果，Session 停止监听器并释放连接与通道。

## 3. 凭据生命周期

- `CredentialRef` 是引用，不是凭据明文。
- 密码、私钥 passphrase、私钥内容不得进入普通配置、日志、错误详情或测试输出。
- Infrastructure 实现 Core 的凭据保护与解析端口。Session 在认证时取用当前材料，认证成功、失败或取消时结束本次取用。Transfer 通过 Session 提供的可取消文件 I/O 执行任务。
- `CredentialLease` 的期限为单次认证，重连须重新按引用取用。
- 查看主机详情使用本地凭据摘要。若采用可锁定保险库，锁定后已有 SSH 连接继续工作，新连接和重连需要取用保险库材料时先解锁。[Core 职责清单第 20 项](../modules/core/responsibilities.md#20-主机详情中的本地登录凭据可用性)
- 删除凭据前核对引用它的主机档案及活动会话、运行中传输的保护条件。仍有档案引用时向用户展示影响并请求确认。删除成功后保留档案，后续连接提示补配凭据。

## 4. Host Key 生命周期

- `KnownHostEntry` 是持久化安全决策。
- 跳板与目标按各自的主机名和端口校验。首次信任或指纹变更时，Session 在该节点拦截本次尝试，后续节点保持未验证。
- Session 的结果关联尝试 ID、当前节点、本次所见指纹和原信任记录。
- Desktop 展示该端点、密钥算法、已有指纹和本次指纹。用户取消时保留原信任记录。
- 用户确认后，Application 通过 Infrastructure 核对原记录并保存。并行操作已更改原记录时重新请用户核实。保存成功后发起新的尝试，按新握手收到的密钥再次校验。

## 5. 端口转发生命周期

- `PortForwardProfile` 是持久化配置。
- `PortForwardInstance` 是运行时 listener 或 remote forward handle，不能持久化。
- 随会话实例使用选定的 SSH 连接。断线停止监听，原会话重连后恢复断线前运行且仍应启用的规则。用户手动停止后保持停止。常驻实例使用专用连接，停止时一并释放。两种模式均保留已保存的规则供复用。[Core 职责清单第 19 项](../modules/core/responsibilities.md#19-端口转发规则的本地复用与运行归属)
- 本地端口占用、远程转发拒绝、SOCKS 初始化失败必须返回结构化错误。
- 显式退出应用或断开所属连接时，先停止监听，再释放连接。仅关闭窗口时按已选的关窗策略处理。
- 端口转发实例不能注册成全局 Singleton。

## 6. SFTP 传输生命周期

- `SftpTransferTask` 描述上传或下载的档案 ID、两端路径、方向和冲突策略。
- `RemoteCopyTask` 描述源与目标档案 ID、两端路径、复制模式和冲突策略。当前状态按任务 ID 读取 Transfer 确认、Infrastructure 保存的最新执行结果。旧描述中的初始状态仅用于兼容。
- 传输任务不能保存 SSH client、SFTP client、凭据明文或完整 profile 快照。
- Transfer 的 worker 消费 Application 提交的执行计划，通过 Session 端口使用本任务的流或通道，SSH 资源由 Session 创建和释放。
- 运行时执行计划可以包含已规划 `ConnectionRoute`，但不能包含 SSH client、SFTP client、凭据明文或完整 profile 快照。
- 退出时等待任务收尾。对确认未交付且被退出打断的任务登记中断，已交付但记录失败的补记结果，最终提交结果未知的标为待核实。[手动重试与交付核实](../modules/core/responsibilities.md#17-传输中断后的手动重试与交付核实)
- 队列和历史展示只能通过 Application 查询快照进入 UI。

## 7. DI 生命周期约束

- Repository、Settings、KnownHosts store 可以是长期服务，但必须线程安全或明确串行访问。
- Application service 可以是无状态长期服务。
- SSH connection、SFTP channel、terminal channel、port forward listener、Transfer worker 不得作为全局 Singleton。
- 模块可以暴露 `IServiceCollection` 注册扩展，但不能在模块内部 `BuildServiceProvider()`。
- 普通业务对象不得直接注入 `IServiceProvider` 后自行解析依赖。

## 8. Presentation 生命周期

- Desktop 是唯一生产组合根。
- ViewModel 生命周期跟随页面、窗口、标签或工作区。
- ViewModel 只能保存 UI 状态，不保存 secret material 或协议库对象。
- 关闭终端标签时，Desktop 通过 Application 请求释放该标签的终端通道。主动断开整条连接时，先告知受影响的传输和转发，再按用户确认结果收尾。[关闭最后一个终端标签后的连接释放](../modules/core/responsibilities.md#10-关闭最后一个终端标签后的连接释放)
- 关闭应用时，Presentation 负责触发关闭流程，但不直接操作底层连接对象。

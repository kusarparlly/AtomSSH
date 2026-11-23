# AtomSSH.Session × AtomUI.City 审计

> **工程建议，待整体评审。** 建议通过 Host 协调启停。连接和通道由 Session 持有，SSH 登录材料按 AtomSSH 的认证合同使用。 [工程职责](../../modules/session/responsibilities.md) · [七模块主矩阵](../city-migration-matrix.md#7-主矩阵)
>
> 审计基线：AtomUI.City `7f273ea9b9c2f022b9d4116b1af163641fe0dd9e`。

Session 负责 SSH.NET、认证、PTY、SFTP、转发监听和协议资源释放。现有 Core 端口继续作为公开合同。建议由 Desktop 把 City Host 启停接到 Session 的清理合同。City 窗口作用域用于界面资源，按 Desktop 场景评审。 [Session 运行时设计](../../modules/session/runtime.md) · [City Host 生命周期](../../../external/AtomUI.City/docs/modules/core/lifecycle.md)

## 整应用退出

当前端口能关闭单个会话、停止单个转发。关闭整个应用时，还需要等待进行中的连接工作及资源释放。 [运行时端口](../../../src/AtomSSH.Core/Ports/RuntimePorts.cs) · [会话关闭](../../../src/AtomSSH.Session/Connections/SshNetSessionRuntime.cs) · [转发关闭](../../../src/AtomSSH.Session/PortForwarding/SshNetPortForwardRuntime.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 定义应用退出时停止接收新操作、终止并等待进行中的连接工作、先停止转发监听器再断开关联连接。保证清理可重复调用，单项失败仍继续处理其余资源。 | |

## Host Key 与会话状态

未知或变更 Host Key 由 Session 拦截。当前会话快照通过连接探测映射连接或断开状态，UI 需要在 Application 边界获取信任详情和可展示状态。 [Host Key 校验器](../../../src/AtomSSH.Session/HostKeys/SshNetHostKeyVerifier.cs) · [会话快照](../../../src/AtomSSH.Session/Connections/SshNetSessionRuntime.cs) · [Application 信任场景](application.md#host-key-信任)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 通过业务合同输出信任请求与会话状态。Session 持有和释放 SSH client、PTY 及 SFTP 资源，Application 负责后续用例。验收覆盖未知 Host Key、变更拦截和断开后的最终状态。 | |

## 会话、分屏与 SFTP 通道的所有权

设计稿以多终端分屏为例，跨用途复用连接的首版策略仍待定。当前每个活动会话只持有一个终端通道，SFTP 工厂按 profile 与 route 创建独立客户端。City 的视图作用域可管理分屏或标签的 UI 资源，SSH 连接和通道的关系由 Session 定义。 [工作台交互说明](../../design/atomssh/01-terminal-workbench.html) · [传输中心交互说明](../../design/atomssh/03-transfer-center.html) · [会话实现](../../../src/AtomSSH.Session/Connections/SshNetSessionRuntime.cs) · [SFTP 客户端工厂](../../../src/AtomSSH.Session/Sftp/SshNetSftpClientFactory.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 实现连接与通道的独立标识、按通道关闭和最后使用者释放。Session 按目标通道及该通道有效编码接收输入和片段，并将尺寸变化传给对应 PTY。同档案同用途默认激活已有标签由 Application 编排。分屏界面及终端和 SFTP 跨用途共用 SSH 连接的首版范围待定，纳入后验证协议适配。 | |

## 连接取消与分段释放

连接器在握手前检查取消令牌，随后进入同步 `Connect()`。窗口取消或退出时，等待 UI 的令牌不足以结束该调用。部分关闭路径依次释放多个资源，前一步抛错时后续释放可能跳过，例如 SFTP lease 先释放流再释放连接。City 可以负责界面取消与等待合同，协议操作和故障清理由 Session 实现。 [连接器](../../../src/AtomSSH.Session/Connections/SshNetClientConnector.cs) · [SFTP 资源 lease](../../../src/AtomSSH.Session/Sftp/SshNetSftpFileStreamLease.cs) · [City Host 生命周期](../../../external/AtomUI.City/docs/modules/core/lifecycle.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 验证网络连接、PTY 和 SFTP 操作的取消或有界等待。确保某项释放失败后仍尝试释放同一连接及关联资源，并保留脱敏故障。验收覆盖握手中退出、连接成功与取消竞态、流释放抛错。 | |

## 随会话与常驻转发

转发规则当前以 profile ID 为目标，启动时另建 SSH 连接。设计稿区分绑定至活动会话的规则和独立连接承载的常驻规则，并描述断线后的行为。City Host 可以承接应用级启停入口。 [端口转发交互说明](../../design/atomssh/08-portforward.html) · [转发模型](../../../src/AtomSSH.Core/PortForwarding/PortForwardModels.cs) · [转发运行时](../../../src/AtomSSH.Session/PortForwarding/SshNetPortForwardRuntime.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 实现已确认的随会话与常驻两种运行归属，区分用户手动停止与原会话断线。验收覆盖原会话重连、独立规则保活、重复启停、失败后的资源释放。常驻规则随应用自动启用的范围待定。[Core 职责清单第 19 项](../../modules/core/responsibilities.md#19-端口转发规则的本地复用与运行归属) | |

## City 能力逐项核对

[City 合同、源码与测试](../city-migration-matrix.md#逐模块核对依据)

| City 能力 | 矩阵结论 | 在本模块的适用范围 |
| --- | --- | --- |
| Core | 拟适 | 生产组合根注册 SSH 运行时。建议应用退出时经 Application 调用 Session 的收尾入口。连接、通道和监听器由 Session 逐实例释放。 |
| Security、Routing、Data | 拟否 | SSH 用户认证、主机密钥、跳板执行及 SFTP I/O 由协议适配器处理。City 的权限、界面路由及应用传输合同无法给出这些协议结果。 |
| State、EventBus | 拟否 | Session 按尝试、连接和通道提供查询结果。发布给工作区的快照由上层组织，底层 client、流和 lease 只归 Session。 |
| Mvvm、Presentation、Localization | 拟否 | 界面取消以业务标识交给运行时。通道与监控占用可超过窗口生存期，终端字节编码独立于显示语言。 |
| PluginSystem、Build（含 Build.Tasks）、Generators、Testing、Cli、Templates | 拟否 | 协议运行时使用显式 DI 和 SSH.NET 适配器。真实通道的关闭与远端监听仍须使用协议场景验收。 |

### 多跳连接的身份、凭据与取消

连接器已区分实际转发地址与用于信任检查的 SSH 端点。验证器预取记录以端点为键。连接器在握手前解析登录材料、构建连接信息，随后在 HostKeyReceived 中核验端点，并同步调用 Connect。City.Security 与 Mvvm 命令取消均不能提供逐跳握手事实。 [跳板连接器](../../../src/AtomSSH.Session/Connections/SshNetClientConnector.cs) · [指纹验证](../../../src/AtomSSH.Session/HostKeys/SshNetHostKeyVerifier.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 对照[连接时序](../../modules/session/runtime.md#2-连接流程)，验证协议适配器能在当前节点信任通过后再取用该次登录材料。用可计数的凭据解析器验收指纹拦截分支。将每跳所见密钥、失败阶段及已获取资源与尝试 ID 关联。未知或变更时在该节点停止，释放该次取用的凭据。取消 A 后晚到的连接由 A 清理，独立尝试 B 继续。 |  |

### 单项 SFTP 读写和远端提交

现有流 lease 顺序释放 Stream 和 SSH 连接，远端覆盖直接写最终路径。City.Data 的请求取消不具备远端 SFTP 替换语义。 [流与连接的释放](../../../src/AtomSSH.Session/Sftp/SshNetSftpFileStreamLease.cs) · [文件传输](../../../src/AtomSSH.Session/Sftp/SshNetSftpFileTransfer.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 按本次任务的令牌获取和停止专属 I/O。覆盖上传或远端复制时，在目标目录写独有临时文件，再安全替换并报告实际路径。下载提供远端读结果。取消一路只释放该路，流关闭失败时仍尝试释放连接并保留错误。 |  |

### 非交互监控通道的取得与释放

已启用的 Linux 主机需要独立非交互采集，现有 Core 运行时端口提供的是终端、SFTP 和转发。Host 可协调退出，采集连接仍按 Session 的使用者计数释放。 [运行时端口](../../../src/AtomSSH.Core/Ports/RuntimePorts.cs) · [决议 25](../../modules/core/responsibilities.md#25-linux-主机监控的采集授权与告警)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 复用合适连接或为启用的主机建立后台连接。分别报告需确认指纹、缺凭据、权限不足和指标可得。关闭终端后仍有采集就保留连接，停止最后一个采集使用者后释放。 |  |

## 冻结职责与场景记录

下表回查本模块在 Core 逐项决议中承担的职责。模块自身的分工与评审状态见页首的工程职责清单。

| 参与的 Core 决议 | 本模块的审计记录 |
| --- | --- |
| [决议 1](../../modules/core/responsibilities.md#1-ssh-主机档案的数据校验)、[决议 5](../../modules/core/responsibilities.md#5-主机可达性快照与周期刷新)、[决议 6](../../modules/core/responsibilities.md#6-路径预览与单次连接采用的路径)、[决议 7](../../modules/core/responsibilities.md#7-ssh-服务端主机指纹与信任确认)、[决议 8](../../modules/core/responsibilities.md#8-登录凭据的引用与单次认证使用期限)、[决议 11](../../modules/core/responsibilities.md#11-连接尝试的标识取消与重试)、[决议 20](../../modules/core/responsibilities.md#20-主机详情中的本地登录凭据可用性)、[决议 23](../../modules/core/responsibilities.md#23-连接诊断的节点阶段与实际结果) | [按尝试执行所选路径，逐跳核验并报告诊断](#多跳连接的身份凭据与取消) |
| [决议 4](../../modules/core/responsibilities.md#4-删除主机档案时的引用检查)、[决议 9](../../modules/core/responsibilities.md#9-ssh-连接与远端终端通道的归属)、[决议 10](../../modules/core/responsibilities.md#10-关闭最后一个终端标签后的连接释放)、[决议 21](../../modules/core/responsibilities.md#21-命令片段的填入与执行)、[决议 22](../../modules/core/responsibilities.md#22-设置的生效时机与终端默认值) | [按连接与通道计占用，按当次有效编码收发](#会话分屏与-sftp-通道的所有权) |
| [决议 12](../../modules/core/responsibilities.md#12-sftp-传输队列的任务受理与逐任务取消)、[决议 13](../../modules/core/responsibilities.md#13-覆盖传输的旧文件保护与提交结果)、[决议 15](../../modules/core/responsibilities.md#15-远端到远端复制的本机流式中转)、[决议 16](../../modules/core/responsibilities.md#16-sftp-文件浏览与操作的目标归属)、[决议 17](../../modules/core/responsibilities.md#17-传输中断后的手动重试与交付核实) | [逐端读写与提交、定向取消及释放](#单项-sftp-读写和远端提交) |
| [决议 19](../../modules/core/responsibilities.md#19-端口转发规则的本地复用与运行归属) | [监听器所属连接及恢复条件](#随会话与常驻转发) |
| [决议 25](../../modules/core/responsibilities.md#25-linux-主机监控的采集授权与告警) | [按授权取得与释放监控通道](#非交互监控通道的取得与释放) |

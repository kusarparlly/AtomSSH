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
| 通过业务合同输出信任请求与会话状态。Session 持有和释放 SSH client、PTY 及 SFTP 资源，Application 负责后续用例。验收覆盖未知 Host Key、变更拦截和断开后的最终状态。钥匙串锁定后，返回已认证会话可直接操作，使用该连接的传输继续。新建连接或重连需要重新取用锁定凭据时，将解锁需求交回 Application。 | |
| 按连接实例提供实际使用的路径、连接时长、服务端指纹及协议库可提供的加密和密钥交换算法，供多个分屏查询同一快照。 | |
| 对每次新的 SSH 握手按当前信任策略校验实际端点的指纹。“每次询问”下即使指纹匹配也须等待本次确认。原连接开新通道时沿用该连接已完成的校验。[策略和确认](application.md#host-key-信任) | |

## 会话、分屏与 SFTP 通道的所有权

2026-11-24 首版范围决议：从已登录终端打开 SFTP 时按该主机档案和选定路径，用官方 SSH.NET 单独建立连接，执行认证及主机指纹校验。每个新建的 SFTP 标签持有自己的浏览连接，关闭标签时释放。复用已认证终端连接的技术优化留待后续版本，本轮使用官方包的公开 API。冻结职责中的终端与 SFTP 共享连接按此版本决议延期。同主机终端分屏仍复用当前终端连接。[冻结的连接与通道职责](../../modules/core/responsibilities.md#10-关闭最后一个终端标签后的连接释放) · [工作台交互说明](../../design/atomssh/01-terminal-workbench.html) · [传输中心交互说明](../../design/atomssh/03-transfer-center.html) · [会话实现](../../../src/AtomSSH.Session/Connections/SshNetSessionRuntime.cs) · [SFTP 客户端工厂](../../../src/AtomSSH.Session/Sftp/SshNetSftpClientFactory.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 实现连接与通道的独立标识、按通道关闭和最后使用者释放。Session 按目标通道及该通道有效编码接收输入和片段，并将尺寸变化传给对应 PTY。同档案同用途默认激活已有标签由 Application 编排。验收终端和新开的 SFTP 分别认证，SFTP 标签的连续目录操作沿用其浏览连接。关闭终端后 SFTP 浏览和传输继续。SFTP 连接失败、取消或关闭后原终端继续工作。 | |
| 建立远端终端时请求服务器启动该账号的登录 Shell。验收远端账号使用 zsh 时进入 zsh，本机的 Shell 偏好不传入该 SSH 通道。[终端偏好](../../product/features.md#设置项的生效与保存) | |
| 同主机分屏复用当前 SSH 连接，每侧单独创建终端通道。验收一侧持续查看日志时，另一侧可输入命令，关闭该侧后日志通道继续工作。连接另一台主机使用独立标签，跨主机分屏延后。[标签与终端通道](../../product/features.md#标签连接尝试与终端通道) | |

2026-11-24 独立 SFTP 已通过回环协议自动验收。真实 SSH.NET 客户端分别完成终端与 SFTP 认证，取消目录读取后原终端仍能收发。关闭终端后，原 SFTP 连接可创建、改名、列举和删除目录。服务端成功认证计数为 2。此计数仅覆盖终端与浏览连接，独立传输任务另行建连。[回环协议测试](../../../tests/AtomSSH.Desktop.Tests/LoopbackSshTests.cs)

同主机终端分屏使用官方 SSH.NET 的 ShellStream，每侧持有独立通道 ID。窗口自动化从单终端打开分屏再关闭当前侧，服务端仍只记录一次登录。协议测试还覆盖了先关闭原通道，另一侧继续发送并读回自己的输入。[分屏窗口测试](../../../tests/AtomSSH.Desktop.Tests/HostLibraryWindowTests.cs) · [通道协议测试](../../../tests/AtomSSH.Desktop.Tests/LoopbackSshTests.cs)

“每次询问”已通过 Windows 真实窗口和回环服务验证。终端连接要求确认，分屏沿用原连接。新建 SFTP 时再次询问，拒绝后原终端的两个通道继续工作。重试 SFTP 并核实指纹后可浏览。批准仅对本次建连的端点、密钥类型及所见指纹生效，重试握手重新核验实际公钥。[握手实现](../../../src/AtomSSH.Session/HostKeys/SshNetHostKeyVerifier.cs) · [窗口回归](../../../tests/AtomSSH.Desktop.Tests/HostLibraryWindowTests.cs)

2026-11-26 终端首个 PTY 和后续同机分屏分别解析设置，每个通道持有独立的不可变结果。新分屏读取最新的档案覆盖值和全局值。设置读取失败时向调用方返回错误，现有通道继续工作。键盘收发与命令片段都能以目标通道的编码交付文本。[通道创建](../../../src/AtomSSH.Session/Connections/SshNetSessionRuntime.cs) · [配置读取](../../../src/AtomSSH.Session/Terminal/ChannelSettingsReader.cs)

## 连接取消与分段释放

连接器向 SSH.NET 的 `ConnectAsync` 传递当前尝试的令牌。SFTP 目录、文件流及临时文件由对应连接持有者释放。Session 管理协议资源，City 管理窗口作用域。多跳链路中间节点故障的清理仍需专项验收。 [连接器](../../../src/AtomSSH.Session/Connections/SshNetClientConnector.cs) · [SFTP 资源 lease](../../../src/AtomSSH.Session/Sftp/SshNetSftpFileStreamLease.cs) · [City Host 生命周期](../../../external/AtomUI.City/docs/modules/core/lifecycle.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 验证网络连接、PTY 和 SFTP 操作的取消或有界等待。确保某项释放失败后仍尝试释放同一连接及关联资源，并保留脱敏故障。验收覆盖握手中退出、连接成功与取消竞态、流释放抛错。 | |

## 随会话与常驻转发

转发规则当前以 profile ID 为目标，启动时另建 SSH 连接。设计稿区分绑定至活动会话的规则和独立连接承载的常驻规则，并描述断线后的行为。City Host 可以承接应用级启停入口。 [端口转发交互说明](../../design/atomssh/08-portforward.html) · [转发模型](../../../src/AtomSSH.Core/PortForwarding/PortForwardModels.cs) · [转发运行时](../../../src/AtomSSH.Session/PortForwarding/SshNetPortForwardRuntime.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 实现随会话与常驻两种运行归属，区分用户手动停止与原会话断线。常驻规则随应用启动时也使用其专用连接，按规则回报实际监听结果或等待认证、信任确认的原因。验收覆盖原会话重连、独立规则保活、重复启停、失败后的资源释放。[Core 职责清单第 19 项](../../modules/core/responsibilities.md#19-端口转发规则的本地复用与运行归属) | |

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

连接器在握手前按实际 SSH 端点读取信任记录，通过 SSH.NET 的 `HostKeyReceived` 核验服务器公钥。该节点通过核验且服务器提供所选认证方式后，认证回调才按主机档案的引用取用登录材料。每次认证结束时释放材料和私钥对象。前置代理要求密码时，连接器另外读取代理配置所引用的凭据，以便建立通向首个 SSH 节点的传输。[跳板连接器](../../../src/AtomSSH.Session/Connections/SshNetClientConnector.cs) · [凭据取用](../../../src/AtomSSH.Session/Connections/SshNetCredentialAuthentication.cs) · [指纹验证](../../../src/AtomSSH.Session/HostKeys/SshNetHostKeyVerifier.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 对照[连接时序](../../modules/session/runtime.md#2-连接流程)，验证协议适配器能在当前节点信任通过后再取用该次登录材料。用可计数的凭据解析器验收指纹拦截分支。将每跳所见密钥、失败阶段及已获取资源与尝试 ID 关联。未知或变更时在该节点停止，释放该次取用的凭据。取消 A 后晚到的连接由 A 清理，独立尝试 B 继续。 |  |

2026-11-26 真实回环用例为两个跳板与目标分别配置了独立的指纹和凭据引用。凭据解析器记录到每轮指纹拦截前只读取此前已信任节点的引用。三项确认完成后，解析器依次收到三个引用，目标服务器记录一次成功登录。每轮尝试结束时，在用的凭据租约数均为零。[三节点握手用例](../../../tests/AtomSSH.Desktop.Tests/LoopbackSshTests.cs)

### 单项 SFTP 读写和远端提交

现有流 lease 顺序释放 Stream 和 SSH 连接，远端覆盖直接写最终路径。City.Data 的请求取消不具备远端 SFTP 替换语义。 [流与连接的释放](../../../src/AtomSSH.Session/Sftp/SshNetSftpFileStreamLease.cs) · [文件传输](../../../src/AtomSSH.Session/Sftp/SshNetSftpFileTransfer.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 按本次任务的令牌获取和停止专属 I/O。覆盖上传或远端复制时，在目标目录写独有临时文件，再安全替换并报告实际路径。下载提供远端读结果。取消一路只释放该路，流关闭失败时仍释放本路占用并保留错误。Session 在最后一个使用者结束后释放底层连接。 |  |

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

## 2026-11-26 主机删除与引用

独立进程回归通过应用入口查询真实回环 SSH 连接上的终端、独立 SFTP 浏览和随会话转发，三个标识均与资源所有者一致。最后一个分屏和转发关闭后，只剩浏览引用；浏览关闭后可由另一实例完成主机删除。引用查询使用 Session 已有快照与浏览标识。[回环与独立进程用例](../../../tests/AtomSSH.Desktop.Tests/LoopbackSshTests.cs)

SFTP 浏览器提供指定主机上当前占用的浏览实例标识，用于主机删除预检。每个租约从开始打开到释放具有独立标识，可分别呈现同一主机上的多个浏览器。[浏览租约](../../../src/AtomSSH.Session/Sftp/SftpProfileUsage.cs)

终端、SFTP 浏览器和转发从登记到实际发布沿用同一实例标识。终端连接和转发实例在关闭期间保持可查询，并发关闭共享同一次释放。Windows 真实 SSH 回环验证，关闭最后一个终端通道后，随会话转发仍持有已认证连接；停止该转发后会话释放，独立 SFTP 浏览仍可操作。[真实连接回归](../../../tests/AtomSSH.Desktop.Tests/LoopbackSshTests.cs)

## 2026-11-24 首版实施与回归

同一连接的终端通道、随会话转发和短期监控命令各自持有资源。关闭最后一个终端时，如转发仍占用连接，监听继续工作。最后一个占用释放后关闭连接并补全历史结束时间。SFTP 独立认证。SSH.NET 认证使用的私钥解析对象在该次握手结束时释放。

原生窗口联调经转发端口读取回环 SSH 服务端协议标识，在最后一个终端关闭后再次读取，停止转发后验证连接被拒绝。监控借用已有连接时，服务器成功登录计数保持原值。[连接与租约](../../../src/AtomSSH.Session/Connections/SshNetSessionRuntime.cs) · [原生联调](../../../tests/AtomSSH.Desktop.Tests/HostLibraryWindowTests.cs)

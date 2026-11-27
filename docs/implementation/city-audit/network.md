# AtomSSH.Network × AtomUI.City 审计

> **工程建议，待整体评审。** 建议通过 Host 注册规划和诊断服务。City 页面路由与 SSH 跳板规划各有独立合同。 [工程职责](../../modules/network/responsibilities.md) · [七模块主矩阵](../city-migration-matrix.md#7-主矩阵)
>
> 审计基线：AtomUI.City `7f273ea9b9c2f022b9d4116b1af163641fe0dd9e`。

Network 通过 Core 端口提供 SSH 路径规划与 TCP 诊断。City Routing 的输出是页面或 ViewModel 导航目标，City Data 面向 HTTP、gRPC 和 SignalR。Desktop 可以使用 City 管理网络配置页导航。Network 的业务实现适合沿用现有 Core 与 .NET 网络 API。 [Network 边界](../../modules/network/overview.md) · [City Routing](../../../external/AtomUI.City/docs/modules/routing/overview.md) · [City Data](../../../external/AtomUI.City/docs/modules/data/overview.md)

## 多跳路径规划

当前规划器产出直连或单跳路径，Session 连接器能够消费显式提供的多跳路径。还需闭合从配置到运行时的多跳规划链路。 [规划器](../../../src/AtomSSH.Network/Routes/ConnectionRoutePlanner.cs) · [连接器](../../../src/AtomSSH.Session/Connections/SshNetClientConnector.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 在现有规划端口中表达多跳路径并校验链路。验收覆盖显式路径、跳板缺失、路径歧义和多跳链路，真实服务器上的连通性以专项验证为准。 | |

## 诊断覆盖和取消

直连诊断对目标执行本机 TCP 探测。跳板路径则从本机探测所列跳板，目标与跳板之间的可达性尚未由此验证。调用方取消也可能被通用异常分支映射为网络错误。 [TCP 诊断实现](../../../src/AtomSSH.Network/Diagnostics/TcpNetworkDiagnosticsService.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 结果中区分已探测的入口、未经验证的链路和已验证的端到端结果。需要实际穿透路径时，通过 Application 与 Session 的短连接用例验证。分别处理调用方取消和探测超时。 | |

## 前置代理与跳板路径组合

代理页设计稿描述 SOCKS 或 HTTP CONNECT 前置代理、代理资产引用和握手探测。当前主机模型仅含跳板引用，`ConnectionRoute` 只表达目标与 SSH 跳板。City Data 的应用传输合同可以独立评审，首版由 Network 规划前置代理在直连或跳板路径中的位置，由 Session 执行 SOCKS5 或 HTTP CONNECT 握手。 [代理交互说明](../../design/atomssh/07-proxy.html) · [主机模型](../../../src/AtomSSH.Core/Profiles/SshProfile.cs) · [路径模型](../../../src/AtomSSH.Core/Network/NetworkModels.cs) · [City Data 范围](../../../external/AtomUI.City/docs/modules/data/overview.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 按主机引用的代理 ID 将 SOCKS5 或 HTTP CONNECT 入口纳入本次路径，SOCKS4 暂缓。验收 A、B 共用代理时，修改并保存地址后两者的新连接均采用新地址，已建立的连接继续使用原路径。按 Session 返回的实际握手结果区分代理、跳板及目标的失败阶段。[代理产品约定](../../product/features.md#路径诊断与前置代理) | |

## City 能力逐项核对

[City 合同、源码与测试](../city-migration-matrix.md#逐模块核对依据)

| City 能力 | 矩阵结论 | 在本模块的适用范围 |
| --- | --- | --- |
| Core | 拟适 | 已有规划与 TCP 诊断服务由组合根注册。一次请求携带 .NET 取消令牌，Network 不拥有常驻 SSH 连接。 |
| Routing、Data | 拟否 | 页面导航匹配与 HTTP/gRPC/SignalR 请求管线都无法给出 SSH 跳板展开、候选和实际 TCP 探测范围。 |
| State、EventBus | 拟否 | 返回带范围和时间的不可变结果。跨页面保存最近快照由 Application 负责。 |
| Security、Mvvm、Presentation、Localization | 拟否 | 服务器身份校验由 Session 完成。Network 只返回诊断节点和原因，用户选择及文案由界面呈现。 |
| PluginSystem、Build（含 Build.Tasks）、Generators、Testing、Cli、Templates | 拟否 | 路由与探测作为普通 .NET 服务交付，用替身清单和可控 TCP 端点验证。工程测试宿主由工程侧接入。 |

### 上传、双端复制和两类转发的选路

现有请求可携带显式跳板和网络空间。规划器从匹配空间中以 FirstOrDefault 选跳板。City.Routing 的导航记录不能表示两个不同的 SSH 目的端。 [路径规划器](../../../src/AtomSSH.Network/Routes/ConnectionRoutePlanner.cs) · [决议 15](../../modules/core/responsibilities.md#15-远端到远端复制的本机流式中转) · [决议 18](../../modules/core/responsibilities.md#18-多条连接路径的选择与跳板校验)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 单端传输只规划该远端，双端复制对源与目标分别返回路径。对多个有效跳板返回完整候选，已有选择失效则报出节点。随会话规则沿用实际连接，常驻规则为专用连接规划。验收两端经过不同跳板，中途编辑配置不改写在执行计划。 |  |

### 主机库和监控共享 TCP 观测口径

TcpNetworkDiagnosticsService 使用关联令牌限制等待，超时与调用方取消的路径需要分别核对。Network 只报告自己观测的端点。 [TCP 探测](../../../src/AtomSSH.Network/Diagnostics/TcpNetworkDiagnosticsService.cs) · [决议 5](../../modules/core/responsibilities.md#5-主机可达性快照与周期刷新) · [决议 23](../../modules/core/responsibilities.md#23-连接诊断的节点阶段与实际结果)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 交付端点、时间、耗时和已验证范围。手动取消不把主机改判为离线。跳板 TCP 可达、目标尚未验证和后续 SSH 认证失败应可同时呈现。监控的采集周期不作为主机库全局探测周期。 |  |

## 冻结职责与场景记录

下表回查本模块在 Core 逐项决议中承担的职责。模块自身的分工与评审状态见页首的工程职责清单。

| 参与的 Core 决议 | 本模块的审计记录 |
| --- | --- |
| [决议 1](../../modules/core/responsibilities.md#1-ssh-主机档案的数据校验)、[决议 5](../../modules/core/responsibilities.md#5-主机可达性快照与周期刷新)、[决议 23](../../modules/core/responsibilities.md#23-连接诊断的节点阶段与实际结果)、[决议 25](../../modules/core/responsibilities.md#25-linux-主机监控的采集授权与告警) | [按需探测，交付实际观测范围](#主机库和监控共享-tcp-观测口径) |
| [决议 6](../../modules/core/responsibilities.md#6-路径预览与单次连接采用的路径)、[决议 18](../../modules/core/responsibilities.md#18-多条连接路径的选择与跳板校验) | [选择、歧义、缺失、循环及代理入口位置](#多跳路径规划) |
| [决议 15](../../modules/core/responsibilities.md#15-远端到远端复制的本机流式中转) | [分别规划两个远端](#上传双端复制和两类转发的选路) |

## 2026-11-24 首版实施与回归

路径规划合并显式跳板、网络清单及前置代理，检测循环，多条可用路径交由发起方选择。TCP 测试说明实际验证的端点，可能是代理、首跳或直接目标。完整代理测试经选定的 SOCKS5 或 HTTP CONNECT 建立 SSH 连接。终端、文件浏览与常驻转发共用此路径契约。

网络回归覆盖多候选和循环，桌面联调分别经两种代理完成 SSH 认证，服务端记录实际登录。[网络测试](../../../tests/AtomSSH.Network.Tests/NetworkModuleTests.cs) · [桌面联调](../../../tests/AtomSSH.Desktop.Tests/HostLibraryWindowTests.cs)

# AtomSSH.Network 工程代码职责清单

**评审状态：建议，待整体评审。** 表中交接方式和验收场景用于评审工程分工，涉及已确认的业务规则时以 [Core 逐项决议](../core/responsibilities.md) 为准。首版待定项沿用[产品范围](../../product/features.md)。

Application 提交档案和用户选择，Network 返回本次路径或指定端点的可达性观测，Session 执行协议握手。

| 业务场景 | 本模块职责 | 协作模块与交接 | 验收场景 |
| --- | --- | --- | --- |
| 主机预览、测试和建连 | 处理显式网络空间和首选跳板，再查档案配置及网络清单。枚举同一空间所有候选，展开嵌套跳板，标出缺失、循环与歧义。附带前置代理时把它放在首个 SSH 节点之前。 | Application 传档案、清单和本次选择，Network 返回候选或确定路径。Desktop 只展示或交回选择，Session 消费最终计划。 | 候选换序仍要求选择；选中跳板失效时明确报错；保存新配置只影响后续规划。 |
| SFTP、传输与转发选路 | 为新连接提供统一的规划端口。随会话转发沿用选定在线连接的实际路径，常驻转发建立专用连接时才规划。一次远端复制分别生成来源与目标的不可变计划，重试根据所选引用重新规划。 | Application 将规划好的单端或双端路径固定在本次操作中。Transfer 和 Session 消费对应计划。 | 双端需要不同跳板时两条路径独立，端点错误定位准确，执行中不被之后的编辑改写。 |
| 主机库与监控的可达性 | 按请求探测指定端点，返回观测范围、时间、耗时和取消或超时原因。不把本机到跳板的结果解释为经跳板到目标成功。 | Network 将观测交还 Application，由其按档案、路径及时间保留快照。Session 单独报告 SSH 和认证结果。 | 入口可达而登录失败时两个事实分别可查，取消不更新为离线。 |

**代码与缺口依据**　[规划器](../../../src/AtomSSH.Network/Routes/ConnectionRoutePlanner.cs) · [TCP 诊断](../../../src/AtomSSH.Network/Diagnostics/TcpNetworkDiagnosticsService.cs) · [逐场景缺口](../../implementation/requirement-gaps.md) · [产品到工程的映射](../../product/features.md#15-产品到工程的总映射)

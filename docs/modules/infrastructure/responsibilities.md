# AtomSSH.Infrastructure 工程代码职责清单

**评审状态：建议，待整体评审。** 表中交接方式和验收场景用于评审工程分工，涉及已确认的业务规则时以 [Core 逐项决议](../core/responsibilities.md) 为准。首版待定项沿用[产品范围](../../product/features.md)。

Application 通过 Core 端口请求读写，Infrastructure 拥有本地文件、凭据材料和每次持久化提交的结果。

| 业务场景 | 本模块职责 | 协作模块与交接 | 验收场景 |
| --- | --- | --- | --- |
| 主机、树形分组与设置 | 持久化档案、组 ID、父组 ID 及稳定归属。读回旧档案中的组名，迁移保持成员关系。同一目录内对移动、改名和删除操作提交一致的树及成员快照。校验设置版本和字段，区分不存在、空数据与损坏。 | Application 传档案或组 ID、预检时的成员范围及拟改动项，Infrastructure 返回实际提交结果。树形部分对应 Application 第 4 项建议。 | 重开空组、删除父组、并发移动同一主机、模拟写入中断，读回完整的旧状态或新状态。 |
| 钥匙串与服务器信任 | 保存受保护的密码、私钥和口令。提供无需解密正文的凭据摘要、使用者查询和单次材料解析。密文、元数据变更有一致的提交结果。按实际端点和此前记录条件更新 known hosts。 | Application 查询摘要和引用。Session 在认证时按引用取用短期材料，并提供实际端点与指纹供信任复核。 | 元数据或密文保存失败保持可解释状态。比较并确认指纹期间另一处更新信任时拒绝旧确认。 |
| 配置与资产引用 | 网络空间、跳板、代理、转发规则与片段用稳定 ID 保存，普通配置包按区段读写并保留引用。转发实例、凭据明文和连接对象留在运行时。 | Application 决定已确认的导入集合及覆盖条件，Infrastructure 逐项回报持久化结果，Desktop 刷新成功项。 | 包内设置损坏在首次写入前报错，覆盖前重新核对外部变化，部分成功精确返回已写入项。 |
| 传输和监控 | 持久化任务描述和唯一当前执行结果，保留执行次数、实际目标和可核实的交付结果。保存监控面板、成员及配置，趋势与事件按本次运行的范围处理。 | Transfer 是任务终态的唯一写入发起方，Application 按任务 ID 查询。监控配置由 Application 保存，采样与事件保留在运行内存。 | 重启后中断任务可解释，不把已完成任务重新排队；监控重开后保留配置，样本重新积累。 |
| 配置诊断、日志与退出 | 为路径和存储错误提供可定位的安全摘要。日志及诊断不序列化凭据、连接串或可还原认证材料的对象。退出写入用独立收尾令牌。 | Desktop Host 通知停止，Application 协调停止顺序。Infrastructure 向各调用者返回脱敏错误和提交结果。 | 模拟格式错误、拒绝访问和取消，对外报告原因且不包含敏感路径或材料。 |

**双栏文件操作的本机一侧（建议）**　Infrastructure 通过本地文件系统读取目录、创建、改名或删除已确认的本机路径，向 Application 返回结果及访问失败原因。Desktop 保存栏位选择，Session 处理远端一侧。两栏各有一个同名文件时，对本机条目的操作只影响确认框中显示的本机完整路径。[文件操作目标](../core/responsibilities.md#16-sftp-文件浏览与操作的目标归属)

**代码与缺口依据**　[本地数据目录](../../../src/AtomSSH.Infrastructure/Configuration/AtomSshDataDirectory.cs) · [JSON 读写](../../../src/AtomSSH.Infrastructure/Storage/JsonFileStore.cs) · [配置包实现](../../../src/AtomSSH.Infrastructure/ImportExport/LocalImportExportService.cs) · [逐场景缺口](../../implementation/requirement-gaps.md) · [产品到工程的映射](../../product/features.md#15-产品到工程的总映射)

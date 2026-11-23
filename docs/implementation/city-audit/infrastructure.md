# AtomSSH.Infrastructure × AtomUI.City 审计

> **工程建议，待整体评审。** 仓储现经 Host 注册。建议本地持久化、SSH 信任和凭据保护继续使用 AtomSSH 端口。 [工程职责](../../modules/infrastructure/responsibilities.md) · [七模块主矩阵](../city-migration-matrix.md#7-主矩阵)
>
> 审计基线：AtomUI.City `7f273ea9b9c2f022b9d4116b1af163641fe0dd9e`。

JSON 仓储、known hosts、导入导出、配置目录及凭据保护继续实现现有 Core 端口。Desktop 已通过 City Host 触发数据目录与设置检查。City State 是运行时投影，City Security 的应用账号合同按其自己的使用场景评审。建议从组合根接入 Host 生命周期，Infrastructure 项目沿用现有依赖。 [Infrastructure 边界](../../modules/infrastructure/overview.md) · [Desktop Host 验收](../desktop-city-core.md) · [City Security 合同](../../../external/AtomUI.City/docs/modules/security/api-contracts.md)

## 凭据跨文件保存与删除

保存先更新密文再写元数据，删除先更新元数据再清理密文。第二次写入失败或取消会留下部分结果。同一凭据的恢复语义属于仓储实现。 [凭据仓储](../../../src/AtomSSH.Infrastructure/Credentials/LocalCredentialStore.cs) · [单文件存储](../../../src/AtomSSH.Infrastructure/Storage/JsonFileStore.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 定义部分失败后可重试、可恢复的保存和删除合同。覆盖第二次写入失败、取消和同一凭据并发操作，验证旧凭据可用性、元数据与密文一致，以及失败输出脱敏。 | |

## 跨平台安全存储

当前凭据保护实现为 Windows DPAPI，其他平台返回配置错误。跨平台发布条件见 [Desktop 平台验收](desktop.md#跨平台验收)。 [DPAPI 实现](../../../src/AtomSSH.Infrastructure/Credentials/WindowsDpapiSecretProtector.cs) · [技术选型](../../architecture/technology-selection.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 如果 macOS 或 Linux 纳入发布范围，在现有凭据端口后实现对应的安全存储适配，并验证失败时保持保护边界。 | |

## 钥匙串保险库的产品边界

钥匙串设计稿描述主密码、自动锁定、单文件保险库和手动导出加密包。现有实现使用 DPAPI、元数据与密文分文件存储，产品功能文档将敏感数据加密导出延后。City Security 面向应用账号与资源凭据，钥匙串保护方案由 AtomSSH 裁决。 [钥匙串交互说明](../../design/atomssh/06-keychain.html) · [产品范围](../../product/features.md) · [凭据实现](../../../src/AtomSSH.Infrastructure/Credentials/LocalCredentialStore.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 本机主密码保险库属首版待定。若采用并调整现有保护方式，需验证锁定、解锁、存量 DPAPI 数据升级及失败恢复。通过 `.atomvault` 在设备间完整迁移凭据属于延后范围。 | |

## 导入预览、校验与部分提交

导入实现先预览冲突，再按配置区段逐项写仓储。设置区段在提交时才读取，后续区段解析或保存失败会直接返回，先前的写入已经生效。提交路径直接调用仓储，GUI 需要知道哪些数据已提交并刷新对应投影。主机库的 OpenSSH、PuTTY 等导入范围也需与产品功能文档定案。 [导入实现](../../../src/AtomSSH.Infrastructure/ImportExport/LocalImportExportService.cs) · [导入结果](../../../src/AtomSSH.Core/ImportExport/ImportExportModels.cs) · [主机库交互说明](../../design/atomssh/02-host-manager.html) · [产品范围](../../product/features.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| Application 编排全包预检、逐项冲突选择及提交前复核。Infrastructure 按稳定 ID 保存网络空间、跳板、规则和片段，普通配置包保留配置引用。按确认对象读写并回报逐项提交结果。页面按结果刷新，重试仅处理未完成项。验收覆盖缺失凭据、损坏设置区段、第二个仓储写入失败及用户取消。[已确认的导入职责](../../modules/core/responsibilities.md#24-普通配置包的导入预检与部分写入) | |

## 配置错误的诊断脱敏

JSON 仓储把完整文件路径与异常消息放入 `SshError.Detail`。部分 Application 查询直接返回对应仓储结果，展示合同要求脱敏细节。City 诊断可记录框架事件，业务错误的数据范围由 AtomSSH 控制。 [JSON 仓储](../../../src/AtomSSH.Infrastructure/Storage/JsonFileStore.cs) · [设置查询](../../../src/AtomSSH.Application/Settings/SettingsAppService.cs) · [Application 结果合同](../../modules/application/results-and-contracts.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 明确配置错误在用户界面、诊断和日志各处可见的字段。在 Application 边界验证损坏配置的可读定位信息和路径脱敏。 | |

## City 能力逐项核对

[City 合同、源码与测试](../city-migration-matrix.md#逐模块核对依据)

| City 能力 | 矩阵结论 | 在本模块的适用范围 |
| --- | --- | --- |
| Core | 拟适 | 组合根调用现有 DI 扩展并在 Host 初始化时检查数据目录和设置。业务写入由各仓储提交，退出通过独立收尾令牌完成。 |
| State、EventBus | 拟否 | 文件成功落盘后仓储返回结果，上层才公布变更。重启恢复必须读取记录及其交付状态。 |
| Data、Security | 拟否 | JSON 文件替换、SSH 凭据保护和按端点保存信任需要本机存储及 OS 保护能力。City 的请求管线和应用身份合同各有其他用途。 |
| Mvvm、Routing、Presentation、Localization | 拟否 | 返回可定位的脱敏错误和提交结果，表单、页面及错误文案由调用方展示。 |
| PluginSystem、Build（含 Build.Tasks）、Generators、Testing、Cli、Templates | 拟否 | 仓储不装载外部插件或生成资源。进程重启、目录拒绝访问和第二次写入失败需针对实际存储适配做测试。 |

### 独立分组、档案与设置的落盘

通用 JsonFileStore 在单次更新中写临时文件再替换。读取封装时只检查 schemaVersion 字段存在，data 反序列化为空时返回默认值。当前档案内嵌组名。跨记录的成员关系及设置字段校验需要产品仓储额外保证。 [JSON 提交](../../../src/AtomSSH.Infrastructure/Storage/JsonFileStore.cs) · [主机档案仓库](../../../src/AtomSSH.Infrastructure/Profiles/JsonSshProfileRepository.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 按新档案 ID 保存副本，原档案保留已有引用。只删除 Application 复核通过的档案并回报实际提交结果。持久化稳定组 ID 并兼容旧组名。空组重开仍存在。若采纳分组树，验证删除父组期间写失败仍能读回一致的成员和层级。读取设置时区分初次无文件、可迁移数据、损坏及未知版本。 |  |

### 并行确认同一服务器指纹

JsonHostKeyTrustStore 提供 FindAsync 和 SaveAsync。读取到提示用户之间，另一条连接可以先更新同一端点。City.Security 的当前应用主体无法表示 SSH 端点的原始比对依据。 [信任仓库](../../../src/AtomSSH.Infrastructure/HostKeys/JsonHostKeyTrustStore.cs) · [决议 7](../../modules/core/responsibilities.md#7-ssh-服务端主机指纹与信任确认)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 持久化提交时在同一次更新内核对主机名、端口及原记录。两个提示基于 F1，先提交 F2 后第二次按旧依据写 F3 必须返回冲突，取消确认后重启仍读到 F2。 |  |

### 任务描述、历史与写入失败后的恢复

当前描述与进度分别经 JsonTransferTaskStore 和 JsonTransferStateStore 写入。State/EventBus 的进程内观察不能恢复退出前的交付结果。 [任务和进度仓库](../../../src/AtomSSH.Infrastructure/Transfers/JsonTransferStores.cs) · [决议 14](../../modules/core/responsibilities.md#14-传输任务的当前状态与主机删除保护)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 支持按任务 ID、执行次数保存当前结果和实际目标。重启后旧描述不能复活已完成任务。分别验证未交付中断、最终替换待核实和文件已交付但历史保存失败。 |  |

### 面板配置与运行内采样的分界

主机健康职责要求在本机保存面板成员、启用范围和采集配置。Session 和 Application 提供本次运行的样本与事件。 [决议 25](../../modules/core/responsibilities.md#25-linux-主机监控的采集授权与告警)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 提供按稳定标识保存及恢复面板的仓储。重新启动时面板配置可查，趋势和事件从本次运行重新积累。面板写入失败返回脱敏原因。 |  |

## 冻结职责与场景记录

下表回查本模块在 Core 逐项决议中承担的职责。模块自身的分工与评审状态见页首的工程职责清单。

| 参与的 Core 决议 | 本模块的审计记录 |
| --- | --- |
| [决议 1](../../modules/core/responsibilities.md#1-ssh-主机档案的数据校验)、[决议 2](../../modules/core/responsibilities.md#2-主机分组的身份与档案归属)、[决议 3](../../modules/core/responsibilities.md#3-主机档案的复制与引用)、[决议 4](../../modules/core/responsibilities.md#4-删除主机档案时的引用检查)、[决议 22](../../modules/core/responsibilities.md#22-设置的生效时机与终端默认值) | [档案及成员引用、受确认的删除与生效配置](#独立分组档案与设置的落盘) |
| [决议 6](../../modules/core/responsibilities.md#6-路径预览与单次连接采用的路径)、[决议 19](../../modules/core/responsibilities.md#19-端口转发规则的本地复用与运行归属)、[决议 24](../../modules/core/responsibilities.md#24-普通配置包的导入预检与部分写入) | [已配路线、规则和配置包按稳定标识保存](#导入预览校验与部分提交) |
| [决议 7](../../modules/core/responsibilities.md#7-ssh-服务端主机指纹与信任确认) | [按端点条件写入已核实记录](#并行确认同一服务器指纹) |
| [决议 8](../../modules/core/responsibilities.md#8-登录凭据的引用与单次认证使用期限)、[决议 20](../../modules/core/responsibilities.md#20-主机详情中的本地登录凭据可用性) | [受保护材料与可展示的摘要](#凭据跨文件保存与删除) |
| [决议 12](../../modules/core/responsibilities.md#12-sftp-传输队列的任务受理与逐任务取消)、[决议 14](../../modules/core/responsibilities.md#14-传输任务的当前状态与主机删除保护)、[决议 17](../../modules/core/responsibilities.md#17-传输中断后的手动重试与交付核实) | [任务受理和已确认的执行结果](#任务描述历史与写入失败后的恢复) |
| [决议 25](../../modules/core/responsibilities.md#25-linux-主机监控的采集授权与告警) | [只持久化面板及配置](#面板配置与运行内采样的分界) |

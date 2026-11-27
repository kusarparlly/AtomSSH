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

**首批施工记录（2026-11-24）。** 新凭据正文采用 AtomSSH 的 AES-256-GCM 封装，凭据 ID 和材料类型参与认证。系统安全存储仅保管随机保险库密钥。Windows 已自动验证密文保存、重开取用、旧 DPAPI 记录按原引用迁移，以及篡改记录身份后取用失败。macOS Keychain 和 Linux Secret Service 的系统适配已接入，仍需在对应平台验收。[保险库加解密](../../../src/AtomSSH.Infrastructure/Credentials/VaultSecretProtector.cs) · [旧格式迁移测试](../../../tests/AtomSSH.Infrastructure.Tests/CredentialMigrationTests.cs)

首版三端使用各自的用户应用数据目录。现有目录解析通常落在 Windows 的 `%APPDATA%\AtomSSH`、macOS 的 `~/Library/Application Support/AtomSSH`、Linux 的 `$XDG_CONFIG_HOME/AtomSSH`（默认 `~/.config/AtomSSH`）。新凭据由 AtomSSH 以 AES-GCM 加密。在默认模式下，数据密钥由当前用户的系统安全存储保护。Windows 旧版 DPAPI 凭据在成功取用后迁移。Windows 和 Ubuntu 的存储、重启取用及重建已有原生测试结果，macOS 仍待原生验收。[目录解析](../../../src/AtomSSH.Infrastructure/Configuration/AtomSshDataDirectory.cs) · [保险库实现](../../../src/AtomSSH.Infrastructure/Credentials/VaultSecretProtector.cs) · [验收记录](../city-migration-matrix.md#2026-11-24-首版实施与发布验收)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| Infrastructure 在现有凭据端口后统一加解密。默认模式由各系统安全存储保管解锁密钥。验收三端保存、重启、取用凭据及系统安全存储不可用时的失败结果。Windows 在原用户身份下读取旧 DPAPI 凭据并迁移，验证原凭据引用仍有效、迁移中断后可恢复。 | |

## 钥匙串保险库的产品边界

冻结产品清单将主密码保险库列为首版待定。本次确认首版提供可选主密码，默认关闭。启用后，钥匙串锁定期间读取受保护凭据须通过主密码解锁。每把 SSH 私钥自身的口令独立生效。现有仓储分文件保存元数据与密文，完整凭据换机迁移仍属延后范围。 [钥匙串交互说明](../../design/atomssh/06-keychain.html) · [凭据可用性与主机身份](../../product/features.md#凭据可用性与主机身份) · [凭据实现](../../../src/AtomSSH.Infrastructure/Credentials/LocalCredentialStore.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| Infrastructure 管理解锁状态和敏感材料的读取。启用主密码时，默认连续 15 分钟无用户操作自动锁定，时长可调。Desktop 提供用户操作信号，后台采集和传输不重置计时。验收默认模式重启后可取用、启用后锁定再解锁、锁定后新认证取用受控，以及已认证会话和传输继续运行。 | |
| 仅在用户明确勾选保存私钥口令时，将口令作为对应私钥的受保护材料加密落盘。默认按次输入的口令随本次认证材料释放。 | |
| 钥匙串重建由用户明确确认，提交后清除旧库凭据并初始化空库。验收取消时旧库保持原状，重建后主机档案与已知主机指纹仍可查，原档案可重新绑定凭据。[钥匙串产品约定](../../product/features.md#信任和钥匙串交互) | |

2026-11-26 已验证登录时勾选保存口令的持久化边界。仓储在同一把跨实例写锁内核对原凭据引用、种类和材料，一次替换密文及口令可用标记。模拟写入失败后原密文逐字节相同，另一实例仍读到「需输入口令」。重复保存相同口令保持密文不变。另一实例替换或删除私钥后，旧登录尝试不能覆盖新钥匙或重新创建条目。[仓储实现](../../../src/AtomSSH.Infrastructure/Credentials/LocalCredentialStore.cs) · [双实例与写入失败回归](../../../tests/AtomSSH.Desktop.Tests/ReleaseWorkflowTests.cs)

## 导入预览、校验与部分提交

导入实现先预览冲突，再按配置区段逐项写仓储。设置区段在提交时才读取，后续区段解析或保存失败会直接返回，先前的写入已经生效。提交路径直接调用仓储，GUI 需要知道哪些数据已提交并刷新对应投影。首版外部导入支持 OpenSSH 配置和已知主机记录，PuTTY、CSV 和粘贴 SSH 命令导入暂缓。[导入实现](../../../src/AtomSSH.Infrastructure/ImportExport/LocalImportExportService.cs) · [导入结果](../../../src/AtomSSH.Core/ImportExport/ImportExportModels.cs) · [主机库交互说明](../../design/atomssh/02-host-manager.html) · [外部格式范围](../../product/features.md#兼容格式与导入结果)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| Application 编排全包预检、逐项冲突选择及提交前复核。Infrastructure 按稳定 ID 保存网络空间、跳板、规则和片段，普通配置包保留配置引用。按确认对象读写并回报逐项提交结果。页面按结果刷新，重试仅处理未完成项。验收覆盖缺失凭据、损坏设置区段、第二个仓储写入失败及用户取消。[已确认的导入职责](../../modules/core/responsibilities.md#24-普通配置包的导入预检与部分写入) | |
| 将 `~/.ssh/config` 解析为待导入主机档案，将 `known_hosts` 解析为对应端点的待导入指纹。预览标明新增主机及指纹冲突。确认前保留原档案和信任记录，按用户确认的项目写入各自仓储。 | |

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
| 按新档案 ID 保存副本，原档案保留已有引用。只删除 Application 复核通过的档案并回报实际提交结果。持久化稳定组 ID 并兼容旧组名。空组重开仍存在。读取设置时区分初次无文件、可迁移数据、损坏及未知版本。 |  |
| 按主机档案持久化最近连接的摘要，记录开始时间、持续时长及最终结果。验证重启后查询仍归属原档案，记录内容限于摘要，排除终端输入和输出。 | |
| 按稳定 ID 保存前置代理配置，各主机档案只保存引用。验收重启后 A、B 仍引用同一条代理，编辑保存一次即可为两台主机的新连接提供更新后的配置。[前置代理范围](network.md#前置代理与跳板路径组合) | |

### 并行确认同一服务器指纹

JsonHostKeyTrustStore 提供 FindAsync 和 SaveAsync。读取到提示用户之间，另一条连接可以先更新同一端点。City.Security 的当前应用主体无法表示 SSH 端点的原始比对依据。 [信任仓库](../../../src/AtomSSH.Infrastructure/HostKeys/JsonHostKeyTrustStore.cs) · [决议 7](../../modules/core/responsibilities.md#7-ssh-服务端主机指纹与信任确认)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 持久化提交时在同一次更新内核对主机名、端口及原记录。两个提示基于 F1，先提交 F2 后第二次按旧依据写 F3 必须返回冲突，取消确认后重启仍读到 F2。 |  |

2026-11-26 已验证两个仓库实例同时确认同一端点。文件写入锁内核对用户见到的原记录，提交成功返回实际保存的记录，冲突方收到包含最新记录的比对结果。重新开库后读取到先成功提交的指纹。[持久化回归](../../../tests/AtomSSH.Infrastructure.Tests/InfrastructureModuleTests.cs)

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

## 2026-11-26 主机删除与引用

同一数据目录的实例使用限当前系统用户访问的本机命名管道查询引用。实例在受理相关操作时登记，由操作系统文件句柄标识其存活状态。每个正在删除的主机另持独占文件锁。目录中的标记文件为空，活动引用按请求从所属进程读取。其他实例退出后系统释放句柄，下次查询可清理失效登记。存活实例应答超时会阻止删除。监控配置在写锁内替换或移除指定面板；网络节点在库存写锁内确认所属空间仍存在。[本机实例实现](../../../src/AtomSSH.Infrastructure/Profiles/LocalProfileReferencePeers.cs) · [面板仓储](../../../src/AtomSSH.Infrastructure/Monitoring/JsonMonitorPanelStore.cs) · [网络库存](../../../src/AtomSSH.Infrastructure/NetworkInventory/JsonNetworkInventoryStore.cs)

主机档案、代理资产和主机的前置代理绑定同存于第二版 `profiles.json`。本机各写入进程在同一文件锁内读取最新内容，通过替换文件提交。旧版分开的 `profiles.json` 和 `proxies.json` 可直接读取，第一次成功写入时升级。迁移保留其他主机使用的绑定，清理已不存在主机的旧绑定。发现无法读取的数据或未知版本会返回配置错误。两个独立子进程用例分别在等待写锁时及收到提交回执后终止写入进程，重新打开仓储核对目标主机、共享代理及两份绑定。[存储格式与迁移](../../../src/AtomSSH.Infrastructure/Profiles/JsonHostCatalog.cs) · [旧格式与写入故障](../../../tests/AtomSSH.Infrastructure.Tests/InfrastructureModuleTests.cs) · [进程终止回归](../../../tests/AtomSSH.Infrastructure.Tests/HostCatalogCrashTests.cs)

主机仓储在同一 JSON 写锁内校验跳板引用并写入档案。整批导入同时校验该批主机，允许依赖档案出现在跳板前。两个仓储实例同时建引用和删跳板时，回归验证最终文件中每条跳板引用都可解析。[仓储](../../../src/AtomSSH.Infrastructure/Profiles/JsonSshProfileRepository.cs) · [并发回归](../../../tests/AtomSSH.Infrastructure.Tests/InfrastructureModuleTests.cs)

## 2026-11-24 首版实施与回归

每个保险库使用独立随机数据密钥，默认由平台安全存储保管。启用主密码后使用带盐 PBKDF2 和 AES-GCM 包裹数据密钥。更改密码、回收旧密钥和确认重建有明确的持久化顺序。主机档案和服务器信任独立保存。

代理和主机引用在一次 JSON 更新中保存。传输状态的比较更新和执行进程的文件租约用于重启恢复与多实例并行。诊断日志写入时间、动作、操作 ID 与错误分类。保存日志目录前检查可写性。[保险库](../../../src/AtomSSH.Infrastructure/Credentials/VaultSecretProtector.cs) · [传输状态](../../../src/AtomSSH.Infrastructure/Transfers/JsonTransferStores.cs) · [本地日志](../../../src/AtomSSH.Infrastructure/Configuration/LocalDiagnosticLog.cs)

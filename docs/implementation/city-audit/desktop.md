# AtomSSH.Desktop × AtomUI.City 审计

> **工程建议，待整体评审。** Host 与模块目录生成已有自动化验收。MVVM、Routing、Presentation、EventBus 和 Localization 的 GUI 接入方式待整体评审。 [工程职责](../../modules/presentation/responsibilities.md) · [七模块主矩阵](../city-migration-matrix.md#7-主矩阵)
>
> 审计基线：AtomUI.City `7f273ea9b9c2f022b9d4116b1af163641fe0dd9e`。

Desktop 是生产组合根，采用 Avalonia 和 AtomUI 实现界面。现有 City Host 已验证模块目录生成、生产服务解析、启停及失败回滚，既有解决方案测试基线为 **70/70**。GUI 建议采用 City 的 MVVM、Routing 和 Presentation。 [Host 验收](../desktop-city-core.md) · [界面设计稿](../../design/atomssh/)

## 工作台、路由与视图激活

City 提供 ViewModel 激活、UI 命令、生成式视图注册和 `RouteOutlet`。导航协调合同使用提交回执在视图加载失败时请求路由恢复。规则和根视图由 Desktop 定义，终端操作继续调用 Application。 [City MVVM 合同](../../../external/AtomUI.City/docs/modules/mvvm/api-contracts.md) · [City Presentation 合同](../../../external/AtomUI.City/docs/modules/presentation/api-contracts.md) · [Desktop 导航](../../modules/presentation/navigation.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 定义工作台、功能页、终端标签与 ViewModel 的所有权，采用显式页面路由和生成的视图映射。验收覆盖快速切换、页面加载失败后的状态恢复、订阅释放及暂离工作台后回到原有会话。 | |

## 窗口确认与应用退出

City `WindowSession` 提供普通关闭确认和窗口释放合同，Host 或操作系统关闭有独立语义。完整退出涉及 Session 和 Transfer 的业务收尾，由 Desktop 组合根接到已评审的业务合同。 [City 窗口生命周期](../../../external/AtomUI.City/docs/modules/presentation/lifecycle.md) · [Session 收尾](session.md#整应用退出) · [Transfer 收尾](transfer.md#入队取消与退出)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 定义何时确认退出、何时停止新操作并等待业务收尾。使用实际窗口验证确认取消、确认退出、快速重复关闭和 OS 关闭时的资源释放。 | |

## 跨平台验收

AtomSSH 的产品定位为跨平台，首版平台清单仍待总体评审。当前 City Presentation 正式运行时验收覆盖 Windows，Linux 和 macOS 属于仅构建的实验性支持。 [产品定位](../../product/features.md) · [City 平台支持合同](../../../external/AtomUI.City/docs/modules/presentation/compatibility.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 明确首版发布平台。对每个目标平台验证真实窗口、导航、弹窗和退出，关联对应的安全存储适配。 | 若纳入 Linux 或 macOS 发布，补齐相应平台的运行时验收证据。按实际结果记录并处置兼容问题。 |

主机与设置同步、队列展示使用 Application 的只读入口。依赖 `OwnerWrite` 的投影接入见 [City State 写入隔离主记录](application.md#city-state-写入隔离)。文案资源和视图注册拟分别采用 Localization/Build 与 Generators，语种发布范围另行裁决。

## 双栏 SFTP 浏览和刷新

设计稿的本地栏和远端栏各有焦点、选择、排序和目录，远端栏跟随激活的 SFTP 标签。Application 的浏览接口按 profile 和路径发起查询。City MVVM 可以管理界面命令生命周期，但线程调度和取消后的结果归属仍需按标签与栏位明确。 [传输中心交互说明](../../design/atomssh/03-transfer-center.html) · [SFTP 用例](../../../src/AtomSSH.Application/Sftp/SftpAppService.cs) · [City MVVM 命令合同](../../../external/AtomUI.City/docs/modules/mvvm/api-contracts.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| Desktop 按 SFTP 标签、主机、栏位、目录与请求识别结果。已确认的操作固定目标，切换后到达的旧结果仍归原目录。双栏排序、拖放和快捷键的验收随产品待定范围。 | |

## 托盘保活与设置生效

设置设计稿描述托盘保活、开机自启、语言切换及即改即存。当前设置模型只有主题、默认编码和日志目录。托盘保活涉及窗口生命周期与应用 Host 生命周期的分离。City 可承接窗口与视图的关闭和恢复时机，托盘入口和产品设置需要按平台明确。 [设置交互说明](../../design/atomssh/04-settings.html) · [设置模型](../../../src/AtomSSH.Core/Settings/ApplicationSettings.cs) · [City 窗口生命周期](../../../external/AtomUI.City/docs/modules/presentation/lifecycle.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 按已定顺序确定新通道的有效编码、字体、字号、主题和回看行数，已有通道保留原设置，区分关闭窗口、最小化到托盘与退出应用。若支持保活，验证恢复窗口后能够重新订阅最新状态，且用户主动退出仍完整收尾。语言切换与开机自启按首版范围和平台单独验收。 | |

## 监控与诊断范围

首版面向已启用监控的 Linux 主机。当前 Network 提供 TCP 可达性诊断，Session 的公开终端合同以交互式通道为主。City State 可用于展示投影，采集、阈值判断和离线恢复属于 AtomSSH。[监控交互说明](../../design/atomssh/05-monitor.html) · [产品范围](../../product/features.md#16-主机监控) · [当前运行时端口](../../../src/AtomSSH.Core/Ports/RuntimePorts.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 通过 Application 展示已启用主机的采集结果，后台连接和非交互采集由 Session 执行。Desktop 分别展示网络、认证和指标结果，保留样本时间及本次运行的告警与恢复事件。[Core 职责清单第 25 项](../../modules/core/responsibilities.md#25-linux-主机监控的采集授权与告警) | |

## City 能力逐项核对

[City 合同、源码与测试](../city-migration-matrix.md#逐模块核对依据)

| City 能力 | 矩阵结论 | 在本模块的适用范围 |
| --- | --- | --- |
| Core | 已 | Host 初始化、失败回滚及生成目录启动已有测试。接上真实窗口关闭和显式退出的业务收尾仍待实施。 |
| Mvvm、Routing、Presentation | 拟用 | 页面激活管理查询和订阅，路由维护页面位置，Presentation 管理窗口、视图生成映射和导航提交回执。终端和文件传输的所有权见相应业务模块。 |
| State | 拟适 | 工作区消费 Application 的查询与只读投影。应用共享投影的 OwnerWrite 隔离仍为上游阻塞，窗口私有的选择和焦点留在当前窗口。 |
| EventBus、Localization | 拟用 | 提交后的通知触发按 ID 刷新。展示文案和转换后的错误文本由资源键查找，语言切换的产品范围保持待定。 |
| Generators | 已 | Desktop 项目以分析器接入，模块目录已有验收。新增的视图注册仍须验证生成清单及窗口导航。 |
| Build（含 Build.Tasks）、Testing | 拟适 | 资源经 MSBuild 的 Build targets 调起内部任务。City.Testing 的调度器与路由宿主适用于测试工程。真实窗口和 OS 关窗按目标平台验收。 |
| Data、Security、PluginSystem、Cli、Templates | 拟否 | 八个页面调用本地 Application 用例，SSH 握手和凭据确认使用业务端口。当前八页及已建立的工程没有运行时插件或脚手架场景。 |

### 01 工作台与终端标签

核对 Mvvm、Routing、Presentation。Host 可启动，生产入口随后 StopAsync。建议由 WindowSession 持有工作区视图模型，页面导航使用 RouteOutlet。切离 RouteOutlet 可以释放原页面视图，窗口内的工作区保留标签上下文，远端通道继续按 Session 的实际占用管理。[窗口内父子视图所有权](../../../external/AtomUI.City/docs/decisions/0011-presentation-root-child-ownership.md) · [Outlet 替换测试](../../../external/AtomUI.City/tests/AtomUI.City.Presentation.Tests/RouteOutletTests.cs) [设计 01](../../design/atomssh/01-terminal-workbench.html)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 为工作区保留标签、所选通道和焦点。页面离开只退订视图，返回后恢复原终端。关闭仍在建连的标签取消对应尝试，晚到结果不能覆盖新标签。若采用分屏，输入只发往发起时的通道。 |  |

### 02 主机库与批量操作

核对 Mvvm、Routing、State。State 适合展示筛选和经 Application 提供的已提交摘要，删除的决定取自提交时复核的结果。 [设计 02](../../design/atomssh/02-host-manager.html)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 固定选择的档案 ID，展示逐台连接状态及删除预检。A 已在上传时保留并显示阻塞，B 可删时仅从列表移除删除成功的 B。分组层级按建议范围处理。 |  |

### 03 文件浏览与全局队列

核对 Mvvm、State、EventBus。一次目录读取归属于标签、主机、目录和请求。任务受理后的生命周期见 Transfer，队列返回页面可重新订阅。 [设计 03](../../design/atomssh/03-transfer-center.html)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 快速切换目录丢弃旧请求对当前视图的更新。上传、下载以发起时的两端和策略提交。全局队列离页后再打开，仍按任务 ID 展示真实字节、交付状态及重试资格。 |  |

### 04 设置、文案和窗口关闭

核对 Presentation、Localization、Build、Build.Tasks。界面上的候选设置需遵循产品的生效范围。Build.Tasks 编译 RESX，Localization 在运行时查资源，应用主题与 SSH 编码分别处理。 [设计 04](../../design/atomssh/04-settings.html)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 保存失败时保留输入，已打开窗口继续用旧主题。明确退出先确认再请求 Host 收尾。普通关窗可走确认，OS 发起的关闭按不可拒绝路径收尾。调用者取消 CloseAsync 的等待后，须按窗口实际关闭结果更新状态。[WindowSession](../../../external/AtomUI.City/src/AtomUI.City.Presentation/WindowSession.cs)若采纳托盘保活，恢复窗口后重新取得当前投影。 |  |

### 05 监控面板与事件

核对 State、EventBus、Mvvm。面板订阅按窗口释放。Application 持有本次运行的采样与事件。对共享只读投影沿用同一隔离处置。 [设计 05](../../design/atomssh/05-monitor.html)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 分开显示网络、授权与指标结果，标明最后有效时间。打开面板不触发未启用主机登录，退出视图不停止仍获授权的采集。再次进入时显示实际的近期点和事件。 |  |

### 06 钥匙串与主机指纹确认

核对 Mvvm、Presentation、Security。表单和风险确认拟由窗口会话承载。SSH 身份比对由 Session 与信任仓库提供，City.Security 管理的应用身份在此无采用理由。 [设计 06](../../design/atomssh/06-keychain.html)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 列表只绑定安全摘要。确认框固定本次尝试、节点、端点及新旧指纹。等待确认期间信任记录改变则重新展示，取消保留原记录。主密码保险库的交互保留首版待定。 |  |

### 07 候选路径与代理草稿

核对 Mvvm、Routing、Presentation。页面路由只定位界面，Network 返回候选及 TCP 观测，Session 返回实际协议阶段。代理资产及草稿测试的首版范围待定。 [设计 07](../../design/atomssh/07-proxy.html)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 选定候选后将选择随同本次操作交回用例。若提供代理草稿测试，编辑表单后旧结果保留原输入归属，不能将本次草稿结果发布为已保存配置的状态。 |  |

### 08 端口转发的规则和实例

核对 Mvvm、EventBus、State。规则保存和运行状态分别查询。工作台卡片如纳入，与管理页读取同一规则的实际实例。 [设计 08](../../design/atomssh/08-portforward.html)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 分开展示规则保存结果、绑定的连接和监听结果。两次启动请求只对应一个实例。端口被占时保留规则及原因，手动停止后原连接重连仍保持停止。 |  |

### 跨页发送命令片段

Mvvm 命令和 Presentation 预览可以取得用户决定，最终文本与目标通道属于 Application 用例。 [决议 21](../../modules/core/responsibilities.md#21-命令片段的填入与执行)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 固定发起时的目标通道。多行文本在本机预览，取消时不发生写入，切换标签不改目标。已关闭的目标显示失败，普通单行默认填入。 |  |

### 配置包导入预览与导出

Mvvm 组织表单、EventBus 通知成功项刷新，导入范围由逐项回执确定。 [决议 24](../../modules/core/responsibilities.md#24-普通配置包的导入预检与部分写入)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 确认前展示冲突、缺失凭据及可选处置。中途某项失败时仍显示已写入、失败和未处理项。普通配置包导出显示所含配置与凭据引用。 |  |

### 远端到远端复制的确认与定位

用例固定源、目标和策略。一次复制在全局队列使用一个任务 ID。现有设计稿尚未指定操作入口位置，保留为归属 Desktop 的评审事项。 [决议 15](../../modules/core/responsibilities.md#15-远端到远端复制的本机流式中转)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 确认时展示两台主机和完整路径。目标改名时展示最终落点，目标端提交不明时显示待核实。用户可从任务行区分源端读取失败和目标提交失败。 |  |

## 冻结职责与场景记录

下表回查本模块在 Core 逐项决议中承担的职责。模块自身的分工与评审状态见页首的工程职责清单。

| 参与的 Core 决议 | 本模块的审计记录 |
| --- | --- |
| [决议 1](../../modules/core/responsibilities.md#1-ssh-主机档案的数据校验)、[决议 2](../../modules/core/responsibilities.md#2-主机分组的身份与档案归属)、[决议 3](../../modules/core/responsibilities.md#3-主机档案的复制与引用)、[决议 4](../../modules/core/responsibilities.md#4-删除主机档案时的引用检查)、[决议 5](../../modules/core/responsibilities.md#5-主机可达性快照与周期刷新)、[决议 14](../../modules/core/responsibilities.md#14-传输任务的当前状态与主机删除保护) | [主机摘要、分组、选中范围及删除保护](#02-主机库与批量操作) |
| [决议 6](../../modules/core/responsibilities.md#6-路径预览与单次连接采用的路径)、[决议 9](../../modules/core/responsibilities.md#9-ssh-连接与远端终端通道的归属)、[决议 10](../../modules/core/responsibilities.md#10-关闭最后一个终端标签后的连接释放)、[决议 11](../../modules/core/responsibilities.md#11-连接尝试的标识取消与重试) | [拓扑、尝试、分屏与连接占用](#01-工作台与终端标签) |
| [决议 7](../../modules/core/responsibilities.md#7-ssh-服务端主机指纹与信任确认)、[决议 8](../../modules/core/responsibilities.md#8-登录凭据的引用与单次认证使用期限)、[决议 20](../../modules/core/responsibilities.md#20-主机详情中的本地登录凭据可用性) | [本地就绪摘要与单次信任决定](#06-钥匙串与主机指纹确认) |
| [决议 12](../../modules/core/responsibilities.md#12-sftp-传输队列的任务受理与逐任务取消)、[决议 16](../../modules/core/responsibilities.md#16-sftp-文件浏览与操作的目标归属)、[决议 17](../../modules/core/responsibilities.md#17-传输中断后的手动重试与交付核实) | [请求归属、取消与重试](#03-文件浏览与全局队列) |
| [决议 18](../../modules/core/responsibilities.md#18-多条连接路径的选择与跳板校验)、[决议 23](../../modules/core/responsibilities.md#23-连接诊断的节点阶段与实际结果) | [选路及实际诊断阶段](#07-候选路径与代理草稿) |
| [决议 19](../../modules/core/responsibilities.md#19-端口转发规则的本地复用与运行归属) | [规则、运行归属和失败原因](#08-端口转发的规则和实例) |
| [决议 21](../../modules/core/responsibilities.md#21-命令片段的填入与执行) | [预览与目标通道](#跨页发送命令片段) |
| [决议 22](../../modules/core/responsibilities.md#22-设置的生效时机与终端默认值) | [保存反馈及生效范围](#04-设置文案和窗口关闭) |
| [决议 24](../../modules/core/responsibilities.md#24-普通配置包的导入预检与部分写入) | [确认范围与实际提交](#配置包导入预览与导出) |
| [决议 25](../../modules/core/responsibilities.md#25-linux-主机监控的采集授权与告警) | [显示本次运行实际观测和不可用原因](#05-监控面板与事件) |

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
| **主窗口侧栏（已定稿）。** 新窗口以 160 DIP 展开，顶部并列显示应用 Logo 和 AtomSSH 名称。主菜单依次为工作台、主机、监控、钥匙串、代理、端口转发、设置。底部固定向左收起按钮。点击后侧栏变为 52 DIP 宽，顶部只显示 Logo，中间七个入口只显示图标，底部变为向右展开按钮。Logo、菜单图标和底部箭头的水平中心须落在同一条竖线上，选中底色左右留白对称。 | |
| Desktop 使用同一个 AtomUI 内联菜单处理两种状态。折叠与展开只改变侧栏占宽，内容区随之伸缩，当前页面、选中项、表单输入和终端会话继续保留。图标提供随界面语言切换的悬停提示，支持键盘导航与切换侧栏。折叠状态由当前窗口持有。验收包含 100% 和 125% 渲染、浅色和深色、七个入口及连续切换。 | |
| 收起和展开时，侧栏左边缘固定。菜单实际宽度驱动侧栏右边缘、分隔线和内容区同步移动。Logo、七个菜单图标和底部箭头的水平中心全程距左边缘 26 DIP。品牌名称和菜单文案固定起点、保持单行，随宽度逐步显露或收起。使用 AtomUI 菜单的动画时长，中途反向从当时宽度继续。在 100% 与 125% 缩放下逐帧验收，图标中心横向偏移不超过 1 个物理像素。 | |
| 折叠时，指针停在任一菜单行 350 毫秒后，在行右侧显示 AtomUI 主题气泡。箭头指向行中央，间隔 6 DIP，以 12 DIP 单行展示当前语言的菜单名称。移到下一行重新计时，移开或展开侧栏即关闭菜单提示。底部箭头在两种状态均提供同款气泡，文案随操作变为“收起侧栏”或“展开侧栏”。 | |

Windows x64 已自动验证折叠菜单提示。指针事件用例覆盖快速划过、逐行停留、移向底部按钮及展开时关闭。原生窗口另行打开气泡并核对实际位置，分别生成浅色中文“设置”和深色英文“Settings”截图。[窗口回归](../../../tests/AtomSSH.Desktop.Tests/HostLibraryWindowTests.cs)

菜单项与底部按钮的气泡从各自的无障碍名称读取文案。指针停留期间切换语言，已显示的气泡同步更新。鼠标从底部按钮移入已展开的菜单时，底部气泡随之关闭。Windows 原生窗口已核对浅色中文与深色英文的气泡外观和位置。使用 Skia 绘制的无界面窗口另行通过了指针移入、换行、移出及展开关闭的回归。[主窗口侧栏](../../../src/AtomSSH.Desktop/Hosts/HostLibraryWindow.axaml) · [交互用例](../../../tests/AtomSSH.Desktop.Tests/HostLibraryWindowTests.cs)

2026-11-26 主窗口已接入十条 City 生成式路由。七个侧栏入口、主机页的导入和工作台中的命令片段、传输队列共用窗口的 `primary` 出口。每个窗口独立持有 `IRouter`、页面实例与页面 ViewModel。工作台持有终端和 SFTP 标签，切换功能页时保留连接、标签和浏览路径。队列在工作台停靠区与独立队列页之间移动时使用同一个控件。[路由清单](../../../src/AtomSSH.Desktop/Hosts/WorkspaceRoutes.cs) · [窗口与出口](../../../src/AtomSSH.Desktop/Hosts/HostLibraryWindow.Navigation.cs)

页面所需的设置、钥匙串信任记录、网络配置、转发规则、队列或命令片段读取失败时，City 协调器使用提交回执恢复路由。窗口保留原页与抽屉，恢复侧栏选中项，并在顶部显示加载错误。自动回归通过设置文件损坏验证了提交回执恢复、同一出口条目与未保存的主机草稿，另覆盖连续点击两个菜单以及从导入、片段和队列页返回。窗口关闭时先释放工作台标签，待 City 窗口和出口完成清理后释放窗口服务作用域。[窗口回归](../../../tests/AtomSSH.Desktop.Tests/HostLibraryWindowTests.cs) · [City 导航与视图提交](../../../external/AtomUI.City/docs/API/reference/presentation/routing.md)

## 窗口确认与应用退出

City `WindowSession` 提供普通关闭确认和窗口释放合同，Host 或操作系统关闭有独立语义。完整退出涉及 Session 和 Transfer 的业务收尾，由 Desktop 组合根接到已评审的业务合同。 [City 窗口生命周期](../../../external/AtomUI.City/docs/modules/presentation/lifecycle.md) · [Session 收尾](session.md#整应用退出) · [Transfer 收尾](transfer.md#入队取消与退出)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 用户关闭最后一个窗口且全局队列有运行中或排队任务时，展示两类任务的数量，并提供“继续传输”和“确认退出”。等待选择期间保持窗口和传输。“继续传输”撤销关闭，“确认退出”才请求 Host 协调收尾。用真实窗口验证两种选择、快速重复关闭和 OS 关闭的独立路径。 | |

## 跨平台验收

已确认 Windows、macOS、Linux 为首版发布平台，三端均采用 City.Presentation。平台运行时验收由 AtomSSH 负责。 [产品定位](../../product/features.md) · [City 平台支持合同](../../../external/AtomUI.City/docs/modules/presentation/compatibility.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 在 GitHub CI/CD 并行构建三个平台的产物。分别在各平台实际验证窗口、导航、弹窗和退出，以及保存凭据、重启后重新取用的结果。[跨平台凭据验收](infrastructure.md#跨平台安全存储) | |

主机与设置同步、队列展示使用 Application 的只读入口。窗口按现有公开 API 订阅已提交的状态。文案资源和视图注册拟分别采用 Localization/Build 与 Generators，首版提供简体中文和英文。

2026-11-24 在 Windows 上以 .NET 10 Release 配置生成了 `win-x64`、`linux-x64` 和 `osx-arm64` 三份依赖框架的发布产物，核对了各自的本机可执行文件格式。Windows 原生窗口与回环 SSH/SFTP 验收见下文。Linux、macOS 上的实际窗口、系统钥匙串及三端人工交互仍待验收。

## 双栏 SFTP 浏览和刷新

设计稿的本地栏和远端栏各有焦点、选择、排序和目录，远端栏跟随激活的 SFTP 标签。Application 的浏览接口按 profile 和路径发起查询。City MVVM 可以管理界面命令生命周期，但线程调度和取消后的结果归属仍需按标签与栏位明确。 [传输中心交互说明](../../design/atomssh/03-transfer-center.html) · [SFTP 用例](../../../src/AtomSSH.Application/Sftp/SftpAppService.cs) · [City MVVM 命令合同](../../../external/AtomUI.City/docs/modules/mvvm/api-contracts.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 从终端打开 SFTP 时，入口说明将单独建立连接，提交发起终端的主机档案与所选路径。关闭任一标签后另一侧继续工作。Desktop 按 SFTP 标签、主机、栏位、目录与请求识别结果。已确认的操作固定目标，切换后到达的旧结果仍归原目录。从本机文件拖到远端目录时上传，反向拖到本机目录时下载。与按钮共用任务提交、冲突策略与全局队列，任务行显示最终目标。双栏排序及快捷键范围另议。 | |
| 显示远端当前目录所在文件系统的可用容量，切换挂载点时更新。服务器未提供容量时显示“容量不可用”，仍允许浏览和传输。 | |

2026-11-24 Windows 原生窗口自动验收覆盖主机库与已连接终端的 SFTP 入口、独立认证、工作目录恢复、关闭终端后刷新和最后一个标签关闭。双栏分别从本机文件系统、远端 SFTP 读取目录。本记录只覆盖上述操作，三平台人工验收单独登记。[窗口场景测试](../../../tests/AtomSSH.Desktop.Tests/HostLibraryWindowTests.cs)

## 托盘保活与设置生效

首版提供显式“最小化到托盘”入口，用户选择后隐藏窗口并保持应用 Host 运行。点击托盘图标恢复原工作区。登录操作系统后自动启动 AtomSSH 本轮不考虑。当前设置模型包含主题、默认编码、日志目录、传输并发上限、同名冲突策略及每条新 SSH 连接的指纹确认选项。[设置交互说明](../../design/atomssh/04-settings.html) · [设置模型](../../../src/AtomSSH.Core/Settings/ApplicationSettings.cs) · [City 窗口生命周期](../../../external/AtomUI.City/docs/modules/presentation/lifecycle.md)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 在三端验证最小化到托盘后 SSH 会话可用、在途传输继续、转发仍能访问。点击托盘图标后回到原工作区并取得最新进度。有传输时点击最后一个窗口的关闭按钮，仍执行[退出确认](#窗口确认与应用退出)。 | |
| 按已定顺序确定新通道的有效编码、字体、字号、主题和回看行数，已有通道保留原设置。 | |

2026-11-26 可从“设置 → 终端”设置全局偏好，或在主机编辑器展开“终端偏好”只覆盖部分字段。当前分屏的会话信息显示每项值及来源。窗口回归在同一 SSH 连接上保留原 UTF-8 深色终端，再打开 ISO-8859-1 浅色分屏。服务端分别收到 `café` 的两种编码，两个分屏都正确呈现回显。从片段页确认发送的 `déjà` 只出现在选中的分屏。[窗口回归](../../../tests/AtomSSH.Desktop.Tests/HostLibraryWindowTests.cs) · [终端适配](../../../src/AtomSSH.Desktop/Terminal/TerminalTab.axaml.cs)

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
| State | 拟适 | 工作区消费 Application 的查询与只读投影。页面释放自己的订阅，窗口私有的选择和焦点留在当前窗口。 |
| EventBus、Localization | 拟用 | 提交后的通知触发按 ID 刷新。展示文案和转换后的错误文本由资源键查找，首版支持简体中文和英文。 |
| Generators | 已 | Desktop 项目以分析器接入，模块目录已有验收。新增的视图注册仍须验证生成清单及窗口导航。 |
| Build（含 Build.Tasks）、Testing | 拟适 | 资源经 MSBuild 的 Build targets 调起内部任务。City.Testing 的调度器与路由宿主适用于测试工程。真实窗口和 OS 关窗按目标平台验收。 |
| Data、Security、PluginSystem、Cli、Templates | 拟否 | 八个页面调用本地 Application 用例，SSH 握手和凭据确认使用业务端口。当前八页及已建立的工程没有运行时插件或脚手架场景。 |

### 01 工作台与终端标签

核对 Mvvm、Routing、Presentation。Host 可启动，生产入口随后 StopAsync。建议由 WindowSession 持有工作区视图模型，页面导航使用 RouteOutlet。切离 RouteOutlet 可以释放原页面视图，窗口内的工作区保留标签上下文，远端通道继续按 Session 的实际占用管理。[窗口内父子视图所有权](../../../external/AtomUI.City/docs/decisions/0011-presentation-root-child-ownership.md) · [Outlet 替换测试](../../../external/AtomUI.City/tests/AtomUI.City.Presentation.Tests/RouteOutletTests.cs) [设计 01](../../design/atomssh/01-terminal-workbench.html)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 为工作区保留标签、所选通道和焦点。页面离开只退订视图，返回后恢复原终端。关闭仍在建连的标签取消对应尝试，晚到结果不能覆盖新标签。同一标签支持同主机分屏，输入发往当前分屏的通道，拓扑与转发信息对应本标签的连接。另一台主机在独立标签中打开。 |  |
| “选择即复制”默认关闭，默认状态下使用快捷键或右键菜单复制。启用后选区文本自动进入剪贴板。右键菜单保留“保存为命令片段”。 | |
| 展开“连接详情”显示 Session 提供的实际路径、连接时长、服务端指纹及可取得的协商算法。同一连接的分屏显示相同详情。[工作台基准](../../product/features.md#工作台交互) | |
| 在“快速连接”中填写主机、端口和用户名，打开临时终端，沿用平常的认证与指纹提示。提供显式“保存为主机”操作。全局命令面板（`Ctrl+K`）本轮暂缓。[快速连接用例](application.md#终端用例) | |

### 02 主机库与批量操作

2026-11-26 Windows x64 与 Ubuntu x64（WSL2/X11）原生窗口验证了五份主机档案同时打开。原有终端保留会话，两份档案分别等待私钥口令，一份自动登录，一份等待首次确认主机指纹。再次提交同一批档案会激活原标签。取消其中一台、只重试其中一台、切换到已登录终端输入命令，均只影响所选目标。在“每次询问”下，两台主机可以同时等待核对指纹，各自在本标签批准或取消。非当前标签也显示“连接中”“待确认”或“已断开”。[五主机窗口验收](../../../tests/AtomSSH.Desktop.Tests/HostLibraryWindowTests.Batch.cs) · [打开请求](application.md#单台重复打开与批量逐台连接)

2026-11-26 Windows 原生窗口验收（`Automated`）。从主机页“更多”打开批量操作，勾选被用作跳板且有转发规则的档案和一份可删档案。预检同时显示依赖档案与规则的标识，确认按钮显示可删数量 1。提交后列表仅移除获准档案。单个档案的详情也使用同一预检及删除时复核的结果。[窗口用例](../../../tests/AtomSSH.Desktop.Tests/HostLibraryWindowTests.cs)

Windows 与 Ubuntu（WSL2/X11）原生窗口均验证了两个主机共用前置代理时的删除重试。写入失败后，界面报告错误，两份档案及绑定均可重新读取。排除写入故障后再次预检、确认，只移除获准主机及其绑定。[窗口故障回归](../../../tests/AtomSSH.Desktop.Tests/HostLibraryWindowTests.cs)

批量删除通过预检后，若另一实例打开目标主机的 SFTP 浏览，点击确认会保留主机，并列出 SFTP 类型及浏览标识。若其他存活实例无法答复，界面按当前语言提示检查其他实例后重试，并隐藏确认按钮。对端进程结束后可重新预检。[窗口复核](../../../tests/AtomSSH.Desktop.Tests/HostLibraryWindowTests.cs) · [独立进程夹具](../../../tests/AtomSSH.Desktop.Tests/ProfilePeerWorker.cs)

Windows x64 与 Ubuntu x64（WSL2/X11）原生窗口自动验收通过。用真实回环主机建立终端、打开独立 SFTP 浏览并启动已保存的随会话转发。在主机卡片详情点击删除，界面逐项显示会话、浏览器、保存的规则和运行实例，保留档案。返回原 SFTP 标签后，工作目录仍为原目录。[主机页窗口回归](../../../tests/AtomSSH.Desktop.Tests/HostLibraryWindowTests.cs)

**首批施工记录（2026-11-24，Automated）。** 主窗口在 Avalonia 初始化后接入 City Presentation 的窗口会话。主机页通过 Application 保存并查询档案，编辑抽屉可以选择已有凭据，也可以在钥匙串中创建密码条目后继续填写主机。简体中文和英文文案经 City Localization 加载。Windows 原生窗口自动化已验证端口填错保留输入、新建密码凭据、保存主机、关闭窗口，以及在同一数据目录重建宿主后恢复档案和解析原凭据。此测试在独立临时目录运行。三端人工交互验收仍待执行。[主窗口](../../../src/AtomSSH.Desktop/Hosts/HostLibraryWindow.axaml) · [窗口验收用例](../../../tests/AtomSSH.Desktop.Tests/HostLibraryWindowTests.cs)

核对 Mvvm、Routing、State。State 适合展示筛选和经 Application 提供的已提交摘要，删除的决定取自提交时复核的结果。 [设计 02](../../design/atomssh/02-host-manager.html)

Windows 正式可执行入口已单独启动并正常关窗，退出码为 0。关窗后先在仍可用的 Avalonia UI 线程上完成 City Host 和 Presentation 收尾，再结束桌面消息循环。[正式入口](../../../src/AtomSSH.Desktop/Program.cs) · [原生进程回归](../../../tests/AtomSSH.Desktop.Tests/DesktopHostTests.cs)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 固定选择的档案 ID，展示逐台连接状态及删除预检。A 已在上传时保留并显示阻塞，B 可删时仅从列表移除删除成功的 B。 |  |
| 主机详情按档案展示最近连接的开始时间、持续时长和最终结果，重新启动后仍可查。[主机档案与状态](../../product/features.md#主机档案与状态口径) | |

### 03 文件浏览与全局队列

核对 Mvvm、State、EventBus。一次目录读取归属于标签、主机、目录和请求。任务受理后的生命周期见 Transfer，队列返回页面可重新订阅。 [设计 03](../../design/atomssh/03-transfer-center.html)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 快速切换目录丢弃旧请求对当前视图的更新。上传、下载以发起时的两端和策略提交。全局队列离页后再打开，仍按任务 ID 展示真实字节、交付状态及重试资格。 |  |
| 在全局队列顶部提供“全部暂停”按钮，队列暂停后切换为“全部恢复”。两项操作覆盖所有会话。“全部恢复”也作用于此前在任务行单独暂停的任务。按 Transfer 的实际结果展示继续传输的进度、等待名额的任务和已中断任务的手动重试入口。[暂停与恢复验收](transfer.md#暂停重连与续传范围) | |
| 排队和传输中的任务行提供“暂停”，任务实际暂停后切换为“恢复”。点击本行“恢复”时，若名额已满，显示“等待并发名额”。取得名额并实际传输后再更新该行的进度。[单项调度验收](transfer.md#暂停重连与续传范围) | |
| 在全局队列提供“清除已完成”，一键清理所有会话的成功记录。清理后按实际结果刷新，保留其余任务行。发生同名冲突并自动改名时，任务行显示最终文件名。[历史清理验收](transfer.md#重启查询重试和主机删除共用结果) | |
| 用户关闭有活动传输的 SFTP 标签时直接关闭。提示关联的后台任务数并提供可点击的“查看队列”，任务继续运行。关闭最后一个应用窗口仍按[退出确认](#窗口确认与应用退出)处理。 | |

### 04 设置、文案和窗口关闭

核对 Presentation、Localization、Build、Build.Tasks。界面上的候选设置需遵循产品的生效范围。Build.Tasks 编译 RESX，Localization 在运行时查资源，应用主题与 SSH 编码分别处理。 [设计 04](../../design/atomssh/04-settings.html)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 保存失败时保留输入，已打开窗口继续用旧主题。明确退出先确认再请求 Host 收尾。有传输时关闭最后一个窗口遵循[退出确认](#窗口确认与应用退出)。OS 发起的关闭按不可拒绝路径收尾。调用者取消 CloseAsync 的等待后，须按窗口实际关闭结果更新状态。[WindowSession](../../../external/AtomUI.City/src/AtomUI.City.Presentation/WindowSession.cs) |  |
| 在“设置 → SFTP 与传输”展示并保存全局传输并发上限，默认 4 项。队列和状态栏从 Transfer 的实际运行数展示并发占用，调低设置后仍显示正在传输的全部任务。[调度与验收](transfer.md#全局传输并发上限) | |
| 在“设置 → SFTP 与传输”提供默认同名文件处理策略，初始为“自动改名”，另可选“覆盖”或“遇到同名时报错”。任务提交时展示当前默认值，用户可对本次任务单独选择。[提交与重试验收](transfer.md#目标文件提交与失败恢复) | |
| 验收简体中文、英文系统环境下的首次启动，以及在设置中手动切换两种语言。检查已有页面的界面文案切换，原终端继续按通道编码显示远端输出。 | |
| 语言、主题和并发上限在用户完成选择后立即保存，成功后更新运行状态。主机、代理、转发规则的多字段表单由“保存”提交。验收保存失败保留输入，运行中继续使用上次成功值。[设置生效与保存](../../product/features.md#设置项的生效与保存) | |

### 05 监控面板与事件

核对 State、EventBus、Mvvm。面板订阅按窗口释放。Application 持有本次运行的采样与事件。面板通过 Application 读取或订阅共享快照。 [设计 05](../../design/atomssh/05-monitor.html)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 分开显示网络、授权与指标结果，标明最后有效时间。打开面板不触发未启用主机登录，退出视图不停止仍获授权的采集。再次进入时显示实际的近期点和事件。 |  |
| 同一主机出现在两个面板时，两边展示各自范围内的共享样本和告警。暂停一个面板后另一个继续更新。[采集所有权](application.md#显式启用的-linux-监控与事件) | |

### 06 钥匙串与主机指纹确认

核对 Mvvm、Presentation、Security。表单和风险确认拟由窗口会话承载。SSH 身份比对由 Session 与信任仓库提供，City.Security 管理的应用身份在此无采用理由。 [设计 06](../../design/atomssh/06-keychain.html)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 列表只绑定安全摘要。确认框固定本次尝试、节点、端点及新旧指纹。等待确认期间信任记录改变则重新展示，取消保留原记录。 |  |
| 设置页提供“首次信任”（默认）和“每次询问”。两种模式遇到变化均展示新旧指纹，同主机终端分屏沿用已认证连接，新建 SFTP 时按所选模式校验指纹。[Host Key 信任用例](application.md#host-key-信任) | |
| 认证需要私钥口令时允许重输或取消。“将此私钥口令保存到钥匙串”默认未勾选，主动勾选才加密持久化。取消仅结束当前连接尝试。[私钥口令范围](../../product/features.md#凭据可用性与主机身份) | |
| 导入私钥先预览算法和对应公钥的 SHA256 指纹，标明“用户密钥指纹”。如解析需要口令先提示输入。用户选择重建钥匙串时，确认界面列明将清除的凭据范围及受影响主机，再交付重建请求。[重建与保留的数据](infrastructure.md#钥匙串保险库的产品边界) | |
| 主密码设置默认关闭。开启后可调整空闲锁定时长（默认 15 分钟）。用户在 AtomSSH 中的操作更新计时，后台监控和传输不续时。锁定后仍可浏览主机、回到已认证终端。需要重新取用凭据时才展示解锁提示。验收切回既有终端和断线重连两条路径。[凭据保护](infrastructure.md#钥匙串保险库的产品边界) | |

2026-11-26 窗口用例在终端核对期间向同一端点写入另一条信任记录。用户第一次确认后原位看到目标主机、端点及更新后的新旧指纹，再次确认后才建立终端。另在独立 SFTP 的逐连接确认期间删除记录，窗口重新显示首次信任提示。取消后原有终端分屏继续可用，已删除的信任记录也保持为空。[原生窗口回归](../../../tests/AtomSSH.Desktop.Tests/HostLibraryWindowTests.cs)

2026-11-26 Windows 原生窗口和 Ubuntu（WSL2/X11）从钥匙串导入加密 PKCS#8 私钥后，分别用其打开终端和独立 SFTP。首次连接先核对服务器指纹，再输入私钥口令。输错可重输，勾选状态在下一次输入时恢复为关闭。取消 SFTP 认证后原终端仍在线。仅本次使用的口令在重新打开钥匙串后仍为空，主动勾选后主机详情显示已就绪。重新启动应用服务后，同一主机凭原引用成功完成公钥认证。后台遇到仍需输入的口令时返回可识别的原因。[口令对话框](../../../src/AtomSSH.Desktop/Hosts/DesktopSecretInteraction.cs) · [完整窗口流程](../../../tests/AtomSSH.Desktop.Tests/HostLibraryWindowTests.cs)

### 07 候选路径与代理草稿

核对 Mvvm、Routing、Presentation。页面路由只定位界面，Network 返回候选及 TCP 观测，Session 返回实际协议阶段。首版代理页提供 SOCKS5 和 HTTP CONNECT 配置的保存与测试，SOCKS4 暂缓。 [设计 07](../../design/atomssh/07-proxy.html)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 允许多台主机选择同一项已保存的代理，编辑一次后供后续新连接使用。测试显示当次代理握手成功、耗时或失败原因，回执对应发起测试时的输入。路径选择随本次操作交给 Application。[路径规划与验收](network.md#前置代理与跳板路径组合) | |
| 删除前列出引用此代理的主机，可替换代理、明确解除引用或取消，展示待提交的主机和路径变化。[代理删除用例](application.md#候选路径代理测试和转发启停) | |

### 08 端口转发的规则和实例

核对 Mvvm、EventBus、State。规则保存和运行状态分别查询。工作台按当前会话展示转发卡片，与管理页读取同一规则的实际实例。 [设计 08](../../design/atomssh/08-portforward.html)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 分开展示规则保存结果、绑定的连接和监听结果。两次启动请求只对应一个实例。端口被占时保留规则及原因，手动停止后原连接重连仍保持停止。 |  |
| 在终端工作台侧栏启停当前会话的规则。停止后保留标为“已停止”的卡片，用户可原地重新启动。在侧栏和管理页分别操作，两个入口均按同一实例的实际状态更新。 | |
| 在常驻规则上提供“随 AtomSSH 启动”开关，默认关闭。程序启动后逐条展示实际状态。若一条规则需要解锁钥匙串或确认主机指纹，在该规则显示等待原因和相应操作入口。[启动编排](application.md#候选路径代理测试和转发启停) | |

### 跨页发送命令片段

Mvvm 命令和 Presentation 预览可以取得用户决定，最终文本与目标通道属于 Application 用例。 [决议 21](../../modules/core/responsibilities.md#21-命令片段的填入与执行)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 固定发起时的目标通道。多行文本在本机预览，取消时不发生写入，切换标签不改目标。已关闭的目标显示失败，普通单行默认填入。 |  |
| 终端选区的右键菜单提供“保存为命令片段”。打开本地可编辑预览，允许移除提示符、输出或敏感参数，命名后保存。验收保存只创建片段，原通道没有新增输入或执行。 | |

### 配置包导入预览与导出

Mvvm 组织表单、EventBus 通知成功项刷新，导入范围由逐项回执确定。 [决议 24](../../modules/core/responsibilities.md#24-普通配置包的导入预检与部分写入)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 确认前展示冲突、缺失凭据及可选处置。中途某项失败时仍显示已写入、失败和未处理项。普通配置包导出显示所含配置与凭据引用。 |  |
| 从主机库导入 OpenSSH 时，按来源预览拟新增的主机和已知指纹冲突，再由用户确认。取消预览后仍显示原记录。[外部格式与写入](infrastructure.md#导入预览校验与部分提交) | |

### 远端到远端复制的确认与定位

首版入口已确认。用户在 SFTP 远端文件列表中右键点击源文件，选择“复制到其他主机…”。弹窗沿用该文件的源主机和完整路径，由用户选择目标主机及目标目录。确认前展示两端主机、完整文件路径和同名文件处理策略。用户确认后，Application 按所选源、目标和策略提交一条全局传输任务，用户可在队列查看进度或取消。[远端复制产品约定](../../product/features.md#远端复制与队列) · [决议 15](../../modules/core/responsibilities.md#15-远端到远端复制的本机流式中转)

| AtomSSH 需要补齐 | AtomUI.City 需要补齐 |
| --- | --- |
| 验收在 A 上选中一个文件后右键点击另一个文件，弹窗以右键点击的文件为源。取消弹窗时队列保持原样，确认复制到 B 后只出现一项任务。目标改名时展示最终落点，目标端提交不明时显示待核实。用户可从任务行区分源端读取失败和目标提交失败。 |  |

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

## 2026-11-24 首版实施与回归

主机详情提供 SSH、独立 SFTP、凭据状态、服务器信任、探测和连接历史。工作台按通道接收片段操作，转发侧栏和管理页共享同一规则视图。列表展示运行实例实际采用的监听与目标，同一主机多个在线会话可明确选择。SFTP 双栏各自排序，队列支持逐项控制与核实交付。

监控面板、代理、保险库、配置包和 OpenSSH 导入均从主窗口进入。设置页可调整主题、语言、终端默认值、日志目录和传输参数。托盘可恢复原工作区。GitHub 工作流并行构建三平台，自包含产物随附 .NET 运行时。[主窗口](../../../src/AtomSSH.Desktop/Hosts/HostLibraryWindow.axaml) · [发布流程](../../../.github/workflows/desktop.yml)

Windows x64 和 Ubuntu x64 已从最终归档解压并运行原生主窗口。Ubuntu 在隔离的 D-Bus 与系统钥匙串下通过主机库重启及回环业务联调。macOS arm64 完成归档检查，原生运行与三端人工视觉验收另行登记。[平台与证据](../city-migration-matrix.md#2026-11-24-首版实施与发布验收)

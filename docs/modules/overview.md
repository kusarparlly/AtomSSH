# AtomSSH 模块文档索引

> 文档状态：阶段性冻结
>
> 冻结时间：2026-06-16
>
> 冻结范围：当前文档定义的模块边界、依赖关系、目录规划或实现约束
>
> 变更规则：实现阶段不得随意修改本文件；如需调整模块边界，必须同步更新对应模块文档。

本文件是 AtomSSH 模块文档导航页，也是模块边界速查表。修改代码前必须先判断改动属于哪个模块。

## 1. 模块总览

| 模块 | 文档 | 物理项目 | 核心职责 |
| --- | --- | --- | --- |
| Core | `core/overview.md` | `AtomSSH.Core` | 产品内核，定义模型、值对象、端口、错误和能力。 |
| Application | `application/overview.md` | `AtomSSH.Application` | 用户用例编排。 |
| Network | `network/overview.md` | `AtomSSH.Network` | 基于 Core 网络模型提供连接路径规划和诊断实现。 |
| Session | `session/overview.md` | `AtomSSH.Session` | SSH 连接、认证、PTY、channel、端口转发运行时。 |
| Transfer | `transfer/overview.md` | `AtomSSH.Transfer` | SFTP 传输队列、任务、进度和历史。 |
| Infrastructure | `infrastructure/overview.md` | `AtomSSH.Infrastructure` | 配置、凭据、known hosts、日志、本地持久化。 |
| Presentation | `presentation/overview.md` | `AtomSSH.Desktop` | Avalonia / AtomUI UI、ViewModel、导航、弹窗和组合根。 |

## 2. 依赖摘要

```text
AtomSSH.Desktop
  -> AtomSSH.Application
  -> AtomSSH.Network
  -> AtomSSH.Session
  -> AtomSSH.Transfer
  -> AtomSSH.Infrastructure
  -> AtomSSH.Core

AtomSSH.Application -> AtomSSH.Core
AtomSSH.Network -> AtomSSH.Core
AtomSSH.Session -> AtomSSH.Core
AtomSSH.Transfer -> AtomSSH.Core
AtomSSH.Infrastructure -> AtomSSH.Core
```

## 3. AI 修改代码强约束

- 不得在 Core 中加入 Avalonia、AtomUI、SSH 协议库、终端控件、日志、配置读写或文件 IO。
- 不得在 ViewModel 中直接调用 Network planner、Session Runtime、Transfer Runtime、Infrastructure store、Core 底层端口或具体 SSH client。
- 不得让 SSH 协议库对象、SFTP DTO、原始 exception 穿透到 Core / Application / Presentation。
- 不得把凭据明文写入普通配置、日志、错误详情或测试输出。
- 不得在 Application 或 Transfer 中定义跨模块稳定端口；优先放入 Core。
- 不得让 Network 直接创建 SSH 会话、SFTP channel 或 Transfer worker。
- 不得让 Transfer 依赖 Application。
- 不得让 Session 依赖 Application 或 Desktop。
- 不得把所有服务注册成 Singleton。

## 4. 常见任务路由

| 任务 | 应修改模块 |
| --- | --- |
| 新增会话、主机、路径、错误、能力、凭据引用模型 | Core |
| 新增保存会话、打开终端、连接测试、SFTP 浏览、创建转发等用户流程 | Application |
| 新增 VPC 网段、内网目标、跳板机、代理链等稳定模型 | Core |
| 新增连接路径规划、网络可达性诊断规则 | Network |
| 新增 SSH 连接、认证、PTY、channel、host key、port forward runtime | Session |
| 新增 SFTP 上传下载、远端到远端中转、队列、进度、取消、重试、历史 | Transfer |
| 新增配置、凭据保护、known hosts、日志、配置包读取与逐项持久化 | Infrastructure |
| 配置包全量预检、逐项覆盖决策、提交前复核和结果汇总 | Application |
| 新增窗口、页面、ViewModel、图标、样式、弹窗、导航 | Presentation |
| 调整依赖关系或项目拆分 | Architecture 文档和对应模块文档 |

## 5. 文档维护规则

- 新增模块时，必须新增对应模块文档，并更新本文件。
- 调整模块职责时，必须同步更新本文件和对应模块文档。
- 新增重要业务对象时，先判断是否属于 Core。
- 新增页面先从产品清单和 Desktop 职责确认业务目标，再用已有[界面设计稿](../design/atomssh/)核对交互。已确认能力缺少图面入口时，记录待明确的入口位置。
- 文档与实现不一致时，先按产品清单和七模块职责核对目标，分别更新派生设计或实现缺口。

## 6. 七模块工程职责清单

**整体评审入口。** 从一项业务出发，可在[十二类业务能力与七模块分工表](../product/features.md#15-产品到工程的总映射)横向查看主责和协作方。从一个模块出发，可从下表进入职责清单，核对它接收什么、负责哪些数据或资源、向谁交付，以及用户能观察到什么结果。

| 工程职责 | 在 Core 清单中参与的场景编号 | 评审重点 |
| --- | --- | --- |
| [Core](core/responsibilities.md) | 1–25 | 已逐项确认的业务规则、标识、结果与端口。每项附现状和验收例。 |
| [Application](application/responsibilities.md) | 1、2、3、4、5、6、7、9、10、11、12、14、15、16、17、18、19、20、21、22、23、24、25 | 用户操作如何变成用例，如何固定目标和确认范围。第 1–3 项已确认，第 4–5 项为评审建议。 |
| [Infrastructure](infrastructure/responsibilities.md) | 1、2、3、4、6、7、8、12、14、17、19、20、22、24、25 | 哪些数据落盘，哪个操作算提交，写入失败或重启后能读回什么。 |
| [Network](network/responsibilities.md) | 1、5、6、15、18、23、25 | 如何选择连接路径，以及一次探测实际验证了哪一段。 |
| [Session](session/responsibilities.md) | 1、4、5、6、7、8、9、10、11、12、13、15、16、17、19、20、21、22、23、25 | 谁持有 SSH 连接、通道和监听器，何时释放，以及失败影响哪次操作。 |
| [Transfer](transfer/responsibilities.md) | 4、12、13、14、15、17、22 | 任务何时被队列接管，如何单独取消，谁确认文件交付和任务终态。 |
| [Desktop](presentation/responsibilities.md) | 1、2、3、4、5、6、7、8、9、10、11、12、14、16、17、18、19、20、21、22、23、24、25 | 八个页面及跨页操作怎样确定目标、呈现结果和释放视图订阅。 |

工程缺口与完成状态分别见[需求实现缺口](../implementation/requirement-gaps.md)和[实际验收记录](../implementation/acceptance-log.md)。

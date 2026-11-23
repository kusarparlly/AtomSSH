# AtomSSH 文档总览

> **业务与工程职责基线已冻结。** 2026-06-16 完成阶段性冻结，2026-11-23 锁定本轮唯一事实来源。
>
> [产品功能能力清单](product/features.md)和[七模块工程职责清单](modules/overview.md#6-七模块工程职责清单)共同构成唯一事实来源。冻结保留各条目已有的评审状态和版本范围。
>
> `docs/` 中仅 City 主矩阵和七份模块专项矩阵开放编辑。其余文档及设计资产全部冻结，包括本总纲、架构与模块设计、需求缺口、路线图、验收记录、HTML 设计稿、配图和图标。[八份开放编辑的矩阵文件](implementation/city-migration-matrix.md#模块审计)
>
> 技术审计如发现方案需要变更冻结条目，在所属模块的专项矩阵中记录所涉条目、冲突与影响。只有项目负责人明确解冻相应条目后，才可修订该条目。

AtomSSH 是一款基于 Avalonia 和 AtomUI 的 SSH 终端管理应用。本文档目录用于在正式编码前冻结软件架构、模块边界、依赖方向、生命周期和第一版 UI 结构。

AtomSSH 的设计参考成熟 SSH 管理软件的常见能力：

- MobaXterm：会话管理、标签终端、图形 SFTP、SSH gateway、SSH tunnels、多服务器执行、宏、密码管理。
- SecureCRT：SSH2 认证、凭据管理、端口转发、动态 SOCKS、Host Key 管理、终端仿真、滚屏、日志、命令窗口、批量会话编辑、导入导出、标签会话。

AtomSSH 的产品主线是 SSH 管理工具。它必须优先具备成熟 SSH 客户端的核心能力：会话管理、终端、SFTP、跳板机、端口转发、凭据与安全、日志、导入导出、批量管理等。所有特色能力都必须服务于 SSH 运维效率，不能把产品方向带成网络控制面、云管平台或 VPN 客户端。

在这个前提下，AtomSSH 需要加入少量有辨识度的运维增强能力：云 VPC 内网、跳板机、连接路径规划和多主机文件中转。AtomSSH 不做云网络控制台；它只把这些网络入口转化为更方便的 SSH 连接、SFTP 传输和路径诊断能力。

## 1. 文档结构

```text
docs/
  overview.md
  product/
    features.md

  architecture/
    overview.md
    lifecycle.md
    technology-selection.md
  modules/
    overview.md               # 七模块职责清单索引
    core/
    application/
    network/
    session/
    transfer/
    infrastructure/
    presentation/
  design/
    atomssh/
      icon/
  implementation/
    roadmap.md
    requirement-gaps.md
```

## 2. 推荐阅读顺序

业务设计有两项基准。[产品功能能力清单](product/features.md)确定用户行为、业务结果和版本范围，[七模块职责清单](modules/overview.md#6-七模块工程职责清单)确定模型、资源、状态及验收分别由谁负责。逐项阅读时保留“已确认”“建议，待整体评审”“首版待定”和“延后”的原有状态。

1. [产品功能能力清单](product/features.md)
2. [七模块工程职责清单](modules/overview.md#6-七模块工程职责清单)
3. `docs/architecture/overview.md`
4. `docs/architecture/lifecycle.md`
5. `docs/architecture/technology-selection.md`
6. `docs/implementation/roadmap.md`
7. 目标模块下的具体设计文档
8. 如果涉及桌面界面，再查看 [AtomSSH 界面设计稿](design/atomssh/)。应用图标位于 [icon 目录](design/atomssh/icon/)。

[需求实现缺口](implementation/requirement-gaps.md)记录代码与两项基准的差距。界面图与 HTML 附注用于定位交互，图中的按钮、示例和尺寸须结合对应产品章节理解。路线图、City 矩阵与验收记录分别说明施工顺序、框架适配和当时实际验证的结果。

## 3. 第一版产品边界

第一版必须覆盖：

- SSH 会话配置、分组、连接测试和打开终端。
- 密码、私钥、键盘交互等基础认证建模。
- Host Key 首次信任、变更拦截和 known hosts 存储边界。
- 多标签终端、断开、关闭、重连、基础终端主题和滚屏设置。
- SFTP 远程浏览、上传、下载、删除、刷新。
- 本地端口转发、远程端口转发、动态 SOCKS 转发的配置模型和基础运行实例。
- 跳板机 / ProxyJump 建模，支持通过堡垒机或内网入口连接目标机器。
- 选择源文件和目标主机，查看一项 LocalRelay 复制任务的进度、交付结果和错误。
- 凭据加密存储、日志脱敏、错误详情脱敏。
- 为显式启用的 Linux 主机后台采集指标，展示实时面板、近期趋势以及本次运行的告警与恢复事件。

第一版明确延后：

- 完整的第三方 SSH 工具迁移适配和加密凭据换机迁移。
- SFTP 目录递归传输、远程文件预览、搜索和压缩。
- 完整脚本引擎、宏录制回放、多会话广播命令。
- 批量编辑主机档案、云同步和团队共享。
- 复杂策略路由和自动拓扑发现。
- 远端命令复制、rsync 增量同步和自动选择传递路径。
- 高级终端仿真兼容矩阵和会话录像。

产品非目标包括云管平台、VPN 客户端、堡垒机审计、第三方云网络控制面管理、企业集中策略与团队资产平台，以及 RDP、VNC、Telnet、Serial 等多协议远程工具。[产品定位](product/features.md#1-产品定位)

## 4. 实现前置规则

- 先写设计文档，再写工程骨架。
- 先建立 Core 契约，再接 SSH 协议库或终端控件。
- 有 dotnet 官方标准库时优先使用官方标准库；官方库缺失关键能力时，再通过模块边界引入社区库。
- 先打通 fake session / fake SFTP 链路，再连接真实 SSH。
- ViewModel 只能调用 Application 用例，不能直接使用 Network planner、Session Runtime、Transfer Runtime、Core 底层端口、SSH client、SFTP client、文件存储或凭据存储。
- Core 不能依赖 Avalonia、AtomUI、SSH.NET、Terminal 控件、日志库、文件系统或配置实现。
- 档案与普通配置包可以携带凭据引用。密码、私钥正文及口令受到加密保护，普通配置、日志、错误详情和测试输出只使用所需的非敏感信息。

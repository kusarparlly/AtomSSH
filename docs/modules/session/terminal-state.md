# AtomSSH.Session 终端状态设计

> 文档状态：阶段性冻结
>
> 冻结时间：2026-06-16
>
> 冻结范围：当前文档定义的终端通道状态和 UI 边界
>
> 变更规则：调整终端状态传播方式时必须同步更新本文档。

## 1. 终端通道

终端通道表达：

- 标准输入写入。
- 标准输出读取。
- 窗口尺寸变化。
- 退出状态。
- 与该终端关联的 SSH 连接标识。

终端通道不能暴露具体 SSH 协议库 channel 类型。

## 2. UI 边界

Desktop 可以使用终端控件渲染字节流或字符流，但终端控件对象不能进入 Session 或 Core。

ViewModel 按工作位置持有以下数据。

- 建连中的尝试 ID、成功后的连接实例 ID，以及对应终端通道的 ID。
- 连接与终端通道各自的状态快照，输入、输出和尺寸变化均按目标通道关联。
- 当前标题。
- 错误展示状态。

## 3. 状态快照

连接尝试和 SSH 连接报告握手、认证、取消、断开等阶段。终端通道另行报告就绪、Shell 退出或 I/O 失败，工作台据此决定该通道能否接受输入。以下为连接侧的状态示例。

- Connecting
- VerifyingHostKey
- Authenticating
- Connected
- Disconnecting
- Disconnected
- Failed

状态变化必须可供 Application 查询或订阅，但第一版不把 IObservable 作为主公共 API。

# AtomSSH.Presentation 依赖注入设计

> 文档状态：阶段性冻结
>
> 冻结时间：2026-06-16
>
> 冻结范围：当前文档定义的 Desktop 组合根和 DI 边界
>
> 变更规则：调整 Desktop 组合根时必须同步更新本文档。

Desktop 是唯一生产组合根。

`AtomSSHDesktopModule` 通过 City 生成的模块目录接入 `ApplicationHost`。模块在 `ConfigureServices` 中调用现有生产注册入口，Host 构建时启用服务和作用域验证。启动检查复用 Infrastructure 的数据目录与 Application 的设置查询。窗口生命周期由后续 Presentation 接入 City Host。

允许：

- 调用 `AddAtomSSHApplication()`。
- 调用 `AddAtomSSHNetwork()`。
- 调用 `AddAtomSSHSession()`。
- 调用 `AddAtomSSHTransfer()`。
- 调用 `AddAtomSSHInfrastructure()`。
- 注册 ViewModel、ViewFactory、DialogService、NavigationService。

禁止：

- 在内层模块构建 ServiceProvider。
- 把 ViewModel 注入 Core、Application、Session、Transfer 或 Infrastructure。
- 把 SSH connection 注册成 Singleton。

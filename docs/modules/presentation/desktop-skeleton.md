# AtomSSH.Desktop 桌面骨架

> 文档状态：阶段性冻结
>
> 冻结时间：2026-06-16
>
> 冻结范围：当前文档定义的 Desktop 壳、主窗口和基础区域职责
>
> Desktop 主窗口按产品范围和模块职责组织，布局参考[终端工作台设计稿](../../design/atomssh/01-terminal-workbench.html)。

Desktop 第一版采用工作台式主界面：

- 顶部 TopBar。
- 左侧 Navigation Tree。
- 中间 Terminal Workspace / Content Area。
- 工作台承载终端和 SFTP 标签。可选侧栏显示当前对象的详情。
- 底部状态栏的全局汇总指标及跨页展示范围首版待定。

主窗口只负责承载区域，不直接执行业务流程。

启动失败时，Desktop 可以显示最小错误界面，但不能进入正常 Shell。

# Desktop × CITY-CORE

## 决策

`AtomSSH.Desktop` 直接采用 City `ApplicationHost`，作为唯一生产组合根。City `AUC-CORE-001`、`002`、`004`、`006` 和 `008` 提供宿主构建、启停回滚、模块注册、诊断和生成的模块目录。子模块固定在 `7f273ea9b9c2f022b9d4116b1af163641fe0dd9e`。设计合同见 [City Core 功能](../../external/AtomUI.City/docs/modules/core/features.md) 和 [City Core 生命周期](../../external/AtomUI.City/docs/modules/core/lifecycle.md)。

`AtomSSHDesktopModule` 通过 `[ApplicationModule]` 加入生成的模块目录。`Engineering × CITY-GENERATORS` 的本次使用范围是 Desktop 模块目录，分析器以源码项目引用接入。Desktop 按 `net10.0` 构建。City 独立构建基线由子模块的 `global.json` 定义。

Desktop 向 Host 注册五个现有生产模块，启用 DI 构建和作用域校验。启动检查调用 `AtomSshDataDirectory.EnsureCreated()` 和 `SettingsAppService`，配置错误以脱敏摘要返回。Host 配置键 `AtomSSH:DataDirectory` 可指定数据目录，独立进程验收使用此键隔离到临时目录。各内层模块的项目依赖仍由架构文档定义。

## 生命周期边界

此阶段的 Desktop 可执行入口用于验证生成的模块目录及 Host 启停。窗口接入见 `Desktop × CITY-PRESENTATION`。完整退出时，Host 协调停止受理新操作，并由业务运行时等待传输收尾、释放监听器和连接。Transfer 按实际交付结果确认终态，结果未知时核实目标，已交付但保存失败时修复历史。

## 验收

状态为 `Automated`。验证使用 Windows 和 .NET SDK `10.0.115`，子模块检出与 Git 记录均为上述提交。

- `dotnet build AtomSSH.slnx --no-restore -m:1` 通过，0 个错误。SSH.NET `2025.1.0` 的两项 `NU1903` 警告仍由现有依赖报告。
- `dotnet test AtomSSH.slnx --no-build --no-restore -m:1` 通过，70/70。Desktop 的 5 个测试覆盖生产服务解析、独立进程生成目录启动、正常停止、无效数据目录和损坏设置后的回滚、应用作用域释放与脱敏诊断。
- 通过项目依赖、SSH.NET 边界、运行时反射和 Desktop 凭据输出检查。

# AtomSSH 验收记录

本文档记录 Phase 12 §6 定义的四件套验收命令执行结果与人工审查结论。每轮验收追加一节，不修改历史记录。

## 2026-11-22 · 第 1 轮（重启后补测试）

### 本轮变更

新增 `tests/AtomSSH.Session.Tests/SshNetRealPathTests.cs`（11 个测试），补齐 Phase 12 §2 真实路径覆盖清单缺口：

- 私钥 + passphrase 认证参数构造（BCL 生成加密 PKCS#8 PEM，验证 SSH.NET `PrivateKeyFile` 可解析）。
- 认证兼容性矩阵负例：`PrivateKeyWithPassphrase` profile + 无 passphrase 私钥 → 拒绝；`PrivateKey` profile + 带 passphrase 私钥 → 拒绝。
- 端口转发生命周期边界：空列表查询、未知实例停止幂等、profile 缺失 / 无凭据引用 / JumpHost 路由零跳板机 → 结构化 Validation 错误、不可达目标 → 结构化错误（非原始异常）。
- SFTP 浏览错误边界：list / delete 对不可达目标返回结构化脱敏错误。

### 验收命令结果

| # | 命令 | 结果 |
| --- | --- | --- |
| 1 | `dotnet build AtomSSH.slnx --no-restore -m:1` | 通过，0 错误（警告 12 项，含 SSH.NET 2025.1.0 已知高危漏洞 NU1903 / GHSA-q939-rpr3-3284） |
| 2 | `dotnet test AtomSSH.slnx --no-build` | 通过，65/65（Session 24 / Core 4 / Transfer 9 / Infrastructure 14 / Application 7 / Network 7） |
| 3 | SSH.NET 泄漏扫描（非 Session 模块） | 0 命中 |
| 4 | UI / 反射泄漏扫描（非 Desktop 全模块） | 0 命中 |
| 5 | secret scan（`password|passphrase|private key|token|secret`，src+tests） | 734 命中，人工审查结论：合理 |

### secret scan 人工审查结论

- 命中集中在：测试 fixture（文档明确允许）、凭据端口/存储/脱敏器的合法词汇、注释中的脱敏规则说明。
- 生产源码中 secret 字面量赋值：0 命中。
- `SshProfile` 无 secret 字段（仅认证方式枚举名命中）。
- 仓库无明文 `.json` 配置文件；凭据落盘走 `WindowsDpapiSecretProtector`（DPAPI 加密），且有对应测试断言落盘内容不含明文（`LocalCredentialStorePersistsAndResolves*WithoutPlaintext`）。

### 真实路径覆盖清单状态（Phase 12 §2）

| 清单项 | 状态 |
| --- | --- |
| 密码认证参数构造 | ✅ 已覆盖 |
| 私钥和 passphrase 参数构造 | ✅ 本轮补齐（含兼容性矩阵负例） |
| Host key 未知和变更拦截 | ✅ 已覆盖 |
| Direct / JumpHost route 消费 | ✅ 已覆盖 |
| SFTP 列目录、上传、下载、删除 | ⚠️ 部分：上传/下载走 stub 调度链路；list/delete 错误边界本轮补齐；真实服务器 happy path 属手工验证路径 |
| Local / Remote / Dynamic SOCKS 端口转发生命周期 | ⚠️ 部分：生命周期边界与结构化错误本轮补齐；真实启停属手工验证路径 |
| LocalRelay 远端复制 | ✅ 已覆盖（stub 链路） |
| 网络清单保存、查询和路径规划 | ✅ 已覆盖 |

### 遗留事项

- 真实 SSH 服务器手工验证路径（端口转发启停、SFTP 全操作、跳板机连接内网主机）未执行，需在具备测试服务器时补做并记录。
- SSH.NET 2025.1.0 存在已知高危漏洞（GHSA-q939-rpr3-3284），升级前需按 `technology-selection.md` 规则先更新技术选型文档。
- ProxyJumpChain 结构化未实现错误路径暂无专项测试（实现返回清晰错误，见 Session 模块）；可在下轮补充。

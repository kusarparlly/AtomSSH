# AtomSSH.Infrastructure 凭据与安全

> 文档状态：阶段性冻结
>
> 冻结时间：2026-06-16
>
> 冻结范围：当前文档定义的凭据保存、解析、脱敏和安全边界
>
> 变更规则：调整凭据策略时必须同步更新本文档和 lifecycle 文档。

## 1. 凭据存储

凭据存储实现 Core 的 `ICredentialStore`。第一版可以使用系统安全存储或本地加密文件，但必须保证 secret 不进入普通配置。

## 2. 凭据解析

Infrastructure 按引用向 Session 提供单次认证所需的材料。Session 在认证成功、失败或取消时释放本次 `CredentialLease`，重连时重新获取。Transfer 只消费 Session 提供的文件 I/O。

主机详情按引用查询不含明文的摘要，供 Application 区分条目缺失、材料缺失、类型不匹配、待输入私钥口令及本机已就绪。查询无需解密私钥或密码。若采用可锁定保险库，锁定时先返回需解锁，解锁后再查询条目。文件导入成功后使用库内加密副本。[Core 职责清单第 20 项](../core/responsibilities.md#20-主机详情中的本地登录凭据可用性)

## 3. 脱敏

以下内容必须脱敏：

- password
- passphrase
- private key body
- token
- 完整连接串
- 可能包含用户名和密码的代理 URL

日志、错误详情和测试输出都必须遵守脱敏规则。

## 4. Host Key

known hosts 按端点保存信任决定。用户首次信任或确认指纹变更时，Infrastructure 在写入时核对端点的当前记录是否仍与用户确认时的依据一致。并行确认已改变记录时，向 Application 返回冲突，由其重新交给用户核实。取消确认保留原记录。

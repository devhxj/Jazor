# 发版与版本规则

> 本次发布：[2.7.4（2026-11-27）](../../CHANGELOG.md#jazor-274)，使用 .NET 11 GA。版本变化与预览版迁移说明见 [CHANGELOG](../../CHANGELOG.md)。

> 待发布：[2.7.5 候选版](../../CHANGELOG.md#jazor-275)。NuGet 包公开可用后，同步样例和 Wiki 共用的 `JazorPackageVersion`，再更新文档中的安装版本与下载链接。

> 面向：Jazor 仓库维护者与贡献者。规则适用于所有 NuGet 包的版本决策、发布门禁与 CHANGELOG 记录。

## 版本号语义

所有 NuGet 包 lockstep 使用同一版本号。版本号的唯一来源是 `vMAJOR.MINOR.PATCH` 或带预发布/构建元数据的语义版本 git tag，由发布工作流注入打包脚本；不在 `.csproj` 中手写版本，各项目中的 `0.1.0` 默认值仅是占位。版本通道的决策发生在打 tag 时，commit message 不承载版本决策。

| 通道 | 允许的内容 | 示例 |
| --- | --- | --- |
| `MAJOR` | 破坏公共契约的变更；`1.0.0` 之后唯一允许破坏的通道 | 公共 API 删除或重命名、无回退的产物布局迁移 |
| `MINOR` | 新能力、新的支持面、公共 API 新增；`0.x` 阶段可包含破坏性变更，但必须在 CHANGELOG 标注迁移说明 | 新的 lowering 支持、新绑定组件、新包 |
| `PATCH` | 仅限修复：错误行为纠正、诊断改进、文档、依赖缺陷修复 | 发射输出错误、精度回归、HMR 回归 |

`PATCH` 不承载新的 lowering 能力、绑定组件或公共 API；这些新增进入 `MINOR`。删除、重命名或改变既有契约属于破坏性变更，`0.x` 阶段可进入带迁移说明的 `MINOR`，`1.0.0` 之后进入 `MAJOR`。版本号应让消费者能判断新增能力与升级风险。

## 1.0 正式版契约

`1.0.0` 已于 2026-11-11 发布。当前质量门禁、发布消费者门禁与绑定审计继续作为正式版之后每次发布的验收要求；`1.0.0` 之前的预览版仍按历史章节保留。

正式版后的每次发布仍需完成[当前状态](../04-roadmap/current-status.md)列出的质量门禁、发布消费者门禁与绑定审计，并更新 CHANGELOG；公共 API 冻结与兼容性要求见[1.0 公共 API 冻结审查](./public-api-freeze.md)。

发布候选应先手动运行 `Release Candidate Verification` workflow，或执行 `scripts/csharp/verify-release-candidate.cs`；该入口统一归档 API 兼容性、质量门禁、共享绑定的 XML 文档、包形状和 SPA/SSR consumer 证据。验证通过后进入正式发布工作流。

`1.0.0` 发布之后，通道语义固定为：`MINOR` 承载新增，`PATCH` 承载修复，破坏性变更进入 `MAJOR`。正式 API 基线与兼容性检查继续约束后续发布。

### 1.1.0 工具链迁移例外

维护者明确指定 NodeApi/pnpm 底层工具链重构以 `1.1.0` 发布，C# 编译语义和组件作者面保持不变。移除 Vite/SSR `TaskName`、旧 Deno 配置和锁文件切换仍须按 CHANGELOG 完成迁移；这是一项明确记录的版本规则例外，不把宿主配置变化描述为完全兼容，也不改变后续 MAJOR 规则。

`public-api-baseline.snapshot.md` 保留 1.0.0 冻结结果；`public-api-reviewed-removals.snapshot.md` 只记录这次已审阅的 TaskName 及访问器签名。候选与 CI 通过显式 `--approved-removals` 参数检查，报告继续列出全部删除，任何未审阅删除仍阻断发布。

### 1.2.0 类型语义调整例外

维护者明确指定本轮 ECMAScript 标注与 class/record 调整以 `1.2.0` 发布。普通源码免许可属于新增能力；去除 class 的隐式对象字面量创建、将 `ErrorOptions`、`PropertyDescriptorRef` 与 WebIDL callback literal 改为 record 仍有破坏性影响，必须按 CHANGELOG 迁移。这是单次 MINOR 通道例外，不改变后续 MAJOR 规则，不覆盖冻结 API 基线，也不跳过发布门禁。

### 2.6.0 Jazor 与 Jolt 工具链边界调整例外

维护者指定本次工具链迁移以 2.6.0 发布。移除 `jolt bindings` 及随附的公开生成入口，普通 C# 改由 Jazor SDK 在构建中按使用点投影。依赖旧生成文件或命令的项目应按 [CHANGELOG](../../CHANGELOG.md#jazor-260) 更新构建与公开门面。这是单次 MINOR 例外，后续 MAJOR 规则、冻结基线和发布门禁照常适用。

### 2.7.0 npm 投影参数调整例外

维护者批准以 2.7.0 单次 MINOR 发布移除 `ECMAScriptUndefinedArgumentAttribute` 和 `ECMAScriptUndefinedDefaultAttribute`。重新生成 npm 投影并重编译引用旧标注的类库。手写门面用类型化重载表达不同调用形式，以 JavaScript inline 模板保留固定空位。可省略且没有 C# 默认值的宿主 extern 参数用 `System.Runtime.InteropServices.OptionalAttribute` 表达。迁移步骤见 [CHANGELOG](../../CHANGELOG.md#jazor-270)。冻结基线、后续 MAJOR 规则和发布门禁继续适用。

Jazor 统一管理用户级投影缓存。直接使用 Jolt 编译器的调用方升级时应删除对 `JoltCompileOptions.NpmProjectionCacheDirectory` 的赋值。

### 2.7.1 宿主名称迁移例外

维护者指定这次绑定契约变更以 2.7.1 发布。使用旧空名称截断规则的绑定须迁移到 `[Boundary]` 并重新编译。这是本次 PATCH 的版本例外。详见 [CHANGELOG](../../CHANGELOG.md#jazor-271)。

### 2.7.4 ASP.NET Core SPA 迁移例外

维护者指定从 2.7.2 直接发布 2.7.4，跳过 2.7.3。2.7.2 的公开宿主 API 使用 `AddJazorFrontend` 和 `UseJazorFrontend`。本次将其迁移至 `AddJazorSPA` 和 `UseJazorSPA`，同时移除独立浏览器刷新 API 和旧端点。现有使用者须按 [CHANGELOG](../../CHANGELOG.md#jazor-274) 迁移。这是一次性的 PATCH 例外，后续版本继续执行 MAJOR 规则、冻结基线和发布门禁。

## 发版节奏

- 按语义触发，不按日历：一个完整能力切片完成并通过聚焦回归后发布 `MINOR`；已发布版本发现缺陷时发布 `PATCH`。
- 不为凑节奏拆分版本，同一主题的多个小能力可以合并进同一个 `MINOR`；也不强制"每个工作日一版"。
- 不跳号。若发生手工重置或跳号（例如历史上的 `v0.1.48` → `v0.3.0`），必须在 CHANGELOG 中留一句解释。

## 发版门禁

打 tag 前按改动触及面执行对应门禁；覆盖率与场景数量的具体门槛以[当前状态](../04-roadmap/current-status.md)的门槛表为准：

| 改动触及面 | 本地门禁 |
| --- | --- |
| 所有发布 | `dotnet run --file scripts/csharp/test-dotnet.cs` |
| 编译器、CLR 白名单 | `dotnet run --file scripts/csharp/verify-compiler-coverage.cs` |
| Jolt | `dotnet run --file scripts/csharp/test-dotnet.cs -- --project jolt` |
| Vue 生态绑定包 | `dotnet run --file scripts/csharp/verify-vue-binding-coverage.cs` |
| 绑定 XML 文档 | `dotnet run --file scripts/csharp/verify-binding-documentation.cs -- --no-build --configuration Release` |

相关 PR 与 main 分支变更由 `Quality Gates` 工作流自动执行覆盖率、绑定 contract 和绑定 XML 文档门禁。标签发布和 `workflow_dispatch` 手动发布均对指定发布 ref 执行同一工作流，全部门禁成功后才进入打包流程；任一失败、取消或跳过都会阻止发布任务。覆盖率使用与本地默认命令一致的 Debug 配置，绑定文档门禁在 Release solution build 后检查生成的 XML；各门禁在独立 runner 上运行，失败时其他门禁仍继续采集证据。

每个门禁的 TRX、Cobertura（编译器）、日志和 JSON/Markdown 摘要（适用时）作为 Actions artifact 保留 14 天，关键指标同时写入 job summary。Vue 绑定指标用于公共契约审计。本地使用上表的单文件 C# 命令复现；需要相同日志和摘要时，在仓库根目录运行 `dotnet run --file scripts/csharp/run-quality-gate.cs -- compiler`（或 `vue-bindings`），证据写入 `artifacts/quality/`。CI 从工作流提交读取报告入口，并从指定发布 ref 读取被测源码；手动验证旧标签以该 ref 的交付内容为准。

SPA 与 SSR 发布消费者门禁由发布工作流在上传 NuGet 之前自动执行，本地无需重复运行；工作流门禁失败时不产生公开包。

## CHANGELOG 规则

- 每个版本使用独立的 `### Jazor x.y.z` 章节并标注日期；同一天发布多个版本时分别成节。
- 条目面向用户描述行为变化，不写内部实现流水账；破坏性变更必须写明迁移路径（例如 `AddJazorSSR` → `AddJazorSsr` 一类重命名应指明旧名与新名）。
- 内容在发版准备时写入；已发布版本的勘误以追加条目方式记录。
- 未发布内容放在最新日期下的 `### 未发布 | Unreleased` 小节；发布前整理为中英双语的 `New Features`、`Improvements`、`Bug Fixes`、`Chores` 分类，条目末尾标注 GitHub 贡献者（`by @user`）。
- 中英两部分描述同一组变更，保持条目顺序和分类一致；`scripts/csharp/release-notes.cs` 会直接提取对应版本章节作为 GitHub Release 正文。

具体模板、分类定义、署名要求和发布前检查清单见[发布说明规范](./release-notes-format.md)。

## 发布机制备忘

- 官方发布唯一入口是 `.github/workflows/nuget-publish-ref.yml`：push `v*` tag 或 `workflow_dispatch` 触发，GitHub Actions 持有 trusted publishing 凭据。tag 名去掉 `v` 前缀即为包版本。
- 发布 workflow 在打包前运行 `scripts/csharp/verify-release-notes.cs`，要求目标 tag 在带日期的 `CHANGELOG.md` 中拥有非空版本章节；缺少整理后的章节会阻止发布。
- 本地 `scripts/csharp/publish-nuget.cs` 仅用于打包验证，必须携带 `--skip-push`。
- 不要求、不探测本地 `NUGET_API_KEY`。

## 相关入口

- 质量门槛与验证入口：[当前状态](../04-roadmap/current-status.md)
- 测试与覆盖率命令：[开发与测试](./development-and-testing.md)
- 版本演进记录：仓库根目录 `CHANGELOG.md`

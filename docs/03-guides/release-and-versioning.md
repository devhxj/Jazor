# 发版与版本规则

> 面向：Jazor 仓库维护者与贡献者。规则适用于所有 NuGet 包的版本决策、发布门禁与 CHANGELOG 记录。

## 版本号语义

所有 NuGet 包 lockstep 使用同一版本号。版本号的唯一来源是 `vMAJOR.MINOR.PATCH` 或带预发布/构建元数据的语义版本 git tag，由发布工作流注入打包脚本；不在 `.csproj` 中手写版本。版本通道的决策发生在打 tag 时，commit message 不承载版本决策。

| 通道 | 允许的内容 | 示例 |
| --- | --- | --- |
| `MAJOR` | 破坏公共契约的变更；`1.0.0` 之后唯一允许破坏的通道 | 公共 API 删除或重命名、无回退的产物布局迁移 |
| `MINOR` | 新能力、新的支持面、公共 API 新增；`0.x` 阶段可包含破坏性变更，但必须在 CHANGELOG 标注迁移说明 | 新的 lowering 支持、新绑定组件、新包 |
| `PATCH` | 仅限修复：错误行为纠正、诊断改进、文档、依赖缺陷修复 | 发射输出错误、精度回归、HMR 回归 |

## 发布候选

按[当前状态](../04-roadmap/current-status.md)运行质量门禁与绑定审计。发布候选可运行 `Release Candidate Verification` 工作流，或在候选源码上执行 `scripts/csharp/verify-release-candidate.cs`。验证入口归档 API 兼容性、绑定 XML 文档、包形状与 SPA/SSR 消费者证据。API 比较范围见[公共 API 兼容性](./public-api-freeze.md)。

历次获准的版本通道例外、跳号原因和对应迁移步骤见 [CHANGELOG](../../CHANGELOG.md)。

## 发版节奏

- 按语义触发，不按日历：一个完整能力切片完成并通过聚焦回归后发布 `MINOR`；已发布版本发现缺陷时发布 `PATCH`。
- 不为凑节奏拆分版本，同一主题的多个小能力可以合并进同一个 `MINOR`；也不强制"每个工作日一版"。
- 如果跳过版本号，在 CHANGELOG 中说明原因。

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

按下列顺序保留有内容的分类：

| 中文 | English | 变更 |
| --- | --- | --- |
| 新增功能 | New Features | 新能力、新支持范围或新 API |
| 体验优化 | Improvements | 性能、诊断和工作流改善 |
| 问题修复 | Bug Fixes | 已发布行为的缺陷与回归修复 |
| 其他变更 | Chores | 构建、测试与发布维护 |

在仓库根目录提取发布说明，确认输出对应版本：

```bash
dotnet run --file scripts/csharp/release-notes.cs -- --tag vX.Y.Z --repository devhxj/Jazor
```

## 发布机制备忘

- 官方发布唯一入口是 `.github/workflows/nuget-publish-ref.yml`：push `v*` tag 或 `workflow_dispatch` 触发，GitHub Actions 持有 trusted publishing 凭据。tag 名去掉 `v` 前缀即为包版本。
- 发布 workflow 在打包前运行 `scripts/csharp/verify-release-notes.cs`，要求目标 tag 在带日期的 `CHANGELOG.md` 中拥有非空版本章节；缺少整理后的章节会阻止发布。
- 本地 `scripts/csharp/publish-nuget.cs` 仅用于打包验证，必须携带 `--skip-push`。
- 不要求、不探测本地 `NUGET_API_KEY`。

## 相关入口

- 质量门槛与验证入口：[当前状态](../04-roadmap/current-status.md)
- 测试与覆盖率命令：[开发与测试](./development-and-testing.md)
- 版本演进记录：仓库根目录 `CHANGELOG.md`

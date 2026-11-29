# 当前支持和验证

当前发布版为 [2.7.5](https://github.com/devhxj/Jazor/releases/tag/v2.7.5)，使用 .NET 11 GA。[安装与配置](../03-guides/installation-and-configuration.md) · [版本记录](../../CHANGELOG.md)

## 可以用 Jolt 做什么

- 用 `.jazor` 和 C# 写 Vue 组件。可使用类型化参数、回调、插槽、泛型、表单绑定、DOM 事件和 scoped CSS。
- 在一个 Vite 项目里混用 `.vue` 和 `.jazor`。可以调用 npm 公开导出，或用 `jolt library` 分发组件的 ESM、TypeScript 声明和样式。
- 在 ASP.NET Core 中运行 Vue SPA 或生产 SSR。开发时可使用 Vite 热更新，应用可选择使用路由指令。
- VS Code 和 Visual Studio 提供补全、诊断、导航、改名、格式化和快捷修复。Rider 为 `.jazor` 提供 Jolt 语言服务。

[Jolt 使用指南](../03-guides/jolt-authoring.md) · [Jero 示例](../../samples/Jero/README.md) · [Rider 插件](../../editors/jolt-rider/README.md)

## 可以在 JavaScript 中使用哪些 C#

Jazor 将受支持的 C# 编译为 ECMAScript，保留源码映射。普通 NuGet 包或项目引用可按实际调用编译所需实现。普通 C# 和 `.jazor` 都可以从锁定版本的 TypeScript 声明获取 npm 投影。[类库导入](../03-guides/dotnet-library-import.md) · [npm 投影验收](../02-architecture/npm-projection-coverage.md)

限制取决于代码在运行时需要什么。泛型实参和数组元素类型通常擦除，具体的构造、成员访问和类型检查仍要有运行时实现。Blazor 内置 UI、`IJSRuntime` 字符串互操作和 `StreamRendering` 不在支持范围内。复杂校验、本地化、服务构造和完整浏览历史按具体场景评估。[编译器原则](../../src/Jazor.Compiler/ImplementationPrinciples.md) · [下一阶段](./next-development.md)

## 发布前怎么验证

从仓库根目录执行。覆盖率检查使用 Debug 构建，发布消费者验证使用 Release 产物。

| 验证 | 命令或入口 |
| --- | --- |
| 主测试集 | `dotnet run --file scripts/csharp/test-dotnet.cs` |
| Compiler ≥ 10,000 项通过，行覆盖率 ≥ 98%，分支覆盖率 ≥ 97% | `dotnet run --file scripts/csharp/verify-compiler-coverage.cs` |
| Vue binding 公共契约审计覆盖率 ≥ 90% | `dotnet run --file scripts/csharp/verify-vue-binding-coverage.cs` |
| 绑定 XML 文档 | `dotnet run --file scripts/csharp/verify-binding-documentation.cs` |
| Jolt 语法与编译 | `dotnet run --file scripts/csharp/test-dotnet.cs -- --project jolt` |
| API 兼容、包内容、独立 SPA/SSR 消费者与浏览器 | [候选验证脚本](../../scripts/csharp/verify-release-candidate.cs) |
| Jolt 工具包、语言服务和编辑器插件 | [工具包验收](../../scripts/csharp/verify-jolt-package.cs) · [发布工作流](../../.github/workflows/nuget-publish-ref.yml) |

公开 API 从候选版程序集生成快照，和冻结基线比较。未批准的移除阻断发布。新增能力用 MINOR，修复用 PATCH，破坏性变更用 MAJOR。[版本规则](../03-guides/release-and-versioning.md) · [API 兼容性](../03-guides/public-api-freeze.md)

运行平台以 [NodeApi 工作流](../../.github/workflows/nodeapi-verify.yml)实际执行的矩阵为准。发布报告见[质量门禁](../../.github/workflows/quality-gates.yml)与[发布工作流](../../.github/workflows/nuget-publish-ref.yml)。

# Jazor 文档

用 C# 写浏览器里的代码。要做有按钮、表单和页面的 Vue 应用，从 Jolt 的 `.jazor` 组件开始。要让 JavaScript 调用 C# 写的函数，从 Jazor 的 ES 模块开始。

## 开始使用

用 ASP.NET Core 计数器试一次热更新。你需要本仓库的源码和 [global.json](../global.json) 指定的 .NET SDK。

在 Visual Studio 中打开 [Jolt.AspNetCore.csproj](../samples/Jolt.AspNetCore/Jolt.AspNetCore.csproj)，选择 **Jolt.AspNetCore** 并按 **F5**。也可以在仓库根目录运行以下命令。

```sh
dotnet watch --project samples/Jolt.AspNetCore/Jolt.AspNetCore.csproj --launch-profile Jolt.AspNetCore
```

1. 打开 `http://localhost:5168/portal/frontend/index.html`。单击 **Increment**，页面上的数字变为 `1`。
2. 在 [Counter.jazor](../samples/Jolt.AspNetCore/Counter.jazor) 中把标题 `Jolt counter` 改成 `My counter` 并保存。浏览器里的标题会更新，计数仍是 `1`。

[编写自己的组件](./03-guides/jolt-authoring.md) · [运行完整的 Jero 后台应用](../samples/Jero/README.md)

## 编译 C# 模块

如果已有 JavaScript 应用，可以只把某个 C# 类编译成模块，在浏览器里用 `import` 调用它。[从 C# 类生成第一个 ES 模块](./03-guides/quick-start.md)

## 文档目录

按手头的任务选择下一步。

| 我想…… | 阅读 |
| --- | --- |
| 为项目选包、设置输出目录或发布应用 | [安装与配置](./03-guides/installation-and-configuration.md) |
| 处理 DOM 事件、调用浏览器 API 或使用已有类库 | [浏览器互操作](./03-guides/browser-interop.md) · [导入 .NET 类库](./03-guides/dotnet-library-import.md) |
| 确认某种 C# 写法能否在浏览器运行 | [C# 类型语义](./03-guides/type-semantics.md) · [支持范围](./04-roadmap/current-status.md) |
| 理解实现或参与维护 | [系统概览](./01-overview/README.md) · [架构](./02-architecture/README.md) · [开发与测试](./03-guides/development-and-testing.md) |
| 查阅某个版本改了什么 | [更新日志](../CHANGELOG.md) |
| 了解旧版工具和项目名称的来历 | [项目沿革](./05-history/evolution.md) |

[全部指南](./03-guides/README.md)

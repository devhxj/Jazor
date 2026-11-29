# Jazor

用 C# 写浏览器代码。Jazor 把 C# 类编译成 JavaScript 模块；Jolt 让你用 `.jazor` 组件开发 Vue 页面，在 ASP.NET Core 项目里按 F5 调试。

[English](README.md) · [完整文档](docs/README.md) · [NuGet 包](https://www.nuget.org/packages/Jazor) · [Jazor 2.7.5 发布说明和编辑器下载](https://github.com/devhxj/Jazor/releases/tag/v2.7.5)

## 运行第一个页面

安装 [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0)，然后从本仓库运行 ASP.NET Core 计数器。Visual Studio 用户可以打开 [Jolt.AspNetCore.csproj](samples/Jolt.AspNetCore/Jolt.AspNetCore.csproj)，选择 **Jolt.AspNetCore** 并按 **F5**。在终端中，从仓库根目录运行：

```sh
dotnet watch --project samples/Jolt.AspNetCore/Jolt.AspNetCore.csproj --launch-profile Jolt.AspNetCore
```

打开 `http://localhost:5168/portal/frontend/index.html`，单击 **Increment**。把 [Counter.jazor](samples/Jolt.AspNetCore/Counter.jazor) 中的标题改成 `My counter` 并保存。页面标题会更新，计数仍是 `1`。

## 继续开发

| 你想做什么 | 从这里开始 |
| --- | --- |
| 在组件里传参数、处理事件、调用 npm 包 | [Jolt 组件指南](docs/03-guides/jolt-authoring.md) |
| 在完整的后台应用里调试前后端 | [Jero 示例](samples/Jero/README.md) |
| 让现有 JavaScript 应用调用 C# 方法 | [编译第一个 C# 模块](docs/03-guides/quick-start.md) |
| 引用已有的 .NET 类库或部署应用 | [导入 .NET 类库](docs/03-guides/dotnet-library-import.md) · [安装与配置](docs/03-guides/installation-and-configuration.md) |
| 为 `.jazor` 启用补全和转到定义 | [Visual Studio](editors/jolt-visual-studio/README.md) · [VS Code](editors/jolt/README.md) · [Rider](editors/jolt-rider/README.md) |

## 参与项目

从[开发与测试](docs/03-guides/development-and-testing.md)开始。Jazor 使用 [MIT 许可证](LICENSE.txt)。问题和建议请提交到 [Jazor Issues](https://github.com/devhxj/Jazor/issues)，安全问题请[私下报告](https://github.com/devhxj/Jazor/security/advisories/new)。使用 `.razor` 和 `RenderTreeBuilder` 的旧项目请到 [RazorVue](https://github.com/devhxj/RazorVue/issues)。

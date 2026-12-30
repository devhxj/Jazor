<div align="center">

[![今日诗词](https://v2.jinrishici.com/one.svg?font-size=20&spacing=2&color=Chocolate)](https://v2.jinrishici.com/one.svg?font-size=20&spacing=2&color=Chocolate)

<h1>Jazor</h1>

<p><strong>用 Jazor 将 C# 编译为 ECMAScript 模块，用 Jolt 和 C# 开发 Vue 应用。</strong></p>

<p>
  <a href="https://dotnet.microsoft.com/"><img alt=".NET 11" src="https://img.shields.io/badge/.NET-11-512BD4?logo=dotnet&amp;logoColor=white" /></a>
  <a href="https://www.nuget.org/packages/Jazor"><img alt="NuGet" src="https://img.shields.io/nuget/v/Jazor?logo=nuget&amp;label=NuGet" /></a>
  <a href="https://github.com/devhxj/Jazor/releases/tag/v2.7.7"><img alt="GitHub release" src="https://img.shields.io/github/v/tag/devhxj/Jazor?tag=v2.7.7&amp;display_name=tag&amp;label=release" /></a>
  <a href="LICENSE.txt"><img alt="MITNC-1.1 许可证" src="https://img.shields.io/badge/license-MITNC--1.1-red" /></a>
</p>

<p>
  <a href="docs/04-roadmap/current-status.md"><img alt="至少 10,000 项编译器测试通过" src="https://img.shields.io/badge/compiler%20tests-10%2C000%2B%20passing-2ea44f" /></a>
  <a href="docs/04-roadmap/current-status.md"><img alt="编译器行覆盖率至少 98%" src="https://img.shields.io/badge/compiler%20line%20coverage-98%25%2B-2ea44f" /></a>
  <a href="docs/04-roadmap/current-status.md"><img alt="编译器分支覆盖率至少 97%" src="https://img.shields.io/badge/compiler%20branch%20coverage-97%25%2B-2ea44f" /></a>
</p>

<p><a href="docs/03-guides/quick-start.md">Jazor 快速开始</a> · <a href="docs/03-guides/jolt-authoring.md">Jolt 快速开始</a> · <a href="samples/Jero/README.md">C# SPA 示例</a> · <a href="docs/README.md">文档</a> · <a href="CHANGELOG.md">更新日志</a></p>

<p><a href="README.md">English</a> · <strong>简体中文</strong></p>

</div>

## 用 Jazor 把 C# 编译成 JavaScript 模块

Jazor 是一个 C# 编译器，也是可以直接引用的 .NET SDK。你在 `.cs` 文件里写方法，Jazor 在构建时把受支持的 C# 代码编译成标准 ES 模块。已有的 JavaScript 应用可以直接 `import` 这些方法，浏览器无需加载 .NET 运行时。

Jazor 基于 Roslyn 构建，编译能力也受限于 Roslyn 语义模型所提供的信息。新项目 [SharpJs](https://github.com/devhxj/SharpJs) 直接将 .NET 程序集中的公共中间语言（CIL）编译为 JavaScript。

```csharp
using ECMAScript;

[ECMAScriptModule("features/greetings.js")]
public static class Greetings
{
    public static string Create(string name) => $"Hello, {name}";
}
```

构建后，在生成目录根部的 JavaScript 文件中可以这样调用它。

```js
import { Create } from "./features/greetings.js";

console.log(Create("Ada")); // Hello, Ada
```

只想把一段 C# 逻辑交给前端时，可以单独使用 Jazor。它也能编译引用类库里用到的方法，前提是这些方法依赖的 .NET API 有相应的 JavaScript 实现。[编译第一个模块](docs/03-guides/quick-start.md) · [复用 .NET 类库](docs/03-guides/dotnet-library-import.md)

```sh
dotnet add package Jazor --version 2.7.7
```

## 用 Jolt 和 C# 编写 Vue 组件

Jolt 建立在 Jazor 之上。你在 `.jazor` 文件里写页面模板和 C# 事件处理方法，Jazor 编译其中的 C#，Jolt 把整个文件编译成 Vue 组件。点击下面的按钮时，`Increment` 把 `Count` 加一，Vue 将新值显示在按钮上。

```razor
<button @onclick="@Increment">Count: @Count</button>

@code {
    private int Count;
    private void Increment() => Count++;
}
```

每个 `.jazor` 文件生成一个 ES 模块，默认导出 Vue 组件，公开静态方法和字段以及公开常量生成具名导出。每个挂载的组件实例持有自己的状态。Jolt 读取 npm 包的公开 TypeScript 声明来检查组件用法，并导入包发布的 ESM 导出。 [组件写法](docs/03-guides/jolt-authoring.md)

## 和 Blazor 相比，按钮点击后发生了什么？

Jolt 和 Blazor 都能用 C# 写上面的计数器。两者的区别在于谁执行 `Increment`、谁更新页面，以及你能直接复用哪套组件。

| 比较项 | Jolt | Blazor |
| --- | --- | --- |
| 组件 | `.jazor` 生成 Vue 组件，可以和 `.vue` 混用。 | `.razor` 编译为 .NET Razor 组件，可以直接复用现有的 Blazor 组件库。 |
| 点击按钮 | 浏览器执行由 C# 生成的 JavaScript，Vue 更新计数。 | Interactive Server 通过 SignalR 把事件传到服务器执行；Interactive WebAssembly 在浏览器的 .NET 运行时执行。 |
| 接入现有库 | 例如 Jero 直接使用 Vue Router 和 Element Plus。Jolt 根据 npm 包的 TypeScript 声明检查组件参数。 | C# 代码可调用运行平台支持的 .NET 库；接入 JavaScript 库时可以使用 JS 互操作。 |

已有 Vue 应用、想用 C# 增加页面，可以从 Jolt 开始。已有 Razor 组件库，或希望在服务器上运行组件事件处理方法，可以从 Blazor 开始。Blazor Web App 也支持静态 SSR 和 Interactive Auto。静态 SSR 输出 HTML；Auto 首次使用服务端交互，下载完成后的后续访问可以在浏览器执行。[Jero 示例](samples/Jero/README.md) · [微软文档：Blazor 渲染模式](https://learn.microsoft.com/zh-cn/aspnet/core/blazor/components/render-modes) · [JavaScript 互操作](https://learn.microsoft.com/zh-cn/aspnet/core/blazor/javascript-interoperability/)

## 运行 Jolt 应用

使用 .NET 11 SDK，在 Visual Studio 打开 `samples/Jolt.AspNetCore/Jolt.AspNetCore.csproj`，选择同名启动配置，按 **F5**。在终端也可以从仓库根目录进入项目后运行。

```sh
cd samples/Jolt.AspNetCore
dotnet watch --launch-profile Jolt.AspNetCore
```

打开 `http://localhost:5168/portal/frontend/index.html`，点击计数器，再修改项目根目录下 `Counter.jazor` 中的标题。页面会更新并保留计数。Web 宿主启动由本仓库源码构建的 Jolt 开发服务。Jero 管理应用也支持 F5 和 `dotnet watch`。[计数器项目](samples/Jolt.AspNetCore/README.md) · [Jero 开发说明](samples/Jero/README.md)

### 编辑与构建

| 编辑器 | 扩展 |
| --- | --- |
| VS Code | 在扩展菜单中选择 **Install from VSIX**，安装 `jolt-2.7.7.vsix`。 [VS Code 配置](editors/jolt/README.md) |
| Visual Studio 2026（Windows x64） | 双击 `Jolt.VisualStudio.vsix`，通过 VSIX Installer 安装。 [Visual Studio 配置](editors/jolt-visual-studio/README.md) |
| JetBrains Rider 2026.3 | 在 **Settings → Plugins** 中从磁盘安装 `jolt-rider-2.7.7.zip`。 [Rider 配置](editors/jolt-rider/README.md) |

2.7.7 的编辑器扩展通过同版 .NET 工具启动语言服务。按照上表的编辑器配置安装后，打开示例项目的 `Counter.jazor` 即可使用补全和转到定义。[2.7.7 发布页](https://github.com/devhxj/Jazor/releases/tag/v2.7.7)

在 Web 项目目录运行 `dotnet build` 构建项目，`dotnet publish -c Release` 将宿主、前端入口和生产资源一起发布。[计数器项目的发布目标](samples/Jolt.AspNetCore/Jolt.AspNetCore.csproj)

## 相关文档

| 主题 | 文档 |
| --- | --- |
| SDK 配置、产物模式和 ASP.NET Core SSR | [安装与配置](docs/03-guides/installation-and-configuration.md) |
| 复用 C# 类库和 NuGet 包 | [普通类库导入](docs/03-guides/dotnet-library-import.md) |
| 编译器和产物管线 | [系统架构](docs/01-overview/system-architecture.md) |
| 支持范围和测试要求 | [当前状态](docs/04-roadmap/current-status.md) |

## 开发 Jazor

在仓库根目录用 [global.json](global.json) 选定的 SDK 执行以下命令。

```sh
dotnet build Jazor.slnx
dotnet run --file scripts/csharp/test-dotnet.cs -- --project jolt
dotnet run --file scripts/csharp/test-dotnet.cs
```

发布工作流验证 Jolt CLI 的隔离安装、语言服务和浏览器交互，并构建两套 VSIX。 [开发与测试](docs/03-guides/development-and-testing.md)

## 最新发布

Jazor 2.7.7 支持源码运算符、事件和构造器链。编辑器可定位 Jolt 组件及共享源码中不支持的 C# 表达式。[2.7.7 发布说明](CHANGELOG.md#jazor-276)

## AI 协作开发

Jazor 核心编译器和 CLR 支持的第一版，以及首批 500 个测试，均由人工手写完成，前后投入近两年时间，奠定了项目的技术基础。

在此基础上，AI 主要协助推进文档完善、测试覆盖、外部库封装、迭代优化，以及 CI 和版本管理。后续协作主要使用智谱 GLM-5 系列和 GPT-5 系列；项目方向、代码审查和发版决策仍由维护者负责。

## 致谢

Jazor 使用了 [Roslyn](https://github.com/dotnet/roslyn)、[Acornima](https://github.com/adams85/acornima)、[node-api-dotnet](https://github.com/microsoft/node-api-dotnet)、[pnpm](https://github.com/pnpm/pnpm)、[Vite](https://github.com/vitejs/vite) 与 [WebRef](https://github.com/w3c/webref)。早期工作也受益于 Netpack、DenoHost，以及 [WootzJs](https://github.com/kswoll/WootzJs)、[h5](https://github.com/curiosity-ai/h5)、[SharpKit](https://github.com/SharpKit/SharpKit) 等 C# 到 JavaScript 项目。

## 许可证与反馈

Jazor 采用 [MIT + No Capture License 1.1（MITNC-1.1）](LICENSE.txt)。这是一份源码可用许可证，授权排除条款详见第 2 条。

安全问题请通过 [GitHub Security Advisories](https://github.com/devhxj/Jazor/security/advisories/new) 私下报告。其他问题可使用 [Issues](https://github.com/devhxj/Jazor/issues) 或 [Discussions](https://github.com/devhxj/Jazor/discussions)。

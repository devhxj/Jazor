# 用 Jolt 编写 Vue 组件

本教程使用一个 ASP.NET Core 计数器。你会启动应用、修改 `.jazor` 文件，并确认浏览器更新时保留了计数。

## 安装并运行

### 先决条件

- [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0)。
- Jazor 仓库的本地副本。这个示例从仓库源码构建 Jolt。
- 若使用 F5，安装带有 **ASP.NET 和 Web 开发**工作负载的 Visual Studio。编辑器扩展提供补全和导航，可以在运行示例后再安装。

### 启动计数器

选择一种启动方式：

- **Visual Studio**：打开 `samples/Jolt.AspNetCore/Jolt.AspNetCore.csproj`，选择 **Jolt.AspNetCore** 启动配置，然后按 **F5**。
- **终端**：从仓库根目录执行以下命令。

```sh
dotnet watch --project samples/Jolt.AspNetCore/Jolt.AspNetCore.csproj --launch-profile Jolt.AspNetCore
```

### 修改页面并检查热更新

1. 打开 `http://localhost:5168/portal/frontend/index.html`。
2. 单击 **Increment**，计数从 0 变为 1。
3. 在 `samples/Jolt.AspNetCore/Counter.jazor` 中把 `<h1>Jolt counter</h1>` 改为 `<h1>My counter</h1>`，然后保存。
4. 确认浏览器显示 **My counter**，计数仍为 1。

ASP.NET Core 启动 Jolt 并把浏览器更新转发给页面。保存浏览器 C# 模块也会触发 Jolt 更新。使用 `dotnet watch` 时，受支持的服务端 C# 修改由 .NET 热重载应用。

### 继续使用 Jero

在 Visual Studio 打开 `samples/Jero/src/Jero.slnx`，选择 **Jero.Web** 启动项目和同名配置，再按 **F5**。也可以从仓库根目录运行以下命令。

```sh
dotnet watch --project samples/Jero/src/Jero.Web/Jero.Web.csproj --launch-profile Jero.Web
```

打开 `http://localhost:5095`。在登录页修改 `samples/Jero/src/Jero.Web/Pages/Auth/LoginPage.jazor` 中的登录标题并保存。浏览器应显示新标题。

通过 NuGet 引用 `Jazor` 和 `ECMAScript.Vue` 的 ASP.NET Core 项目由 SDK 选择匹配版本的 Jolt。[Jero 项目要求](../../samples/Jero/README.md) · [包选择与宿主配置](./installation-and-configuration.md)

### 独立安装 Jolt CLI

纯前端工作区可以用本地工具清单固定版本。在项目根目录执行以下命令。已有 `.config/dotnet-tools.json` 时，从第二条开始。

```sh
dotnet new tool-manifest
dotnet tool install Jazor.Jolt --version 2.7.6
dotnet tool run jolt -- --help
```

其他开发者检出项目后在清单作用域内运行 `dotnet tool restore`。需要全局命令的独立工作区可以运行 `dotnet tool install --global Jazor.Jolt --version 2.7.6`。

下表供宿主、构建系统和编辑器接入 Vue 工具时查阅。纯前端目录的独立调用示例见[无宿主计数器](../../samples/Jolt.Counter/README.md)。

| 命令 | 结果 |
| --- | --- |
| `jolt dev <project>` | 启动 Vite 并监听作者文件。默认使用 `http://127.0.0.1:15658/`，可用 `--port <端口>` 覆盖。宿主自启时可传 `--stop-on-stdin-close` 并持有标准输入的写端，关闭写端会让 Jolt 停止 Vite 并退出。 |
| `jolt build <project>` | 在 `.jazor/` 生成组件模块、源码映射与模块清单。可用 `--output <目录>` 指定输出。 |
| `jolt bundle <project>` | 用项目的 Vite 配置生成生产资源，默认输出到 `.jazor/dist/`。 |
| `jolt bundle <project> --ssr <server-entry>` | 从同一次组件编译生成 `.jazor/dist/client` 和 `.jazor/dist/server`。服务端入口相对于项目根目录解析。 |
| `jolt library <project>` | 生成可安装的 ESM 组件包、TypeScript 声明和样式，默认输出到项目的 `dist/`。支持 `--output <目录>`。 |
| `jolt lsp` | 通过标准输入输出启动编辑器使用的语言服务。 |

在含有 .NET 项目的目录独立运行工具时，Jolt 读取 MSBuild 求值后的 `JazorDir`，包括从 `.props` 导入的值。模块的公开导入路径始终由模块声明决定。从仓库根目录调试工具实现时，可以使用 `dotnet run --project src/Jolt.Cli -- <子命令>`。

## 配置编辑器

打开应用运行配置和安装编辑器语言服务是两个步骤。发布版 2.7.6 的扩展从同版本的 .NET 工具启动语言服务，按所用编辑器的配置说明安装后，打开 `Jero.Web/Pages` 中的任意组件。[2.7.6 下载](https://github.com/devhxj/Jazor/releases/tag/v2.7.6)

| 编辑器 | 安装 |
| --- | --- |
| VS Code | [VS Code 安装与故障排查](../../editors/jolt/README.md) |
| Visual Studio 2026 18.12 至 18.x（Windows x64） | [Visual Studio 安装与故障排查](../../editors/jolt-visual-studio/README.md) |
| JetBrains Rider 2026.3 | [Rider 安装与故障排查](../../editors/jolt-rider/README.md) |

在 `@code` 内输入成员名可检查 C# 补全，在 Jero 的 `ElButton` 上执行转到定义可检查 Element Plus 声明导航。首次还原 npm 依赖时，本地 C# 与本地组件仍可补全和导航，npm 类型就绪后编辑器会刷新相关诊断和语义高亮。

打开的 `.jazor` 组件通过 C# 和模板检查后，语言服务会检查它能否生成 JavaScript。组件内遇到不支持的写法时，编辑器用 `JOLT2001` 标出源码范围。悬停可查看原因和可用的替代写法。例如，自定义 awaiter 会在 `await` 表达式处提示改用返回 `Task<T>` 的 API 或显式映射的宿主 Promise。每个组件先报告生成过程中遇到的第一处错误，修改未保存的代码也会刷新诊断。错误来自共享源码时，组件的诊断会列出实际文件和行号，支持关联位置的客户端可跳到出错表达式。

在普通 `.cs` 中，标记了 `[ECMAScriptModule]` 的模块由 Jazor 生成器报告 `JAZORG001`。分析器另行检查可提前判断的用法。已复盘的语言限制和设计原因见[编译器议题与支持边界](../04-roadmap/compiler-issues.md)。

## 直接使用 npm 组件

一份 `.jazor` 文件生成一个 ES 模块，默认导出 Vue 组件。`@code` 中的实例字段属于当前组件实例。公开静态方法、静态字段和常量可由 JavaScript 具名导入。

项目用 `package.json` 和 `pnpm-lock.yaml` 声明 Vue 及组件包。以下组件通过 `@using Npm.RekaUi` 让该包导出的名字进入当前文档。构建时从包的公开声明检查 `Open`，运行时从 `reka-ui` 导入 `CollapsibleRoot`。类型检查器由 Jolt 提供，消费者无需安装组件专用 C# 类库。

```razor
@using Npm.RekaUi

<button @onclick="@Toggle">切换</button>
<CollapsibleRoot Open="@open" />

@code {
    private bool open;
    private void Toggle() => open = !open;
}
```

命名约定区分包、子路径和导出。例如 `@scope/ui-kit/button` 的显式公开子路径对应 `Npm.Scope.UiKit.Button`。组件的具名导出沿用导出名，默认组件用路径末段的 PascalCase 名称。编译和编辑器读取已还原包的公开声明，运行时使用对应的 ESM 导出。同项目的 `.vue` 文件遵循本地目录命名空间规则。 [npm 元数据与范围](../../src/Jolt.Npm/README.md) · [混编样例](../../samples/Jolt.Mixed/App.vue)

### 在现有 Vue 应用里迁移一个列表页

先转换一页，保留原 npm 依赖，把数据和事件声明为组件参数。更多实际组合见[锁定依赖的运行示例](../../scripts/csharp/fixtures/jolt-npm-runtime/App.jazor)。

### 直接调用 npm 函数

Jolt CLI 提供 Vue、Pinia、Vue Router、Pinia Testing 和 Vue Devtools 的手写 C# 类型。项目在 `package.json` 中声明实际调用的 npm 库。例如测试组件可以直接调用 `ECMAScript.Pinia.SetActivePinia(ECMAScript.PiniaTesting.CreateTestingPinia())`。普通 `.cs` 项目通过 NuGet 引用对应绑定。其他应用库使用下文的 npm 投影。 [包选择](./installation-and-configuration.md#选择包)

在项目的 `package.json` 中声明依赖。下例使用 `es-toolkit` 1.53.2 的公开子路径 `es-toolkit/string`。导入 `Exports` 类型并起一个 C# 别名，就可以在标记或 `@code` 中调用函数。多个组件共用的别名可以放在目录的 `_Imports.jazor`。

```razor
@using Text = Npm.EsToolkit.String.Exports

<output>@Text.CamelCase(Title)</output>

@code {
    [Parameter] public string Title { get; set; } = "Order total";
}
```

页面显示 `orderTotal`。Jolt 从锁定版本的声明得到 `string → string`，生成模块从原子路径导入 `camelCase`。写成 `Text.CamelCase(42)` 时，CLI 和编辑器在实参处报告 C# 类型错误。编辑器可从方法跳到已还原包中的声明。普通具名值采用 PascalCase，默认值使用 `Text.Default`，标量常量可作为只读属性读取。 [真实依赖及版本](../../samples/Jolt.Counter/package.json) · [导出类型与限制](../../src/Jolt.Npm/README.md)

例如，`DateFns.Add` 和 `DateFns.Sub` 共用 `DateFns.Duration`。当参数类型可以推断时，可以用 `new() { ... }` 初始化生成的记录。date-fns、VeeValidate 等库的参数类型、泛型推断、可选参数和回调示例见 [npm 投影规则](../02-architecture/npm-projection-rules.md)和[绑定运行示例](../../scripts/csharp/fixtures/jolt-npm-runtime/App.jazor)。

### 普通 C# 类库的公开投影

在普通 .NET 类库直接引用 Jazor，在 `package.json` 声明 `date-fns` 并提交对应的 `pnpm-lock.yaml`。以下方法调用该包的公开导出。运行 `dotnet build` 后，把调用的第二个参数改为 `true` 再构建，C# 会报告实参类型错误。

```csharp
using Dates = Npm.DateFns.Exports;

public static class Calendar
{
    public static ECMAScript.Date Tomorrow(ECMAScript.Date date)
        => Dates.AddDays(date, 1);
}
```

编辑器的 C# 源生成器使用 Balanced 模式时，首次添加新调用后保存一次，以便生成对应方法签名。子项目可以使用父目录的依赖清单。子项目有自己的清单和锁文件时，以子项目为准。链接依赖中新建声明文件后，如编辑器未收到后续修改，重新加载项目以刷新设计时输入。

[程序集导入](./dotnet-library-import.md) · [npm 投影规则](../02-architecture/npm-projection-rules.md)

#### 在桌面 Visual Studio 验收普通 C# 编辑反馈

在 `Dates.AddDays` 上按 F12，确认跳到生成的 C# 方法。安装 Jolt VSIX 后，可从悬停信息打开原始 TypeScript 声明。`.jazor` 中的 F12 直接打开原声明。

#### 在多个 DLL 之间传递同一条 npm 记录

当一个类库返回 npm 记录，另一个类库在公开方法中接收这个记录时，让它们引用**同一个定义该类型的程序集**。可以沿用已有的普通 C# 类库。如果所有者只负责共享类型，可以像下面的 `CellContracts` 一样，用 `nameof` 选出公开签名所需的 npm 导出。项目引用 Jazor，并在 npm 清单中声明相应的包。生成器从包的 TypeScript 声明推导完整签名。

```csharp
using Wire = Npm.WireCells.Exports;

internal static class CellContracts
{
    internal const string Factory = nameof(Wire.MakeCell);
    internal const string Label = nameof(Wire.ReadLabel);
}
```

两个业务类库各自通过普通 `ProjectReference` 引用该项目。A 可以用 `Wire.MakeCell` 创建记录，B 可以在强类型方法中用 `Wire.ReadLabel` 接收它。最终消费者只需引用 A 和 B，即可写 `SharedCellProducerB.Label(SharedCellProducerA.Create("hello"))`。验收检查了三份 DLL 的类型引用都指向 `CellContracts`，并执行了生成的 ESM。契约项目只交付 .NET 声明，实际调用所在的业务模块会直接从 `wire-cells` 导入函数。[契约声明](../../scripts/csharp/fixtures/jazor-npm-library/CellContracts.cs) · [跨 DLL 构建及运行验收](../../scripts/csharp/verify-jazor-npm-library.cs)

如果两份已编译的 DLL 分别定义了自己的 `Cell<T>`，把 A 的结果直接传给要求 B 自有类型的方法会报 `CS1503`。迁移时将两边都要用的导出选入同一契约项目，让两个业务库引用它再重新构建。契约项目中只选了部分导出时，使用同一 `Exports` 的下游项目要调用其他导出，也需要先在所有者中选入相应成员。

### 在 Vue 应用中使用普通 Jazor 类库的模块

在 Web 项目中通过 `ProjectReference` 或 `PackageReference` 引用类库，再按模块声明的路径导入。比如类库声明 `[ECMAScriptModule("components/app-bootstrap.js")]`，HTML 就写 `src="/components/app-bootstrap.js"`。Jazor 和 Jolt 共用项目下的 `.jazor/`，发布时由 SDK 把 Vite 构建的浏览器资源放入 `wwwroot/`。

如果类库调用了 npm 包，在应用的清单和锁文件中声明实际运行的版本。[Jero 的宿主项目](../../samples/Jero/src/Jero.Web/Jero.Web.csproj) · [库产物与宿主交付规则](../02-architecture/library-artifact-contract.md)

### 复用构建生成的投影

要检查某个调用生成了哪些重载，请打开 `obj/<配置>/<TFM>/<项目名>.npm.g.cs`。SDK 和编辑器可以复用用户缓存，并从当前项目安装的包中打开原声明。改动依赖签名后重新构建，C# 会重新检查调用。[npm 投影规则](../02-architecture/npm-projection-rules.md)

### 在每个实例中使用 VueUse

在项目的 `package.json` 和锁文件中加入 `@vueuse/core`，然后导入 `Npm.Vueuse.Core.Exports`。在 `[Setup]` 方法中初始化组件实例的订阅或响应式状态。模板从实例字段读取这些值。可阅读 [VueUse 组件示例](../../scripts/csharp/fixtures/jolt-npm-runtime/ColorMode.jazor)和 [npm 投影规则](../02-architecture/npm-projection-rules.md)。

## 从 JavaScript 导入组件和静态成员

将以下代码保存为项目根目录的 `Counter.jazor`。点击按钮会更新当前组件实例的 `Count`。

```razor
<button @onclick="@Increment">@Count</button>

@code {
    public const int Initial = 3;
    public static int Step = 2;

    private int Count = Initial;

    public static int Advance(int value) => value + Step;
    private void Increment() => Count = Advance(Count);
}
```

执行 `jolt build .` 后，项目根目录的 JavaScript 入口可同时导入组件和静态成员。

```javascript
import Counter, { Advance, Initial, Step } from './Counter.jazor';
```

`Count` 随组件实例创建。`Step` 是模块级状态，`Advance` 使用该模块的当前值。

需要把代码分到多个文件时，可将页面状态或 DTO 声明为普通 C# 类型并在组件中引用。组件的实例成员在 `@code` 中声明，单独的 `.jazor.cs` 文件按普通 C# 源文件编译。Jero 的用户页通过一个 `[Parameter] UserPageModel Model` 接收页面状态，列表和编辑器共享同一个账户草稿。[用户页](../../samples/Jero/src/Jero.Web/Pages/User/UserPage.jazor) · [状态和表格契约](../../samples/Jero/src/Jero.Web/Pages/User/UserContracts.cs)

## 组件参数、插槽和重构

### 表单与事件

| 操作 | 写法 |
| --- | --- |
| 显示 C# 值 | `<p>@Name</p>` |
| 调用无参方法 | `<button @onclick="@Save">保存</button>` |
| 双向绑定输入 | `<input @bind="Name" />` |
| 保持列表节点身份 | 在 `@foreach` 中给元素写 `@key="item.Id"` |
| 访问一个 DOM 元素 | `<input @ref="input" />`，在 `@code` 中声明可写的 `ECMAScript.HTMLInputElement? input` |

[指令和生成结果](../02-architecture/jolt-authoring-comparison.md#现状审计) · [列表、引用和属性示例](../../samples/Jolt.Counter/.fixtures/TableDemo.jazor)

### 参数与插槽

用 `[Parameter]` 公开参数，在必填参数上加 `[EditorRequired]`。例如 `Panel.jazor` 用 `<slot />` 接收默认内容。要接收具名内容，组件写 `<slot name="header" />`，调用方写 `<template #header>标题</template>`。

```razor
<section>
    <h2>@Title</h2>
    <slot />
</section>

@code {
    [Parameter, EditorRequired] public string Title { get; set; } = "";
}
```

调用方可写 `<Panel Title="通知"><p>已保存</p></Panel>`。在编辑器中可以按 F12 查看参数和插槽声明，用 **Rename** 更新绑定；跨目录使用组件时可以通过 `@using` 添加命名空间。

泛型组件可写 `@typeparam T`，并从类型明确的参数推断 `T`，也可以在标签上写 `T="string"`。[泛型列表](../../samples/Jolt.Counter/.fixtures/List.jazor) · [语法对照](../02-architecture/jolt-authoring-comparison.md#现状审计)

### 组件样式

在文件顶层写无属性的 `<style>` 以随组件模块交付全局 CSS，或用 `<style scoped>` 限定选择器作用域。两种块按源码顺序交付，嵌套的样式元素仍按普通标记发射。CSS 可直接写 `@media`，从 RazorVue 迁移的 `@@media` 也会在字符串和注释之外还原。Jolt 为组件模块分配稳定的 scope ID，`jolt dev` 和 `jolt bundle` 复用 Vue 的样式转换。已验证同名选择器隔离、父组件对其子组件根节点的样式、`:slotted()` 和样式热更新。当前作者入口支持原生 CSS 样式块。 [浏览器验收样例](../../samples/Jolt.Counter/README.md)

## Vue 项目集成

- **混用 Vue 和 Jolt**。在 `.vue` 中用 `import Counter from './Counter.jazor'` 导入组件。Vue 和 TypeScript 工具从 `.jazor/` 读取生成的类型声明。[混编项目入口](../../samples/Jolt.Mixed/App.vue)
- **添加页面路由**。在组件中写 `@page "/items/{id:int}"` 并声明 `[Parameter] public int Id { get; set; }`。用 `@layout MainLayout` 选择带默认插槽的布局，并通过 `jolt.router` 启用路由生成。[路由指令](../02-architecture/jolt-authoring-comparison.md#现状审计)
- **发布组件库**。运行 `jolt library <project>`，默认在项目的 `dist/` 下生成 ESM 模块、类型声明和样式。[库产物](../02-architecture/library-artifact-contract.md)
- **发布 ASP.NET Core 应用**。在 Web 项目目录运行 `dotnet publish -c Release`。需要服务端渲染时，参考[混合 SSR 示例](../../samples/Jolt.Mixed.Ssr/README.md)。

## 验证与边界

运行 `dotnet run --file scripts/csharp/test-dotnet.cs -- --project jolt` 检查语法与编译回归。npm 类型、编辑器协议和浏览器分别有独立验证，可直接检查包升级后的行为、未保存编辑和生产资源。 [npm 验证](../../src/Jolt.Npm/verify.cs) · [编辑器协议验证](../../src/Jolt.LanguageServer/verify.cs) · [浏览器验证](../../samples/Jolt.Counter/README.md)

SSR 有独立的并发请求与浏览器验收，覆盖预取失败后的恢复、接管原 DOM、首次点击、返回导航和组件清理。 [SSR 验收脚本](../../scripts/csharp/verify-jolt-ssr.cs) · [已发布能力](../04-roadmap/current-status.md)

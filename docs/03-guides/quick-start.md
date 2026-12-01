# 编译第一个 C# 模块

在这个示例中，你将用 C# 写一个问候函数，在另一个项目中把它生成为 JavaScript。完成后，`Sample.Host/.jazor/features/greetings.js` 会导出 `Create` 函数。

## 准备两个项目

安装 .NET 11 SDK，在一个空目录中运行以下命令。两个项目都需要引用 Jazor。类库保存模块，Web 项目负责把模块写到磁盘。

```sh
dotnet new classlib -n Sample.Modules
dotnet add Sample.Modules package Jazor --version 2.7.6
dotnet new web -n Sample.Host
dotnet add Sample.Host reference Sample.Modules
dotnet add Sample.Host package Jazor --version 2.7.6
```

## 用 C# 写函数

新建 `Sample.Modules/Greetings.cs`。特性中的路径就是生成的模块名。

```csharp
using ECMAScript;

namespace Sample.Modules;

[ECMAScriptModule("features/greetings.js")]
public static class Greetings
{
    public static string Create(string name) => $"Hello, {name}";
}
```

## 构建并检查结果

在 `Sample.Host/Sample.Host.csproj` 的 `<Project>` 内添加以下设置，让宿主输出可阅读的 JavaScript 模块。

```xml
<PropertyGroup>
  <JazorMode>debug</JazorMode>
</PropertyGroup>
```

在两个项目的上级目录运行：

```sh
dotnet build Sample.Host/Sample.Host.csproj
```

打开 `Sample.Host/.jazor/features/greetings.js`。确认模块导出了 `Create`（大写 C）。JavaScript 应用导入该函数后，调用 `Create("Ada")` 会得到 `"Hello, Ada"`。若找不到文件，检查 `JazorMode` 是否写在宿主项目里，以及模块名是否与特性中的路径一致。

下一步可以[导入已有的 .NET 类库](./dotnet-library-import.md)，或[在 ASP.NET Core 中编写可交互的页面](./jolt-authoring.md)。

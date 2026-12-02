# 在 JavaScript 模块中调用 .NET 类库

Jazor 可以把普通 NuGet 包或项目引用中用到的 C# 实现编译到 JavaScript。下面用 Fastenshtein 计算两个字符串的编辑距离。

## 设置项目并构建

在使用 .NET 11 的可执行项目中添加以下设置，再把下一段代码保存为 `Program.cs`。

```xml
<PropertyGroup>
  <JazorMode>debug</JazorMode>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="Jazor" Version="2.7.7" />
  <PackageReference Include="Fastenshtein" Version="1.1.1" />
</ItemGroup>
```

```csharp
using ECMAScript;

public static class Program
{
    public static void Main() { }
}

[ECMAScriptModule("first.mjs")]
public static class First
{
    public static int Distance(string left, string right) =>
        Fastenshtein.Levenshtein.Distance(left, right);
}
```

## 检查结果

运行 `dotnet build`。默认输出中应有 `.jazor/first.mjs` 和 `.jazor/_jazor/libraries/Fastenshtein-*.mjs`。前者导出 `Distance` 并导入后者。把 `first.mjs` 导入应用后，调用 `Distance("kitten", "sitting")` 应返回 `3`。[运行回归](../../src/Jazor.EmitTest/SdkIntegrationTests.OrdinaryLibraries.cs)

## 排查失败

- 没有生成文件时，检查可执行项目是否设置 `JazorMode=debug`，以及有没有用 `JazorDir` 改过输出位置。类库默认将模块随 DLL 交付。[输出设置](./installation-and-configuration.md)
- 找不到实现时，检查当前目标框架和运行时是否解析到了托管实现 DLL。只有 API 声明的 reference assembly 不能提供方法体。
- 编译器在调用位置报告不支持时，检查这个调用实际用到的成员。支持的类可以使用普通构造、字段、属性和直接调用。跨类型静态初始化、外部基类构造和部分接口分派仍有限制，文件系统或 P/Invoke 等调用也需要相应的运行时支持。[编译器边界](../04-roadmap/csharp-syntax-gap-audit.md)

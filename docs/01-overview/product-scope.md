# 为你的 C# 项目选择 Jazor 或 Jolt

Jazor 把受支持的 C# 代码编译成 JavaScript。如果你需要写 Vue 页面，Jolt 让你在一个 `.jazor` 文件里写模板、事件处理方法和组件状态。

| 你在做什么 | 怎么开始 |
| --- | --- |
| 在已有网页中调用 C# 函数 | 在 .NET 项目中引用 `Jazor`，给静态类加上 `[ECMAScriptModule("greetings.js")]`。[生成第一个模块](../03-guides/quick-start.md) |
| 在 ASP.NET Core 中写交互页面 | 用 Jolt 写 `.jazor` 组件。按 F5 或运行 `dotnet watch` 启动 Web 项目。[运行计数器](../../samples/Jolt.AspNetCore/README.md) |
| 在 C# 中调用 npm 库 | 在项目的 `package.json` 中声明依赖。Jazor 读取该包的 TypeScript 类型，让 C# 可以检查参数和返回值。[调用 npm 函数](../03-guides/jolt-authoring.md#直接调用-npm-函数) |
| 让服务器先返回渲染好的 HTML | 让 ASP.NET Core 渲染 Vue 首屏，浏览器加载后接管页面交互。[SSR 示例](../../samples/Jolt.Mixed.Ssr/README.md) |

浏览器代码只能使用有对应 JavaScript 实现的 .NET 功能。例如，读服务器文件的逻辑应留在 ASP.NET Core 里，前端通过 API 请求结果。[C# 支持范围](../04-roadmap/csharp-syntax-gap-audit.md)

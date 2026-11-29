# 架构说明

想知道一个 C# 方法怎样出现在浏览器里，从[系统架构](../01-overview/system-architecture.md)看起。实现某个功能时，再查对应的说明。

| 问题 | 参考 |
| --- | --- |
| 哪些 C# 语义能转换为 JavaScript？ | [编译器](./compiler.md) |
| C# 类库的模块怎样随 DLL 传给另一个项目？ | [类库引用与模块交付](./library-artifact-contract.md) |
| 生成的模块、源映射和生产资源写在哪里？ | [构建与发布产物](./artifact-pipeline.md) |
| 谁编译普通 C#，谁编译组件和启动 Vite？ | [Jazor 与 Jolt 的分工](./jazor-jolt-boundaries.md) |
| Razor 风格的参数、事件和插槽在 Vue 中怎样工作？ | [Jolt 组件语法对照](./jolt-authoring-comparison.md) |
| 怎样从 C# 调用浏览器、Vue 和 npm 包？ | [平台与绑定](./platform-and-bindings.md) |
| TypeScript 的重载、泛型和可选参数怎样映射到 C#？ | [npm 类型投影规则](./npm-projection-rules.md) |
| 哪些第三方库的调用已有可运行的例子？ | [npm 库用例](./npm-projection-coverage.md) |
| ASP.NET Core 和 Vue 各负责哪部分？ | [框架集成](./framework-integrations.md) |

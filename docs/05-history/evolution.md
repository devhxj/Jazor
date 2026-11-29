# Jazor、Jolt 和 RazorVue

Jazor 把 C# 编译成 JavaScript 模块。Jolt 在这个编译器上增加了 Vue 模板和热更新，组件扩展名是 `.jazor`。Jero 迁到 Jolt 后保留了原来的 ASP.NET Core 后端和 C# API 客户端。[运行 Jero](../../samples/Jero/README.md)

使用 `.razor` 和 `RenderTreeBuilder` 生成 Vue 组件的项目叫 RazorVue。它有自己的源码和问题列表。如果你在维护这样的项目，可以从这里继续。[RazorVue 仓库](https://github.com/devhxj/RazorVue) · [RazorVue Issues](https://github.com/devhxj/RazorVue/issues)

## 查阅旧版本

- 需要升级某一版时，从[更新日志](../../CHANGELOG.md)找到版本号及迁移步骤。
- 要复现旧行为，使用对应发布标签中的代码、文档和锁文件。[GitHub Releases](https://github.com/devhxj/Jazor/releases)
- 要确定今天可以使用哪些 C# 写法和编辑器功能，查看[当前支持范围](../04-roadmap/current-status.md)。

## 项目来源

最早的编译器、CLR 支持和首批测试由维护者手写。后续开发也使用 AI 辅助，代码审查和发版由维护者负责。编译器使用 [Roslyn](https://github.com/dotnet/roslyn) 和 [Acornima](https://github.com/adams85/acornima)，工具链使用 [node-api-dotnet](https://github.com/microsoft/node-api-dotnet)、[pnpm](https://github.com/pnpm/pnpm) 和 [Vite](https://github.com/vitejs/vite)，浏览器绑定取自 [WebRef](https://github.com/w3c/webref)。

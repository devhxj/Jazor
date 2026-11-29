# Jolt 作者模型与语法对照

在 Vite 应用中，`.jazor` 采用 Razor 风格模板和 C#，由 Jolt 生成 Vue 渲染模块。Vue SFC、Vue TSX 和 `.jazor` 可在同一项目中组合。安装和用法见 [Jolt 作者指南](../03-guides/jolt-authoring.md)。

## 目标特性与写法

| 任务 | Jolt 写法 | 编译和运行行为 |
| --- | --- | --- |
| 文件和共享导入 | `@using App.Widgets`，多个组件共用导入时写入目录中的 `_Imports.jazor` | 导入向子目录生效。共享文件中的错误指向原文件。 |
| 控制流和惰性模板 | `@{ var item = rows[i]; }`、`@for`、`@switch`、`RenderFragment<string> label = x => @<b>@x</b>;` | C# 作用域和分支由 Roslyn 绑定。模板被调用时生成 Vue 节点。 |
| 参数与双向绑定 | `[Parameter]`、`@bind`、`@bind-Value`、`@bind:get` / `@bind:set`、`@bind:after` | 普通元素使用 Vue 原生模型。组件从公开声明配对属性和更新事件。如本地 `Value` 与 `Action<T> ValueChanged` 对应 `value` / `update:value`。 |
| 本地泛型和插槽 | 多条 `@typeparam`、`where`、`<Row Context="row">`、`<ChildContent>` | 调用点全部推断或全部显式指定。插槽转发保留行数据类型。 |
| 节点身份与实例 | `@key`、`@ref`、`[Expose] public void Focus()`、`@attributes` | DOM 与本地组件的引用可空。属性包中的普通属性、class、style 和监听器按 Vue 规则合并。 |
| Vue 应用组合 | `<Teleport To="#overlays">`、`<Transition Name="fade">`、`<component is="@(detail ? Details : Summary)">`、`@page`、`@layout` | 动态组件的有限静态候选分别检查 props 和插槽。启用 `jolt.router` 后，客户端与服务端共用生成的路由记录。 |

例如，挂载后聚焦输入框可在实例的 setup 中调用 Vue 的生命周期钩子。Vue 在挂载后填充 ref，并在元素移除时清空它。 [Vue 生命周期](https://vuejs.org/api/composition-api-lifecycle.html)

```razor
<input @ref="input" />
@code {
    private HTMLInputElement? input;

    [Setup]
    private void Configure() => Vue.OnMounted(() => input?.Focus());
}
```

npm 包的组件、函数和 composable 来自锁定的公开声明。例子见 [Reka UI Collapsible](https://reka-ui.com/docs/components/collapsible)、[Vue 组件 v-model](https://vuejs.org/guide/components/v-model.html) 及 [真实 npm 运行用例](../../scripts/csharp/fixtures/jolt-npm-runtime/App.jazor)。可以在 SFC 或 TSX 里写 `import Editor from './Editor.jazor'`，也可以从 `jolt library` 生成的包导入组件。公开声明描述双向模型、泛型插槽和公开实例方法。 [独立 Vue 消费者](../../scripts/csharp/fixtures/jolt-library/consumer/src/App.vue)

## 现状审计

| 作者入口 | 状态、渲染与语义检查 |
| --- | --- |
| Jolt `.jazor` | Jolt 为模板生成 C# 投影，Roslyn 绑定它，核心编译器降低 C#，Vue 管理生成的 setup、渲染函数与组件状态。 |
| Blazor `.razor` | Razor 与 Roslyn 编译组件，状态和生命周期由组件及其交互渲染模式管理。 |
| Vue SFC `.vue` | SFC 编译器处理模板、脚本及样式，Vue Language Tools 检查模板和组件契约。 |
| React `.tsx` | TypeScript 检查 JSX 和 props，React 管理渲染、state 与 effects。 |

参考 [Razor 语法](https://learn.microsoft.com/en-us/aspnet/core/mvc/views/razor)、[Vue SFC 规范](https://vuejs.org/api/sfc-spec.html) 和 [TypeScript JSX](https://www.typescriptlang.org/docs/handbook/jsx.html)。

VS Code 和 Visual Studio 通过 `jolt lsp` 获取同一项目的补全、诊断和定义。比如本地 Vue 组件将 prop 从 `number` 改为 `string`，原先传入整数的 `.jazor` 调用处会得到 `CS1503`。只改变 SFC 模板文字时，Vite 可直接热更，Jolt 可复用仍然有效的组件契约。 [Jolt LSP](../../src/Jolt.LanguageServer/Server.cs) · [VS Code](../../editors/jolt/README.md) · [Visual Studio](../../editors/jolt-visual-studio/README.md) · [混编编辑反馈](../../samples/Jolt.Mixed/EditFeedback-baseline.md)

当前 CLI 开发地址默认是 `127.0.0.1:15658`，可用 `--port` 选择端口，ASP.NET Core 宿主可申请动态端口。服务器渲染按请求创建应用，浏览器使用同一状态接管。 [开发服务器](../../src/Jolt.Vite/JoltViteToolchain.cs) · [SSR 应用](../../samples/Jolt.Mixed.Ssr/README.md)

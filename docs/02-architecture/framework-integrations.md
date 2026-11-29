# ASP.NET Core、Jolt 和 Vue 如何配合

以计数器为例，ASP.NET Core 接收页面请求，Jolt 把 `Counter.jazor` 编译成 Vue 组件，Vue 在浏览器里响应按钮点击。[计数器源码](../../samples/Jolt.AspNetCore/Counter.jazor)

| 输入 | 谁处理 | 结果 |
| --- | --- | --- |
| `@onclick="@Increment"` | Jolt 识别模板事件，Jazor 编译 C# 方法 | Vue 在点击时调用该方法，并更新页面上的计数 |
| `@code` 中的表达式 | Jazor 根据 Roslyn 绑定的类型和成员编译 | 普通 .cs 模块和组件中的同一 C# 表达式遵守相同的编译规则 |
| `package.json` 里声明的 Vue 组件 | Jolt 读取公开的 TypeScript 声明和 ESM 导出 | 在模板中可以检查组件的属性、事件和插槽 |
| HTTP 请求和应用发布 | ASP.NET Core 托管页面与 API；Vite 打包前端 | 开发时保存组件可在浏览器看到更新，发布后由宿主提供静态资源 |

编写新绑定时，`[ECMAScript]` 指定模块路径，`[ECMAScriptName]` 指定 JavaScript 导出名。修改模板如何生成 Vue 节点时，从 Jolt 入手。修改 C# 运算或成员调用怎样编译时，从 Jazor 编译器入手。[Jazor 与 Jolt 的分工](./jazor-jolt-boundaries.md) · [编译器](./compiler.md)

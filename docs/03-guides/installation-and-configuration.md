# 安装 Jazor 并配置输出目录

使用 .NET 11 SDK，项目目标框架为 `net11.0`。用到原生 C# `union` 时，在 `.csproj` 设置 `<LangVersion>preview</LangVersion>`。Jazor、Jolt 和配套的 ECMAScript 包使用相同的发布版本。[当前支持版本](../04-roadmap/current-status.md) · [支持的操作系统](./toolchain.md)

## 选择包

| 你的项目 | 需要什么 |
| --- | --- |
| C# 类库或独立模块宿主 | 在定义模块的项目和输出 JavaScript 的宿主中都引用 `Jazor`。[创建两个项目](./quick-start.md) |
| 已有 .NET 类库或 NuGet 依赖 | 保留原有引用，在使用它的模块项目中引用 `Jazor`。[用第三方库计算字符串距离](./dotnet-library-import.md) |
| ASP.NET Core 中的 Vue 页面 | 在 Web 项目引用 `Jazor` 和 `ECMAScript.Vue`。SDK 会选择匹配的 Jolt。[运行第一个页面](./jolt-authoring.md#安装并运行) |
| 独立 Vue 前端 | 在项目的 .NET 工具清单中安装 `Jazor.Jolt`。[安装 CLI](./jolt-authoring.md#独立安装-jolt-cli) |
| 路由、状态管理、样式 | 按需添加 `ECMAScript.VueRoute`、`ECMAScript.Pinia`、`ECMAScript.Style`。Pinia 测试用 `ECMAScript.Pinia.Testing`，Devtools 插件用 `ECMAScript.Vue.Devtools`。[示例](./examples.md) |

例如，在 Vue Web 项目的 `.csproj` 中添加：

```xml
<ItemGroup>
  <PackageReference Include="Jazor" Version="2.7.7" />
  <PackageReference Include="ECMAScript.Vue" Version="2.7.7" />
</ItemGroup>
```

在 `package.json` 声明前端依赖，并提交 `pnpm-lock.yaml`。构建时使用项目锁定的 npm 包。Web 宿主在 `Program.cs` 调用 `builder.AddJazorSPA()` 和 `app.UseJazorSPA()` 后，可以用 F5 或 `dotnet watch` 启动。[可运行的 Program.cs](../../samples/Jolt.AspNetCore/Program.cs)

## 找到生成的文件

例如，模块声明为 `[ECMAScriptModule("components/app-bootstrap.js")]` 时，磁盘上的默认路径是 `.jazor/components/app-bootstrap.js`。在 Vue 应用里从 `/components/app-bootstrap.js` 导入它。改变输出目录时，导入路径仍跟随模块声明。

| 设置 | 什么时候使用 |
| --- | --- |
| `JazorMode` | 独立模块宿主设为 `debug` 可查看生成的源码，设为 `release` 可生成生产资源。默认值 `none` 让类库随 DLL 交付模块。Vue Web 项目由 SDK 接入 Jolt。 |
| `JazorDir` | 修改生成根目录，默认为项目下的 `.jazor/`。 |
| `JazorBrowserEntry` | 独立宿主需要指定浏览器从哪些模块启动时，添加 `<JazorBrowserEntry Include="app.js" />` 项，路径对应模块声明。 |
| `JazorPublishSourceMaps` | 默认不发布 source map。需要在部署环境调试独立 Emit 输出时设为 `true`。 |
| `JazorPnpmStoreDirectory` | 指向构建机上共用的 pnpm 存储目录。[工具链配置](./toolchain.md) |

## 发布 ASP.NET Core 应用

在 Web 项目目录执行：

```sh
dotnet publish -c Release -o bin/publish
```

Vue SPA 的浏览器入口和打包资源会进入 `bin/publish/wwwroot/`。运行发布目录中的宿主，再打开应用地址检查页面。如果使用的是独立 Emit 宿主，请按[产物管线](../02-architecture/artifact-pipeline.md)查看 `jazor/dist/` 和可选的 `jazor/ssr/`。

## 启用服务器端渲染

独立 Emit 宿主可在 `.csproj` 设置 `JazorMode=release` 和 `JazorSSR=true`，再用 `AddJazorSsr` 和 `UseJazorSsr` 注册入口。运行时由 ASP.NET Core 返回首屏 HTML。注册顺序、模块路径和工作进程配置见 [SSR 接入示例](../../src/Jazor.AspNetCore/README.md#ssr-接入)。Jolt 的 Vue 应用可从[混合 SSR 示例](../../samples/Jolt.Mixed.Ssr/README.md)开始。

如果页面需要保存服务器返回的编辑数据，可以把带版本的 DTO 放进 `JazorSsrRequest.Props`。提交时发送该版本，服务器返回 `409` 表示数据已被别人修改；保留本地草稿，让用户选择是否覆盖。仓库的[版本冲突示例](../../scripts/csharp/verify-typed-bootstrap.cs)演示了成功、冲突和校验失败三种结果。

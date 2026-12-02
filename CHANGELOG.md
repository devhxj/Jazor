# Changelog

按日期与版本查找发布摘要和迁移步骤。历史发布细节和开发记录见[精简前的日志](https://github.com/devhxj/Jazor/blob/5a28d2ede3aef5a9f07ea29a78e2b73a1ea2c197/CHANGELOG.md)。[GitHub Releases](https://github.com/devhxj/Jazor/releases)

## 2026-12-02

### Jazor 2.7.7

**体验优化 · Improvements**

- Jero 示例可独立于 Jazor 仓库构建。Web 项目只需引用 NuGet 上的 `Jazor` 和 `ECMAScript.VueRoute` 即可接入 Jolt，首次构建会按锁文件还原前端依赖。by @devhxj
- Jero now builds independently of the Jazor checkout. The web project integrates Jolt through two NuGet references, `Jazor` and `ECMAScript.VueRoute`. The first build restores frontend dependencies from the lockfile. by @devhxj

**问题修复 · Bug Fixes**

- 修复 Linux x64 使用已发布的 Jolt 工具编译首个组件时的 `BadImageFormatException`（`0x8007000B`）。各平台工具包现在包含与目标平台匹配的 Razor ReadyToRun 程序集，可直接使用 .NET 默认运行时配置。by @devhxj
- Fixed `BadImageFormatException` (`0x8007000B`) when the packaged Jolt tool compiled its first component on Linux x64. Each platform package now ships Razor ReadyToRun assemblies for its target and runs with the default .NET runtime settings. by @devhxj

## 2026-12-01

### Jazor 2.7.6

按维护者指定的补丁版本发布，本次例外包含下列新增编译器能力。At the maintainer’s request, this patch release also includes the compiler features listed below.

**新增功能 · New Features**

- 支持块内 `goto`、常量 `switch` 跳转、插值处理器、枚举插值、扩展块、解构、Range 索引器和普通源码类的同步及异步枚举。源码运算符和私有泛型加法、默认值支持按闭合调用绑定。by @devhxj, @codex
- Added block-local jumps, constant switch transfers, interpolation handlers, enum interpolation, extension blocks, deconstruction, Range indexers and synchronous and asynchronous iteration over source class cursors. Source operators and private generic addition and default-value helpers use the implementations selected at the call site. by @devhxj, @codex
- 源码类支持嵌套、跨生成模块或宿主继承、延迟静态初始化和构造器链。构造器支持数组 `params` 和可寻址位置的 `ref/out/in`。静态、自定义、虚和抽象事件支持订阅和移除；同类型委托支持组合和比较。标量结构体可按值读取，结构化 record 支持直接绑定的成员、计算键和可证实类型的位置记录值比较。by @devhxj
- Added nested classes, generated-module and host inheritance, lazy static initialization, constructor chaining, array `params` and addressable `ref/out/in` constructor arguments. Static, custom, virtual and abstract events support subscription and removal. Same-type delegates support composition and equality. Scalar structs support by-value reads, and structural records support directly bound members, computed keys and positional equality for provably exact types. by @devhxj

**体验优化 · Improvements**

- 编辑器在 `.jazor` 中标出无法编译的表达式，并指出共享 C# 源码的文件和位置。自定义 awaiter 会在 `await` 处提示改用 `Task<T>` 或显式投影的宿主 Promise。[支持范围与原因](https://github.com/devhxj/Jazor/blob/v2.7.6/docs/04-roadmap/compiler-issues.md) by @devhxj
- The editor locates unsupported expressions in `.jazor` and identifies the file and location for shared C# source. Custom awaiters receive guidance at `await` to use `Task<T>` or an explicitly projected host Promise. [Support boundaries](https://github.com/devhxj/Jazor/blob/v2.7.6/docs/04-roadmap/compiler-issues.md) by @devhxj

**问题修复 · Bug Fixes**

- 修复定宽整数移位、可空数值转 `char`、空事件调用、条件访问数组成员时的空值、位置模式读取顺序和派生类初始化顺序。部分开放泛型装箱和基类构造期间的虚分派现在报告诊断。Linux 嵌入式 Node 保留标准输入，CSS 哈希按无符号数格式化。by @devhxj
- Fixed fixed-width shifts, nullable numeric conversions to `char`, empty event invocation, null results in conditional array member access, positional pattern reads and derived initializer order. The compiler now diagnoses additional generic boxing and virtual dispatch cases during base construction. Embedded Node preserves standard input on Linux, and CSS hashes use unsigned formatting. by @devhxj

## 2026-11-28

### Jazor 2.7.5

**体验优化 · Improvements**

- ASP.NET Core 启动复用已验证的组件产物并预热增量编译，静态文本改动可只更新受影响的组件并保留页面状态。by @codex
- ASP.NET Core startup reuses verified component outputs and warms incremental compilation. Static text edits can update only the affected component and preserve page state. by @codex

**问题修复 · Bug Fixes**

- 修复浏览器 C# 热更新、链接源码和 Vite 项目外文件的发布刷新，以及条件编译、npm 投影和编辑器着色问题。组件与浏览器 C# 现在共用 `clr/` 运行时，升级后请完整构建。by @codex
- Fixed browser C# HMR, linked source and external Vite file refresh during publish, conditional compilation, npm projection, and editor highlighting. Components and browser C# now share the `clr/` runtime. Run a full build after upgrading. by @codex

## 2026-11-27

### Jazor 2.7.4

**体验优化 · Improvements**

- ASP.NET Core 随 F5 或 `dotnet run` 启动 Jolt，支持引用工程热更新、SPA 深链接和 `options.Fallback.ExcludedPathPrefixes`。编辑器自动读取宿主源码，C# 支持 `Global.Import<TModule>(specifier)`。by @codex
- F5 or `dotnet run` starts Jolt with ASP.NET Core, with HMR for project references and SPA deep links plus `options.Fallback.ExcludedPathPrefixes`. The editor reads host sources automatically, and C# supports `Global.Import<TModule>(specifier)`. by @codex

**问题修复 · Bug Fixes**

- 修复 Windows 重复模块、显式 `JazorMode` 下重复发射、Jolt 启动错误报告、旧浏览器产物和 Jero 属性映射。by @codex
- Fixed duplicate modules on Windows, duplicate emission with explicit `JazorMode`, Jolt startup error reporting, stale browser assets, and Jero property mappings. by @codex

**其他变更 · Chores**

- **单次破坏性补丁迁移。** 维护者指定 2.7.2 → 2.7.4，跳过 2.7.3。将 `AddJazorFrontend` / `UseJazorFrontend` 改为 `AddJazorSPA` / `UseJazorSPA`，将 `JazorFrontendExtensions` / `JazorFrontendOptions` / `JazorFrontendUrls` 改用对应的 `JazorSPA` 类型。移除 `AddJazorReload`、`UseJazorReload`、`JazorReloadOptions`、`JazorHmrMapping` 和 `/@jazor/client`、`/@jazor/reload` 引用，Vue 改用 SPA API 接入热更新，普通 C# 模块可使用通用 Vite 集成。Emit 与 Jolt 共用 `JazorDir`（默认 `.jazor/`），入口和导入改用声明路径，如 `/components/app-bootstrap.js`。Vite 输出到 `dist/`，宿主发布到 `wwwroot/`。by @codex
- **One-time breaking patch migration.** The maintainer chose 2.7.2 → 2.7.4, skipping 2.7.3. Replace `AddJazorFrontend` / `UseJazorFrontend` with `AddJazorSPA` / `UseJazorSPA` and `JazorFrontendExtensions` / `JazorFrontendOptions` / `JazorFrontendUrls` with their `JazorSPA` counterparts. Remove `AddJazorReload`, `UseJazorReload`, `JazorReloadOptions`, `JazorHmrMapping`, and references to `/@jazor/client` and `/@jazor/reload`. Vue uses the SPA API for HMR, and ordinary C# modules can use generic Vite integration. Emit and Jolt share `JazorDir` (default `.jazor/`). Use declared entry and import paths such as `/components/app-bootstrap.js`. Vite writes to `dist/` and the host publishes to `wwwroot/`. by @codex

## 2026-11-26

### Jazor 2.7.2

**体验优化 · Improvements**

- 补全 Razor 指令、HTML 属性与事件、npm 依赖及类型化组件，F12 可跳到共享 C# 或 npm 声明。后续编辑请求复用项目分析。by @devhxj
- Complete Razor directives, HTML attributes and events, npm dependencies, and typed component members. F12 opens shared C# or npm declarations, and later editor requests reuse project analysis. by @devhxj

**问题修复 · Bug Fixes**

- 未完成的组件仍可查询已绑定符号。修复设计时构建收到缺失投影文件的问题，并将 npm 元数据查询移到进程内以避免临时脚本访问错误。by @devhxj
- Incomplete components still expose bound symbols. Fixed missing projection files in design-time builds and moved npm metadata queries in-process to avoid temporary script access errors. by @devhxj

## 2026-11-25

### Jazor 2.7.1

**新增功能 · New Features**

- **维护者指定的破坏性补丁。** 用 `[Boundary]` 替换手写绑定中用于截断宿主名称的空别名，移除数据 record 上多余的空别名，并重新编译绑定 DLL。by @devhxj
- **Breaking patch at the maintainer’s request.** Replace empty aliases used to stop host-name qualification with `[Boundary]`, remove redundant empty aliases from data records, and rebuild binding DLLs. by @devhxj

**体验优化 · Improvements**

- 空别名报告 `JAZOR009`，`[String]` 枚举字段可用 `[ECMAScriptName("")]` 表示空字符串。[Jero 示例](samples/Jero/README.md)演示登录、路由、CRUD 与按需加载。by @devhxj
- Empty aliases report `JAZOR009`. A `[String]` enum field can use `[ECMAScriptName("")]` to represent the empty string. The [Jero sample](samples/Jero/README.en.md) demonstrates login, routing, CRUD, and on-demand loading. by @devhxj

## 2026-11-24

### Jazor 2.7.0

**新增功能 · New Features**

- Rider 2026.3 可从磁盘安装 `jolt-rider-2.7.0.zip` 编辑 `.jazor`，普通 C# 使用 Rider 工具。npm 投影支持传统 ESM `module` 入口、可调用别名、函数附属成员、子工作区与 JSDoc，`JazorDebug` 可提供原始模块。by @devhxj
- Install `jolt-rider-2.7.0.zip` from disk in Rider 2026.3 to edit `.jazor`. Ordinary C# uses Rider tooling. npm projection supports legacy ESM `module` entries, callable aliases, members on functions, child workspaces, and JSDoc. `JazorDebug` provides raw modules. by @devhxj

**体验优化 · Improvements**

- SDK 与 Jolt 共用用户级投影缓存。Jolt 批量读取 Vue 组件契约并复用未修改模块，Web 宿主可还原后端专用的多 RID 依赖。by @devhxj
- The SDK and Jolt share a per-user projection cache. Jolt queries Vue component contracts in batches and reuses unmodified modules. Web hosts can restore backend-only multi-RID dependencies. by @devhxj

**其他变更 · Chores**

- **破坏性变更。** 移除 `ECMAScriptUndefinedDefaultAttribute`、`ECMAScriptUndefinedArgumentAttribute` 和 `JoltCompileOptions.NpmProjectionCacheDirectory`。重新生成 npm 绑定并重编译 DLL。手写绑定用无 CLR 默认值的 `[System.Runtime.InteropServices.Optional]` 形参区分省略和显式默认值，用强类型重载保留中间实参的位置。移除缓存目录赋值。by @devhxj
- **Breaking changes.** Removed `ECMAScriptUndefinedDefaultAttribute`, `ECMAScriptUndefinedArgumentAttribute`, and `JoltCompileOptions.NpmProjectionCacheDirectory`. Regenerate npm bindings and rebuild DLLs. In handwritten bindings, use `[System.Runtime.InteropServices.Optional]` without a CLR default to distinguish omission from an explicit default. Use typed overloads to preserve argument positions when omitting an intermediate slot. Remove cache directory assignments. by @devhxj

### Jazor 2.6.0

**新增功能 · New Features**

- Jazor SDK 为普通 C# 按需投影 npm，支持 pnpm 工作区、DLL 携带依赖信息及项目引用热更新。VS Code 支持补全，Visual Studio 的 `Jolt.VisualStudio.vsix` 提供 F12 生成代码与悬停原声明导航。Jolt 支持共享 DTO、更多 Vue 事件和值类型，以及类型化 I18n 更新。by @devhxj
- The Jazor SDK projects npm on demand for ordinary C#, including pnpm workspaces, DLL-carried dependency metadata, and project-reference HMR. VS Code offers completion. In Visual Studio, `Jolt.VisualStudio.vsix` opens generated C# via F12 and original declarations via hover. Jolt supports shared DTOs, more Vue event and value types, and typed I18n updates. by @devhxj

**体验优化 · Improvements**

- Vue 代理支持 C# 私有实例字段，Jolt 随组件打包全局及 scoped CSS。宿主可重定向标准输入并用 `jolt dev --stop-on-stdin-close` 随管道关闭 Vite。by @devhxj
- Vue proxies support private C# instance fields, and Jolt bundles global and scoped CSS with components. Hosts can redirect stdin and use `jolt dev --stop-on-stdin-close` to end Vite when the pipe closes. by @devhxj

**迁移说明 · Migration**

- **维护者指定的单次 MINOR 例外。** 删除 `jolt bindings` 及可重建输出，保留手写扩展。项目直接引用 Jazor，添加 `using Npm…` 并干净构建，下游 API 通过 C# 门面公开。有限数值联合改用封闭类型。为 date-fns 的共享类型添加 `Day` 和 `FirstWeekContainsDate` 别名，将 `DateFns.Day.Value1` 改为 `Day.Value1`，星期日用 `Day.Value0`，首周用 `Value1` 或 `Value4`。字符串枚举使用已声明成员或对应的编译期常量。by @devhxj
- **One-time MINOR exception at the maintainer’s request.** Remove `jolt bindings` and reproducible outputs, keeping handwritten extensions. Reference Jazor directly, add `using Npm…`, and run a clean build. Expose downstream APIs through a C# facade. Finite numeric unions use closed types. Alias the shared date-fns types as `Day` and `FirstWeekContainsDate`. Replace `DateFns.Day.Value1` with `Day.Value1`, use `Day.Value0` for Sunday, and use `Value1` or `Value4` for the first week. Use declared string-enum members or their corresponding compile-time constants. by @devhxj

## 2026-11-22

### Jazor 2.5.0

**新增功能 · New Features**

- npm 投影支持共享泛型记录、只读数组、可选字段和由布尔参数决定的返回类型，并扩展 VueUse、VeeValidate、Vue Query 缓存和 Vue I18n 消息树操作。by @devhxj
- npm projection supports shared generic records, readonly arrays, optional fields, and boolean-dependent returns, with expanded VueUse, VeeValidate, Vue Query cache, and Vue I18n message-tree support. by @devhxj

**体验优化 · Improvements**

- 属性选择器按 JavaScript 字段名发射，无效选择器报 `JAZOR008`。可选实参保留省略和值的区别，可选读取保留 `0` 和 `false`。by @devhxj
- Property selectors emit JavaScript field names and report `JAZOR008` for invalid selectors. Optional calls distinguish omission from explicit values, and optional reads preserve `0` and `false`. by @devhxj

**迁移说明 · Migration**

- 用 2.5.0 CLI 重跑 `jolt bindings`。读取可选泛型字段 `X` 前检查 `HasX`，可清除值赋给不可空变量前判空或指定默认值。by @devhxj
- Rerun `jolt bindings` with the 2.5.0 CLI. Check `HasX` before reading optional generic field `X`. Null-check clearable values or provide a default before assigning to a non-nullable variable. by @devhxj

## 2026-11-21

### Jazor 2.4.0

**新增功能 · New Features**

- `jolt bindings` 从锁定的多个 npm 入口生成共享的公开 C# 声明，供独立类库及其消费者使用。by @devhxj
- `jolt bindings` generates shared public C# declarations from multiple locked npm entry points for standalone libraries and their consumers. by @devhxj

**体验优化 · Improvements**

- Jolt 构建、语言服务和 `jolt bindings` 跨进程复用项目投影。by @devhxj
- Jolt builds, the language server, and `jolt bindings` share project projections across processes. by @devhxj

**迁移说明 · Migration**

- 独立 DateFns、VueUse、FloatingUi、VeeValidate、VueI18n、VueQuery 和 Monaco `ECMAScript.*` 包退出默认发布。可保留 2.3.0，或在 `package.json` 声明依赖，用 `jolt bindings` 为类库生成公开声明。Vue Query 键从 `new ECMAScript.Array<string>("orders")` 改为 `["orders"]`。按方法生成的 date-fns Duration 改用 `Npm.DateFns.Exports.Duration`。by @devhxj
- Standalone DateFns, VueUse, FloatingUi, VeeValidate, VueI18n, VueQuery, and Monaco `ECMAScript.*` packages leave the default release. Keep 2.3.0 or declare dependencies in `package.json` and use `jolt bindings` for public library declarations. Change Vue Query keys from `new ECMAScript.Array<string>("orders")` to `["orders"]` and per-method date-fns Duration types to `Npm.DateFns.Exports.Duration`. by @devhxj

## 2026-11-20

### Jazor 2.3.0

**新增功能 · New Features**

- Vite 支持 `.vue` 与 `.jazor` 互相导入，`jolt library` 打包带类型和样式的 ESM 组件，`jolt bundle --ssr <server-entry>` 构建 ASP.NET Core SSR 资产。新增类型化 npm 调用、`[Setup]` composable、动态组件、路由、双向绑定、DOM 事件及 Razor 模板控制流。by @devhxj
- Vite supports imports between `.vue` and `.jazor`. `jolt library` packages typed, styled ESM components, and `jolt bundle --ssr <server-entry>` builds ASP.NET Core SSR assets. Added typed npm calls, `[Setup]` composables, dynamic components, routing, two-way binding, DOM events, and Razor template control flow. by @devhxj

**体验优化 · Improvements**

- 本地 TypeScript 声明和未保存的 Jolt 参数改动会更新调用方诊断，稳定契约下的模板文本编辑热更新更快。by @devhxj
- Local TypeScript declaration and unsaved Jolt prop edits refresh caller diagnostics. Template text edits hot reload faster when the contract stays stable. by @devhxj

**迁移说明 · Migration**

- `jolt dev` 默认端口 `5173` → `15658`，更新代理或启动配置，或传 `--port 5173`。已有 `@page` 在 `package.json` 启用 `jolt.router` 并向 Vue Router 提供生成记录，或移除指令并在应用中声明路由。by @devhxj
- The `jolt dev` default port changed from `5173` to `15658`. Update proxies or launch configurations, or pass `--port 5173`. For existing `@page` directives, enable `jolt.router` in `package.json` and pass the generated records to Vue Router, or remove the directives and declare routes in the app. by @devhxj

### Jazor 2.2.0

**新增功能 · New Features**

- Jolt 正式发布，支持 `.jazor` Vue 组件、类型化 npm 参数和插槽、scoped CSS 和 ESM 具名导出。安装 `Jazor.Jolt` 2.2.0，VS Code 使用 `jolt-2.2.0.vsix`，Visual Studio 2026 使用 `Jolt.VisualStudio.vsix`。by @devhxj
- Jolt reaches stable with `.jazor` Vue components, typed npm props and slots, scoped CSS, and named ESM exports. Install `Jazor.Jolt` 2.2.0, `jolt-2.2.0.vsix` for VS Code, or `Jolt.VisualStudio.vsix` for Visual Studio 2026. by @devhxj

**迁移说明 · Migration**

- Jazor SDK 移除旧组件生成器接线。纯 C# Vue 项目直接引用 `ECMAScript.Vue`，将 Jazor 与 ECMAScript 包一起升级到 2.2.0。迁入 Jolt 时使用 `.jazor` 和 `package.json`。by @devhxj
- The Jazor SDK removed its old component generator integration. C# Vue projects reference `ECMAScript.Vue` directly and upgrade Jazor and ECMAScript packages together to 2.2.0. For Jolt, use `.jazor` and `package.json`. by @devhxj

## 2026-11-19

### Jazor 2.2.0-preview.1

**体验优化 · Improvements**

- Jazor 指南和验证以 Jolt 为主线，RazorVue 维护 `.razor` 指南及兼容版本。by @devhxj
- Jazor guides and verification focus on Jolt. RazorVue maintains the `.razor` guides and compatible versions. by @devhxj

**其他变更 · Chores**

- RazorVue 接手 Vuetify、TDesign、Element Plus、Vue Data UI、Lucide、FilePond、VueDraggable 和 WangEditor 绑定，保留包 ID 和命名空间。Razor Router 组件、Blazor 原生事件扩展和 `ECMAScript.VueContract.dll` 改由 `Jazor.Vue` 交付，保留 VueContract 程序集身份。对齐 SDK 与 RazorVue 版本，直接引用 `Jazor.Vue` 并重新编译使用 Router 代理或事件扩展的程序集。by @devhxj
- RazorVue takes over Vuetify, TDesign, Element Plus, Vue Data UI, Lucide, FilePond, VueDraggable, and WangEditor bindings under existing package IDs and namespaces. `Jazor.Vue` ships Razor Router components, Blazor native event extensions, and `ECMAScript.VueContract.dll` with its original identity. Align SDK and RazorVue versions, reference `Jazor.Vue` directly, and rebuild assemblies using Router proxies or event extensions. by @devhxj

### Jazor 2.1.0-preview.6

**体验优化 · Improvements**

- Jolt 成为应用开发主线。共享 Vue 类型和资源元数据由 `ECMAScript.Vue` 交付，Vue 生态绑定传递引用该包。by @devhxj
- Jolt becomes the primary authoring path. `ECMAScript.Vue` ships shared Vue types and resource metadata and is a transitive dependency of Vue ecosystem bindings. by @devhxj

**迁移说明 · Migration**

- `.razor` 项目按 RazorVue 兼容表对齐 Jazor 与 `Jazor.Vue`。`Jazor.Admin` 由 RazorVue 发布。by @devhxj
- Align Jazor and `Jazor.Vue` for `.razor` projects using the RazorVue compatibility table. RazorVue publishes `Jazor.Admin`. by @devhxj

### Jazor 2.1.0-preview.5

**新增功能 · New Features**

- `.jazor` 新增语义着色、跨文件引用与改名、格式化、导入修复、scoped CSS、泛型回调和插槽推断、ESM 具名导出。Visual Studio 2026 使用 `Jolt.VisualStudio.vsix`，VS Code 使用带 CLI 版本号的 VSIX。by @devhxj
- `.jazor` adds semantic highlighting, cross-file references and rename, formatting, import fixes, scoped CSS, inferred generic callbacks and slots, and named ESM exports. Visual Studio 2026 uses `Jolt.VisualStudio.vsix` and VS Code uses the CLI-versioned VSIX. by @devhxj

**体验优化 · Improvements**

- 首次 npm 还原期间可补全和导航本地声明，依赖就绪后自动刷新诊断与着色。by @devhxj
- Local completion and navigation work during the first npm restore. Diagnostics and highlighting refresh when declarations are ready. by @devhxj

**问题修复 · Bug Fixes**

- 修复 Windows 首次还原卡顿及 VS Code 无法启动 `jolt.cmd` 或指定 CLI。by @devhxj
- Fixed the first restore stalling on Windows and VS Code failing to start `jolt.cmd` or a configured CLI. by @devhxj

## 2026-11-18

### Jazor 2.1.0-preview.4

**问题修复 · Bug Fixes**

- 修复 Windows 的 TypeScript 虚拟声明入口路径。通过 NuGet 安装此版本的 `Jazor.Jolt` 及同版本 VSIX。此前三个标签均在上传前被门禁拦截。
- Fixed Windows path matching for virtual TypeScript declaration entries. Install this version of `Jazor.Jolt` from NuGet and the matching VSIX. Release checks blocked the previous three tags before upload.

### Jazor 2.1.0-preview.3

**问题修复 · Bug Fixes**

- 修复 Windows 编辑器启动 SDK 安装的 `jolt.cmd`。安装此版本的 `Jazor.Jolt` 及同版本 VSIX。此前两个标签均在上传前被门禁拦截。
- Fixed the Windows editor launching the SDK-installed `jolt.cmd`. Install this version of `Jazor.Jolt` and the matching VSIX. Release checks blocked the previous two tags before upload.

### Jazor 2.1.0-preview.2

**问题修复 · Bug Fixes**

- 修复拦截首个预览版上传的包清单检查。安装此版本的 `Jazor.Jolt` 及同版本 VSIX。
- Fixed the package catalog check that blocked upload of the first preview. Install this version of `Jazor.Jolt` and the matching VSIX.

### Jazor 2.1.0-preview.1

**新增功能 · New Features**

- 首次预览以 C#、HTML、`@using` 和 `@code` 编写 Vue 组件，支持带类型的 npm 导入、CLI、语言服务、Vite 热更新和源码映射。运行 `dotnet tool install --global Jazor.Jolt --version 2.1.0-preview.1` 安装，再运行 `jolt dev`。
- The first preview authors Vue components with C#, HTML, `@using`, and `@code`, with typed npm imports, a CLI, a language server, Vite HMR, and source maps. Install with `dotnet tool install --global Jazor.Jolt --version 2.1.0-preview.1`, then run `jolt dev`.

### Jazor 2.0.0

**体验优化 · Improvements**

- 构建与 SSR 使用 LibNode `26.0.18`（Node.js 26.13.1）和 NodeApi `0.9.39`。原生资产覆盖 Windows 与 glibc Linux 的 x64、ARM64。Linux 需要 glibc 2.35+ 和系统 OpenSSL 3。by @devhxj
- Build and SSR use LibNode `26.0.18` (Node.js 26.13.1) and NodeApi `0.9.39`. Native assets cover x64 and ARM64 Windows and glibc Linux. Linux requires glibc 2.35+ and system OpenSSL 3. by @devhxj

**迁移说明 · Migration**

- 移除 macOS 与 Windows x86 原生资产。将 Emit 与 SSR 移至受支持的平台或使用 1.4.3。统一升级 Jazor 和 ECMAScript 包，删除对旧 LibNode 的直接引用。by @devhxj
- macOS and Windows x86 native assets were removed. Move Emit and SSR to a supported platform or use 1.4.3. Upgrade Jazor and ECMAScript packages together and remove direct references to older LibNode packages. by @devhxj

## 2026-11-16

### Jazor 1.4.3

**问题修复 · Bug Fixes**

- 修复含本地化资源的 NuGet 和 ProjectReference 类库导入，并升级 Acornima 以修正 JavaScript 解析和诊断。by @devhxj
- Fix NuGet and ProjectReference imports for libraries with localized resources and update Acornima for JavaScript parsing and diagnostic fixes. by @devhxj

## 2026-11-15

### Jazor 1.4.2

**问题修复 · Bug Fixes**

- 类库恢复跳过 Razor SG 中编译期使用的 `nameof` 参数名。自动类库导入随本补丁公开发布，`v1.4.0` 和 `v1.4.1` 均在上传前被拦截。by @devhxj
- Skip compile-time Razor SG `nameof` parameter names during library recovery. Automatic library imports shipped publicly in this patch after consumer checks blocked `v1.4.0` and `v1.4.1` before upload. by @devhxj

### Jazor 1.4.1

**问题修复 · Bug Fixes**

- 修复自动类库导入对委托调用和结构化 record 的识别，涵盖 Pinia 回调和 WebIDL options。by @devhxj
- Fix delegate calls and structural record handling in automatic library imports, including Pinia callbacks and WebIDL options. by @devhxj

### Jazor 1.4.0

**新增功能 · New Features**

- 自动导入 NuGet 和 ProjectReference 中实际使用的受支持类与静态方法，所有入口共享导入类型及静态状态。by @devhxj
- Automatically import supported classes and static methods from NuGet and ProjectReference at usage sites. All entry points share imported types and static state. by @devhxj

### Jazor 1.3.0

**新增功能 · New Features**

- 模式 switch 支持 `await`、`yield` 和控制转移，并新增宿主字段默认值扩展点。by @devhxj
- Support `await`, `yield`, and control transfers in pattern switches, and add a host field-default extension point. by @devhxj

**问题修复 · Bug Fixes**

- 修复整数运算和数组、模块字段初始化。部分会生成错误 JavaScript 的写法现在报告诊断，替代写法见[逐项迁移说明](https://github.com/devhxj/Jazor/blob/v1.3.0/docs/04-roadmap/compiler-syntax-bug-fixes.md)。by @devhxj
- Correct integer operations and initialization of arrays and module fields. Some constructs that emitted incorrect JavaScript now raise diagnostics. See the [migration notes](https://github.com/devhxj/Jazor/blob/v1.3.0/docs/04-roadmap/compiler-syntax-bug-fixes.md). by @devhxj

## 2026-11-13

### Jazor 1.2.0

**新增功能 · New Features**

- 普通源码类型及入口可达的辅助类型自动参与编译，RazorVue 复用相同的类型绑定。by @devhxj
- Automatically compile ordinary source types and reachable helpers. RazorVue shares their type bindings. by @devhxj

**体验优化 · Improvements**

- **单次 MINOR 例外。** 用 `record JsOptions` 替换依赖空名称 `[ECMAScript]` 生成对象字面量的 `class JsOptions`。保留属性名配置，迁移受影响的继承声明，并移除普通源码类型仅用于编译准入的标注。by @devhxj
- **One-time MINOR exception.** Replace `class JsOptions` that relied on an empty-name `[ECMAScript]` marker for object literals with `record JsOptions`. Keep property name mappings, migrate affected inheritance declarations, and remove admission-only markers from ordinary source types. by @devhxj

**问题修复 · Bug Fixes**

- 修复 RazorVue 对数组或对象形式的 class、style 和属性展开值的处理。by @devhxj
- Normalize RazorVue array and object class and style values, including attribute splats. by @devhxj

## 2026-11-12

### Jazor 1.1.0

**体验优化 · Improvements**

- **单次 MINOR 例外。** JS 工具链和 SSR 改用进程内 NodeApi、LibNode 和 pnpm。**迁移**：删除 `--deno`、`JazorDenoPath` 与 Vite/SSR `TaskName`，将 WebIDL `--deno-config` 改为 `--node-project`，采用 `pnpm-lock.yaml` 并将 shell 构建定制迁入 Vite。共享 store 使用 `--pnpm-store` 或 `JazorPnpmStoreDirectory`。见[迁移步骤](https://github.com/devhxj/Jazor/blob/v1.1.0/docs/04-roadmap/nodejs-pnpm-migration-plan.md)。by @devhxj
- **One-time MINOR exception for host configuration.** Run JavaScript tooling and SSR in-process with NodeApi, LibNode, and pnpm. **Migration**. Remove `--deno`, `JazorDenoPath`, and Vite/SSR `TaskName`. Replace WebIDL `--deno-config` with `--node-project`, adopt `pnpm-lock.yaml`, and move shell customizations into Vite. Set a shared store with `--pnpm-store` or `JazorPnpmStoreDirectory`. See the [migration steps](https://github.com/devhxj/Jazor/blob/v1.1.0/docs/04-roadmap/nodejs-pnpm-migration-plan.md). by @devhxj

## 2026-11-11

### Jazor 1.0.0

**体验优化 · Improvements**

- 首个正式版冻结公共作者 API。安装 .NET SDK `11.0.100` 或允许的更新正式版，同步升级 Jazor/ECMAScript 包。使用原生 union 时保留 `<LangVersion>preview</LangVersion>`。by @devhxj
- Freeze the public authoring API in the first stable release. Install .NET SDK `11.0.100` or an allowed newer stable SDK and upgrade Jazor/ECMAScript packages together. Keep `<LangVersion>preview</LangVersion>` for native unions. by @devhxj

**问题修复 · Bug Fixes**

- 修复空条件数组索引和范围访问，并补齐 `VdPattern` 与 `VdPatternSeed` 的组件契约。by @devhxj
- Fix conditional array index and range access and complete the component contracts for `VdPattern` and `VdPatternSeed`. by @devhxj

## 2026-10-10

### Jazor 1.0.0-preview.9

**新增功能 · New Features**

- 使用 `JazorBrowserEntry` 选择启动模块，RazorVue 页面可按路由加载。新增 `ElStringDatePicker`、`GetStylesheets` 和直接的嵌套 union 投影。by @devhxj
- Select startup modules with `JazorBrowserEntry` and load RazorVue pages on navigation. Add `ElStringDatePicker`, `GetStylesheets`, and direct nested union projections. by @devhxj

**体验优化 · Improvements**

- **迁移**：Pagination 回调改接收 `Number`，整数业务值使用 `(int)value`。改用可区分的 union 分支或显式宿主映射，路由路径可用 `router.Resolve(raw).Path`。旧 Vite 配置启用 `base: './'` 与 `build.manifest: 'manifest.json'`，随 `dist/**` 发布清单并通过 `GetStylesheets` 加载 CSS。by @devhxj
- **Migration**. Accept `Number` in Pagination callbacks and use `(int)value` for integers. Use distinguishable union branches or explicit host mappings, and use `router.Resolve(raw).Path` for a resolved path. Set `base: './'` and `build.manifest: 'manifest.json'` in older Vite configs, publish the manifest with `dist/**`, and load CSS with `GetStylesheets`. by @devhxj

## 2026-10-09

### Jazor 1.0.0-preview.8

**新增功能 · New Features**

- 新增强类型 Element Plus Select、Table、Dropdown 和消息服务，扩充原生 DOM 事件与 ASP.NET Core Startup 集成。by @devhxj
- Add typed Element Plus Select, Table, Dropdown, and message services, and expand native DOM events and ASP.NET Core Startup integration. by @devhxj

**体验优化 · Improvements**

- **迁移**：live `DOMTokenList` 使用 `Length`（原 `Count`）、`GetItem(index)` 和 DOM 修改方法。表格自定义单元格用 `Context="cell"` 访问 `cell.Row`、`cell.Column`、`cell.Index`，手工 `ChildContent` 改用 `RenderFragment<ElTableSlotContext>`。Folder Publish 部署 `dist/`，SSR 执行 `ssr/ssr-entry.js`，需要 source map 时设置 `JazorPublishSourceMaps=true`。by @devhxj
- **Migration**. For live `DOMTokenList`, replace `Count` with `Length` and use `GetItem(index)` and DOM mutation methods. Use `Context="cell"` for custom table cells and read `cell.Row`, `cell.Column`, and `cell.Index`. Use `RenderFragment<ElTableSlotContext>` for manual `ChildContent` assignments. Serve `dist/` from Folder Publish, run `ssr/ssr-entry.js` for SSR, and set `JazorPublishSourceMaps=true` to deploy source maps. by @devhxj

## 2026-09-29

### Jazor 1.0.0-preview.7

**体验优化 · Improvements**

- 完整解析 Element Plus、FilePond、Floating UI 和 Lucide 的运行时依赖，Development Vite 代理应用统一宿主响应头。by @devhxj
- Resolve the full runtime dependencies for Element Plus, FilePond, Floating UI, and Lucide. Apply configured host response headers to the Development Vite proxy. by @devhxj

**问题修复 · Bug Fixes**

- Emit 自动去重 `lib/` 与 `runtimes/` 中相同的程序集，并报告程序集标识冲突。by @devhxj
- Deduplicate identical assemblies from `lib/` and `runtimes/` during Emit and report conflicting identities. by @devhxj

## 2026-09-28

### Jazor 1.0.0-preview.6

**体验优化 · Improvements**

- **迁移**：用 `AddJazorFrontend` 和其 options 替换 `AddJazorViteProxy` / `JazorViteOptions`，用 `UseJazorPathBase` 后接 `UseJazorFrontend` 替换 `UseJazorViteProxy`。删除 SpaProxy 包和设置、Hosting Startup 配置及自定义 Deno 环境设置。by @devhxj
- **Migration**. Replace `AddJazorViteProxy` / `JazorViteOptions` with `AddJazorFrontend` and its options. Replace `UseJazorViteProxy` with `UseJazorPathBase` followed by `UseJazorFrontend`. Remove the SpaProxy package and settings, Hosting Startup configuration, and custom Deno environment settings. by @devhxj

**问题修复 · Bug Fixes**

- 修正 Release 使用者的 `components/` 产物和 source map 路径，并修复 Pinia 运行时依赖。by @devhxj
- Fix `components/` artifact and source-map paths for Release consumers and correct Pinia runtime dependencies. by @devhxj

### Jazor 1.0.0-preview.5

**新增功能 · New Features**

- 首次发布 DateFns、VueUse、FloatingUi、VeeValidate、VueI18n、VueQuery、Monaco、VueDraggable、FilePond 和 WangEditor NuGet 包。by @devhxj
- Publish the first NuGet packages for DateFns, VueUse, FloatingUi, VeeValidate, VueI18n, VueQuery, Monaco, VueDraggable, FilePond, and WangEditor. by @devhxj

**问题修复 · Bug Fixes**

- 修正发布包集与 TDesign Icon 样式入口。旧 `ECMAScript.VuIcons` 项目改用 `ECMAScript.Lucide`。by @devhxj
- Correct the publishing package set and TDesign Icon stylesheet entry. Use `ECMAScript.Lucide` for projects using the retired `ECMAScript.VuIcons` binding. by @devhxj

## 2026-09-22

### Jazor 1.0.0-preview.4

**新增功能 · New Features**

- 主线新增日期、Vue composable、表单、国际化、服务端状态和交互组件绑定。这批新增 NuGet 包从 preview.5 开始提供。by @devhxj
- Add date, Vue composable, form, internationalization, server-state, and interactive component bindings to mainline. The new NuGet packages are available starting with preview.5. by @devhxj

**体验优化 · Improvements**

- **迁移**：将三参数 `[ECMAScript]` 改为 `[ECMAScript("<上游入口>")]` 和按需添加的 `[ECMAScriptName]`，清单同步改用真实入口并按 specifier 去重。将 `[Css]` 改为 `[Style]`，组件改用 `ComponentBase` 与 Vue marker。将 `jazor/packages/` 引用改为项目相对路径，移除成对生产向清单字段与 Emit `--clean`。见[完整迁移说明](https://github.com/devhxj/Jazor/blob/5a28d2ed/CHANGELOG.md#jazor-100-preview4)。by @devhxj
- **Migration**. Replace three-argument `[ECMAScript]` with `[ECMAScript("<upstream entry>")]` and `[ECMAScriptName]` as needed. Use real entry paths in manifests and deduplicate by specifier. Replace `[Css]` with `[Style]` and use `ComponentBase` plus the Vue marker for components. Change `jazor/packages/` references to project-relative paths and remove paired production manifest fields and Emit's `--clean`. See the [full migration notes](https://github.com/devhxj/Jazor/blob/5a28d2ed/CHANGELOG.md#jazor-100-preview4). by @devhxj

## 2026-09-16

### Jazor 1.0.0-preview.3

**问题修复 · Bug Fixes**

- 补齐属性、运算符、闭合泛型和 `as` 运行时歧义的分析器诊断。by @devhxj
- Complete analyzer diagnostics for properties, operators, closed generics, and ambiguous runtime `as` casts. by @devhxj

**其他变更 · Chores**

- **迁移**：将 Razor 与 C# 中的 `VueUi*` / `VueDataUi*` 改为 `Vd*`，例如 `VueUiDonut` → `VdDonut`。删除对旧 `ECMAScript.Blazor` 程序集的手工引用。by @devhxj
- **Migration**. Rename `VueUi*` / `VueDataUi*` to `Vd*` in Razor and C#, for example `VueUiDonut` → `VdDonut`. Remove manual references to the retired `ECMAScript.Blazor` assembly. by @devhxj

## 2026-09-15

### Jazor 1.0.0-preview.2

**体验优化 · Improvements**

- NuGet 包随程序集交付 ECMAScript 和 Vue 生态绑定的 XML 文档。by @devhxj
- Include XML documentation for ECMAScript and Vue ecosystem bindings in NuGet packages. by @devhxj

**问题修复 · Bug Fixes**

- Emit 保留输出目录被占用时的原始异常。by @devhxj
- Preserve the original Emit exception when the output directory is locked. by @devhxj

## 2026-09-14

### Jazor 1.0.0-preview.1

**其他变更 · Chores**

- 首个 1.0 预览版完成公共 API 冻结候选及实际消费验证，覆盖编译、Razor-to-Vue、SSR 和 Vue 绑定。从 0.60.0 升级无已知迁移要求。
- The first 1.0 preview reaches public API freeze-candidate status and verifies compiler, Razor-to-Vue, SSR, and Vue binding paths with real consumers. Upgrading from 0.60.0 has no known migration requirements.

## 2026-09-12

### Jazor 0.60.0

- 扩大发布候选的公共 API、Vue 绑定及 SPA/SSR 消费者门禁，并为 RazorVue 断链诊断添加 SARIF 输出。by @devhxj
- Expand release-candidate checks for public APIs, Vue bindings, and SPA/SSR consumers, and add SARIF output for RazorVue compilation-chain diagnostics. by @devhxj

## 2026-09-11

### Jazor 0.50.0

- `ECMAScript.Style` 支持用 `|` 组合 padding、transform 和 filter。Vuetify、TDesign Vue Next 和 Element Plus 升至 4.2.1、1.20.7 和 2.14.5。by @devhxj
- Compose padding, transforms, and filters with `|` in `ECMAScript.Style`. Vuetify, TDesign Vue Next, and Element Plus move to 4.2.1, 1.20.7, and 2.14.5. by @devhxj

### Jazor 0.40.0

- 刷新 WebIDL 与 Vue 运行时绑定。迁移时，将 `JazorFile`、`JazorDocument`、`JazorWindow`、`JazorHistory`、`JazorEvent`、`JazorLocation`、`JazorPropertyKey`、`JazorPropertyDescriptor` 分别改为 `FileRef`、`DocumentRef`、`WindowRef`、`HistoryRef`、`EventRef`、`LocationRef`、`PropertyKeyRef`、`PropertyDescriptorRef`，并按 Vue Router 5 API 更新调用。by @devhxj
- Refresh WebIDL and Vue runtime bindings. Migrate `JazorFile`, `JazorDocument`, `JazorWindow`, `JazorHistory`, `JazorEvent`, `JazorLocation`, `JazorPropertyKey`, and `JazorPropertyDescriptor` to `FileRef`, `DocumentRef`, `WindowRef`, `HistoryRef`, `EventRef`, `LocationRef`, `PropertyKeyRef`, and `PropertyDescriptorRef` respectively, and update callers to the Vue Router 5 API. by @devhxj
- 按维护者指定，从 0.35.0 直接发布 0.40.0，0.36–0.39 未发布。
- At the maintainer’s request, 0.40.0 followed 0.35.0 directly. Versions 0.36–0.39 were unpublished.

## 2026-09-10

### Jazor 0.35.0

- 支持嵌套循环中的带标签 `break` 和 `continue`，改善 JazorAdmin 登录和仪表盘体验，并升级开发基线至 .NET 11 RC1。by @devhxj
- Support labeled `break` and `continue` in nested loops, improve JazorAdmin sign-in and dashboards, and move the development baseline to .NET 11 RC1. by @devhxj

## 2026-09-09

### Jazor 0.34.1

- 为 `Jazor.Admin` 公共组件提供配对的 `.razor` 和 `.razor.cs` 文件，并统一侧栏可见性判断与条目渲染。by @devhxj
- Give public `Jazor.Admin` components paired `.razor` and `.razor.cs` files and align sidebar visibility checks with rendered entries. by @devhxj

### Jazor 0.34.0

- 迁移 Razor 标签、C# 引用、容器替换声明和自定义基类。将 `AdminLayout` → `JLayout`、`ApplicationFrame` → `JFrame`、`HeaderBar` → `JHeader`、`SidebarMenu` → `JSidebar`、`PageContainer` → `JPage`、`AdminBreadcrumb` → `JBreadcrumb`、`PageAction` → `JAction`、`AdminComponentBase` → `JComponentBase`、`AdminContentComponentBase` → `JContentComponentBase`。
- Update Razor tags, C# references, container replacement declarations, and custom base classes. Rename `AdminLayout` to `JLayout`, `ApplicationFrame` to `JFrame`, `HeaderBar` to `JHeader`, `SidebarMenu` to `JSidebar`, `PageContainer` to `JPage`, `AdminBreadcrumb` to `JBreadcrumb`, `PageAction` to `JAction`, `AdminComponentBase` to `JComponentBase`, and `AdminContentComponentBase` to `JContentComponentBase`.

### Jazor 0.33.0

- 为管理壳导航加入可本地化的无障碍标签，改善 Starter 操作反馈，并修复空路由目录解析失败。by @devhxj
- Add localizable accessibility labels to admin-shell navigation, improve Starter action feedback, and fix resolution of empty route catalogs. by @devhxj

## 2026-09-08

### Jazor 0.32.0

- SSR 首屏与 hydration 共享带版本的状态，支持强类型认证快照、浏览器 history 子集和有限的构造函数注入。明确诊断无效 provider 和重复 hydration，并修复 Windows 上偶发的 Emit 提交失败。
- Share versioned state across SSR and hydration, with typed authentication snapshots, a browser history subset, and limited constructor injection. Diagnose invalid providers and duplicate hydration, and fix intermittent Emit commit failures on Windows.

## 2026-09-06

### Jazor 0.31.2

- VuIcons 的 IDE 注释使用上游 `web-types.json`，VueDataUi 文档记录可追溯的上游说明来源。
- Use upstream `web-types.json` for VuIcons IDE documentation and document the traceable upstream sources for VueDataUi.

### Jazor 0.31.1

- Element Plus、TDesign 和 Vuetify 绑定在 IDE 中显示上游组件、属性、事件和插槽说明。
- Surface upstream component, prop, event, and slot documentation in IDEs for Element Plus, TDesign, and Vuetify bindings.

## 2026-09-04

### Jazor 0.31.0

- OpenIddict 应用管理改用强类型 TDesign 表单，提交失败时保留草稿，重置时恢复当前应用或所选预设。
- Use typed TDesign forms for OpenIddict application management, retain drafts on failed submission, and restore the current application or preset on reset.

## 2026-09-03

### Jazor 0.30.0

- 为 JazorAdmin 运营页面和 OpenIddict Scope 管理提供强类型 TDesign 表单。Wiki 使用生成的浏览器 import map，资源哈希不受工作区换行格式影响。
- Add typed TDesign forms to JazorAdmin operations and OpenIddict scope management. Wiki uses the generated browser import map, and resource hashes are stable across checkout line endings.

### Jazor 0.29.0

- JazorAdmin 提供 22 个可交互的 TDesign Starter 路由，并修复 RazorVue 状态中丢失结构化 record 属性默认值的问题。
- Deliver 22 interactive TDesign Starter routes in JazorAdmin and preserve structural-record property defaults in RazorVue state.

### Jazor 0.28.1

- 改善 JazorAdmin 的账户创建和密码重置表单，并在浏览器中验证提交、重置和列表刷新。
- Improve JazorAdmin account creation and password reset forms, with browser verification of submission, reset, and list refresh.

### Jazor 0.28.0

- 提供强类型 TDesign CRUD 快速入门，JazorAdmin 改为直接使用 TDesign 组件，并修复分析器对已映射事件访问器的误报。
- Add a typed TDesign CRUD quickstart, use TDesign components directly in JazorAdmin, and fix analyzer false positives for mapped event accessors.

## 2026-09-02

### Jazor 0.27.0

- 支持 Razor 中的强类型 TDesign 组件、同源导航拦截，以及由 `JazorSsrRequest.Providers` 提供的 SSR 和 hydration 属性注入。
- Support typed TDesign components in Razor, interception of same-origin navigation, and property injection in SSR and hydration through `JazorSsrRequest.Providers`.

## 2026-08-31

### Jazor 0.26.3

- 修复 Element Plus 缺少 Vue Router 包依赖的问题，并允许 NuGet 包说明包含分号。
- Fix the missing Vue Router package dependency in Element Plus and support semicolons in NuGet package descriptions.

### Jazor 0.26.0

- 同步升级全部 Jazor/ECMAScript 包并重新构建类库和宿主。将旧 provider、artifact 和独立 source-map catalog 迁移为 `manifest.json + dist/**` 或程序集内的 `Jazor.Generated.ModuleCatalog`。编写模块或组件的项目直接引用工具包，由最终可执行宿主执行 Emit。
- Upgrade all Jazor/ECMAScript packages together and rebuild libraries and hosts. Replace legacy provider, artifact, and separate source-map catalogs with `manifest.json + dist/**` or assembly-embedded `Jazor.Generated.ModuleCatalog`. Reference tooling directly from module or component projects and run Emit in the final executable host.

## 2026-08-28

### Jazor 0.25.0

- 将 CLR provider 从 `ECMAScript.Catalog` 迁移到 `Jazor.Artifacts.RuntimeProviderCatalog`，同步升级全部 Jazor 包并重建类库。作者项目和最终宿主直接引用工具，封装依赖使用 `exclude="Build,Analyzers"`。
- Migrate CLR providers from `ECMAScript.Catalog` to `Jazor.Artifacts.RuntimeProviderCatalog`, upgrade all Jazor packages together, and rebuild libraries. Reference tooling directly from authoring projects and the final host, and use `exclude="Build,Analyzers"` for wrapper-package tooling dependencies.

### Jazor 0.24.0

- 扩展 DOM 事件的只读属性映射，并将 Blazor CLR 映射集中于 `Jazor.CLR`。浏览器 API 通过强类型 ECMAScript/WebIDL 绑定调用。
- Expand read-only DOM event mappings and centralize Blazor CLR mappings in `Jazor.CLR`. Call browser APIs through typed ECMAScript/WebIDL bindings.

## 2026-08-26

### Jazor 0.23.0

- 统一 ECMAScript 外部绑定协议。将 `LibraryComponentAttribute` 和 `VueLibraryComponentAttribute` 迁移为 `[ECMAScript("package", Transform.Component, "Export")]`，使用默认导出时省略第三个参数。
- Unify ECMAScript external binding metadata. Replace `LibraryComponentAttribute` and `VueLibraryComponentAttribute` with `[ECMAScript("package", Transform.Component, "Export")]` and omit the third argument for a default export.

## 2026-08-25

### Jazor 0.22.0

- 为 RazorVue 组件声明 `ComponentBase`、`IVueComponent` 及导入描述。将触发 `JAZORVGA021` 的内置 Blazor UI 标签迁移到自定义组件或 TDesign、Vuetify、Element Plus 绑定。
- Declare `ComponentBase`, `IVueComponent`, and import metadata for RazorVue components. Replace built-in Blazor UI tags that report `JAZORVGA021` with custom components or TDesign, Vuetify, or Element Plus bindings.

### Jazor 0.21.0

- 新增 `Queue<T>` 和 `Stack<T>` 核心运行时操作，并修正数值、集合、字符串和日期行为。
- Add core `Queue<T>` and `Stack<T>` runtime operations and correct numeric, collection, string, and date behavior.

## 2026-08-24

### Jazor 0.20.0

- Vue/Razor 项目需直接引用同版本 `Jazor.Vue`。将 `JPropertyKey` 和 `JSPropertyDescriptor` 改为 `JazorPropertyKey` 和 `JazorPropertyDescriptor`。浏览器通用错误使用受支持的 `System.Exception`。
- Vue/Razor projects must directly reference the matching `Jazor.Vue` package. Rename `JPropertyKey` and `JSPropertyDescriptor` to `JazorPropertyKey` and `JazorPropertyDescriptor`, and use the supported `System.Exception` surface for general browser errors.

## 2026-08-21

### Jazor 0.19.0

- 支持浏览器 `NavigationManager.NotFound()`、`OnNotFound` 和返回 URL 支持的 `System.Uri` 的 `ToAbsoluteUri`。
- Support browser `NavigationManager.NotFound()`, `OnNotFound`, and a URL-backed `System.Uri` from `ToAbsoluteUri`.

## 2026-08-20

### Jazor 0.18.0

- 支持 `Global.IsUndefined`、导航刷新和 Razor 泛型组件。将 `Files` 和 `Window` 改为 `JazorFile` 和 `JazorWindow`，将旧 JazorAdmin Starter 路由书签迁移到参考应用的门户、IAM 和平台运营路由。
- Support `Global.IsUndefined`, navigation refresh, and generic Razor components. Rename `Files` and `Window` to `JazorFile` and `JazorWindow`, and move bookmarks from retired JazorAdmin Starter routes to the reference application's portal, IAM, and platform operations routes.

## 2026-08-18

### Jazor 0.16.3

- 编译器和 RazorVue 的发布验收门槛提高到 97% 分支覆盖率。
- Raise the compiler and RazorVue release gates to 97% branch coverage.

## 2026-08-17

### Jazor 0.16.2

- 保留 RazorVue 组件继承中的初始化与生命周期顺序，并支持已验证循环中的普通 `break` 和 `continue`。
- Preserve RazorVue initialization and lifecycle order in component inheritance and support ordinary `break` and `continue` in verified loops.

### Jazor 0.16.1

- 修复 RazorVue 动态插槽的父组件上下文和循环键，并保留集合初始化器的 `Add` 映射。
- Fix parent context in dynamic RazorVue slots and preserve loop keys and mapped `Add` calls in collection initializers.

### Jazor 0.16.0

- RazorVue 生成错误使用稳定且可定位的 `JAZORVGA020`–`026` 诊断，组件持有的运行时类可通过 Vue 深层代理使用。
- Report RazorVue generation errors through stable, source-located `JAZORVGA020`–`026` diagnostics and support runtime classes held by components through Vue deep proxies.

## 2026-08-15

### Jazor 0.15.0

- 发布 Vue Devtools、VueDataUi 和 VuIcons 绑定，升级 Pinia 至 4.0.3、Testing 至 2.0.1，并扩展 Razor 循环支持。升级时移除 `TestingOptions.WritableComputed`。
- Ship Vue Devtools, VueDataUi, and VuIcons bindings, upgrade Pinia to 4.0.3 and Testing to 2.0.1, and expand Razor loop support. Remove `TestingOptions.WritableComputed` when upgrading.

## 2026-08-14

### Jazor 0.14.0

- 优化 RazorVue 文本、列表和插槽更新，并使用常驻 DenoHost SSR 工作进程。参数生命周期依赖属性浅层快照，需要触发更新时替换引用。
- Optimize RazorVue text, list, and slot updates and use persistent DenoHost workers for SSR. Parameter lifecycle callbacks use shallow prop snapshots. Replace a reference to trigger an update for changes within it.

## 2026-08-13

### Jazor 0.13.0

- 验证 Windows SPA 的独立 NuGet 发布与 PathBase，修复调试产物目录选择、CSS 参数数组及浮点小数舍入。
- Verify standalone NuGet SPA publishing and PathBase on Windows, and fix debug artifact-root selection, CSS parameter arrays, and floating-point decimal rounding.

## 2026-08-12

### Jazor 0.12.0

- 将自定义产物从 `wwwroot/jazor/` 移到项目根目录的 `jazor/` 或配置显式产物根目录。将 `AddJazorSSR`/`UseJazorSSR` 改为 `AddJazorSsr`/`UseJazorSsr`，`AddJazorDevelopmentReload`/`UseJazorDevelopmentReload` 改为 `AddJazorReload`/`UseJazorReload`，`UseJazorDevelopmentAssets`/`UseJazorWebAssets` 改为 `UseJazorArtifacts`/`UseJazorAssets`。更新对应选项类型，并改用 `lower_snake_case` 的 CSS API。
- Move custom artifacts from `wwwroot/jazor/` to project-root `jazor/` or configure an explicit artifact root. Rename `AddJazorSSR`/`UseJazorSSR` to `AddJazorSsr`/`UseJazorSsr`, `AddJazorDevelopmentReload`/`UseJazorDevelopmentReload` to `AddJazorReload`/`UseJazorReload`, and `UseJazorDevelopmentAssets`/`UseJazorWebAssets` to `UseJazorArtifacts`/`UseJazorAssets`. Update the corresponding options types and migrate CSS-facing members to `lower_snake_case`.

### Jazor 0.11.0

- Element Plus 绑定升级至 2.14.4，增加强类型 Transfer 虚拟滚动参数。分析器更早报告不受支持的具体外部类型。
- Upgrade Element Plus bindings to 2.14.4 with typed Transfer virtual-scroll parameters and diagnose unsupported concrete external types earlier.

## 2026-08-11

### Jazor 0.10.0

- 刷新 WebIDL 与 CSS 绑定。将 C# 源码中的 `ECMAScript.File` 改为 `ECMAScript.Files`。
- Refresh WebIDL and CSS bindings. Replace `ECMAScript.File` with `ECMAScript.Files` in C# source.

### Jazor 0.9.0

- 将 Vue 3 核心绑定包和命名空间从 `ECMAScript.Vue3` 改为 `ECMAScript.Vue`，将宿主类型 `Vue3` 改为 `Vue`，并重建使用 `Jazor.Generated.VueRenderCatalog` 的程序集。
- Rename the Vue 3 core binding package and namespace from `ECMAScript.Vue3` to `ECMAScript.Vue`, rename the `Vue3` host type to `Vue`, and rebuild assemblies using `Jazor.Generated.VueRenderCatalog`.

### Jazor 0.8.4

- 将文档整合为概览、架构、指南、路线图与历史，并统一安装、入门、包配置和示例入口。
- Organize the documentation into overview, architecture, guides, roadmap, and history, with consistent installation, quickstart, package, and sample entry points.

## 2026-08-10

### Jazor 0.8.0

- ECMAScript 默认保留 C# 作者名称。通过 `Description("@#...")` 或 `ECMAScriptName` 声明显式 JavaScript 名称，并更新依赖隐式 prop、事件或插槽名推断的代码。
- Preserve authored C# names in ECMAScript. Declare JavaScript names explicitly with `Description("@#...")` or `ECMAScriptName` and update code that depended on inferred prop, listener, or slot names.

### Jazor 0.7.0

- 为开发 reload 提供 `JazorHmr.accept(moduleId, handler)`，由回调处理经过验证的模板模块更新。公共 Vue 绑定审计门槛提高到 90%。
- Add `JazorHmr.accept(moduleId, handler)` for handling verified template-module updates during development and raise the public Vue binding audit gate to 90%.

### Jazor 0.6.0

- 开发 reload 提供可取消的 `jazor:module-update` 浏览器事件，并单独验证每个 Vue 绑定包的 80% 契约门槛。
- Add an opt-in, cancellable `jazor:module-update` browser event for development reload and verify each Vue binding package against an independent 80% contract gate.

### Jazor 0.5.0

- 将 RazorVue 发布门槛提高到 96% 分支覆盖率，并补充直接渲染、泛型插槽和导入边界验证。
- Raise the RazorVue release gate to 96% branch coverage and expand verification of direct rendering, generic slots, and import boundaries.

## 2026-08-09

### Jazor 0.4.0

- RazorVue 通过 .NET Razor Source Generator 发布门禁及本地 NuGet 浏览器验证，DenoHost 升级至 2.9.5。
- Pass the RazorVue release gate against the Razor Source Generator and local NuGet browser consumers, and upgrade DenoHost to 2.9.5.

## 2026-08-06

### Jazor 0.3.2

- 修复缺失的 `@pinia/testing` 浏览器资源与许可证，升级 Pinia 至 3.0.4，并修复应用模块的 manifest 解析。
- Package missing `@pinia/testing` browser assets and license, upgrade Pinia to 3.0.4, and fix manifest resolution for application modules.

### Jazor 0.3.0

- 通过 NuGet 提供 Vue 3、Vue Router、Pinia、Vuetify、Element Plus 和 TDesign 的本地浏览器资源。将旧组件属性和插槽元数据迁移至标准 Razor 参数、`EventCallback<T>` 和 `RenderFragment`，将原生联合的 `From(...)` 调用改为直接赋值。
- Ship local browser assets for Vue 3, Vue Router, Pinia, Vuetify, Element Plus, and TDesign through NuGet. Replace legacy component prop and slot metadata with ordinary Razor parameters, `EventCallback<T>`, and `RenderFragment`, and replace native-union `From(...)` calls with direct assignment.

## 2026-08-05

### Jazor 0.1.48

- 生成 JavaScript 时排除 SQLite 等依赖的原生 DLL，避免 RazorVue 构建失败。
- Exclude native DLLs from dependencies such as SQLite during emit to prevent RazorVue build failures.

### Jazor 0.1.47

- 外部 ECMAScript 代理支持模块的默认导出。
- Support default module exports in external ECMAScript host proxies.

### Jazor 0.1.46

- 随包提供与编译器 Acornima 1.7.0 ABI 匹配的分析器程序集，修复 Razor 编译时的 `MethodNotFoundException`。
- Ship analyzer assemblies matching the compiler’s Acornima 1.7.0 ABI to fix `MethodNotFoundException` during Razor compilation.

# Changelog

本文件按日期记录发布与面向用户的变更。它保留版本演进历史，不替代当前产品契约、测试结果或架构文档。

## 2026-11-30

### 未发布 | Unreleased

中文 | English

#### 体验优化

- 字符串插值支持普通枚举的名称、Flags 组合、十进制和定宽十六进制格式。无法用名称表示的值按底层数值显示。by @codex
- 结构化 record 的索引器和双参数 `Add` 初始化器现在支持运行时字符串和数值键。键和值各求值一次，与普通成员和 spread 保持源码顺序。by @codex
- 解构声明、赋值和 `foreach` 现在支持 Roslyn 选中的扩展 `Deconstruct`。支持嵌套输出，保留左侧接收者、右侧表达式和属性 setter 的执行顺序。by @codex
- `foreach (var (x, y) in values)` 现在可以调用普通类的实例 `Deconstruct`。嵌套解构保留调用顺序，每轮创建的闭包能读到当轮的变量。by @codex
- 源码类的 `this[Range]` 支持读写。列表模式 `[head, .. var rest, tail]` 会把 `1..^1` 交给选中的切片 getter，保留从末尾计数的边界和访问器的副作用。by @codex
- 源码抽象类现在支持实例方法和属性。基类引用与方法组会调用派生类的重写，分别在不同层级实现的 getter 和 setter 也能一起使用。by @codex
- 源码类可以显式实现 `IDisposable` 和 `IAsyncDisposable`。在 C# 模块和 Jolt 组件中，`using` 和 `await using` 会调用对应的清理方法，包括经由接口或基类引用使用的资源。by @codex
- C# 快速入门分别演示用 F5 或 `dotnet watch` 调试 Vue 页面，以及在 JavaScript 中调用 C# 方法。每个示例都给出了可检查的运行结果。by @codex
- 对源码接口使用 `is`、声明模式和 `as` 时，编译器支持由具体类型或泛型约束确定的判断，并在无法确定结果时标出源类型和目标接口。by @codex
- `checked((char)value)` 现在支持定宽整数、`float` 和 `double`，越界时抛出溢出错误。`long` 和 `ulong` 的 `unchecked` 转换能保留正确的低 16 位。by @codex
- 可以在模块和成员类中声明委托，并将 lambda 或方法组赋给它。返回 `ref` 或 `ref readonly` 的委托在绑定或调用处报告编译错误。by @codex
- 同模块派生类可以在 `base(...)` 和主构造函数的基类调用中使用具名参数。实参按源码顺序求值一次，省略的可选参数沿用基类默认值。by @codex
- 泛型代码中的 `is T`、声明模式和 `as T` 可以处理静态可证明的匹配和空值。已知 `T` 为引用类型时，`default(T)` 生成 `null`。需要具体构造器、类型令牌或默认值时，诊断会指出对应表达式和可用的调用方写法。by @codex

#### 问题修复

- 结构化 record 的自定义属性访问器现在会在读写、初始化或解构处报告错误，避免静默跳过 `field` 的更新及其他副作用。by @codex
- 把另一模块导出的静态字段作为 `ref` 或 `out` 实参时，编译器现在会在字段引用处报告只读绑定。可通过声明模块的属性 setter 或方法更新该字段。by @codex
- 字段式事件委托使用按引用参数或返回值时，编译错误现在标出事件名称，区分参数修饰符，并解释处理程序之间的共享位置或引用返回要求。by @codex
- 没有订阅者时，取值表达式 `Changed?.Invoke(...)` 现在返回 C# 的 `null`，并跳过实参求值。by @codex
- Wiki 的中文章节链接现在可以直接打开或从其他页面跳转到对应标题。by @codex
- 修复 C# 指针运算可能生成错误 JavaScript 的问题。编译器现在会拒绝这些运算，构建诊断也会标出引发错误的指针或动态表达式，包括写在另一个文件里的 `partial` 类成员。by @codex
- `stackalloc` 编译错误现在标出分配表达式，并根据目标是指针还是 `Span<T>` / `ReadOnlySpan<T>` 给出原因。by @codex
- 编译器会在 `[InlineArray]` 的索引、复制、初始化和转换处报告缺少的 CLR 存储语义。`sizeof` 直接采用 C# 编译期确定的字节数，无法确定时会指出具体类型。by @codex
- 修复 `object` 上的 record 模式可能误匹配另一个同形类型的问题。对静态类型已知的可空 record 使用位置模式时，空值现在会匹配失败。by @codex
- 可空元组可以直接用位置模式匹配。依赖运行时 `ITuple` 的模式会标出源码位置，包括泛型约束和空位置模式 `()`。位置与属性组合使用时，先匹配解构输出，位置匹配失败时跳过属性读取。by @codex
- 类声明了 CLR 终结器（`~C()`）时，编译器现在标出终结器的源码位置，并提示如何用 `using` 或显式方法清理资源。by @codex

Improvements

- Interpolated enum values now support member names, flag combinations, decimal values and fixed-width hexadecimal. Values without a matching name or flag combination display their underlying number. by @codex
- Structural record initializers now accept runtime string and numeric keys through typed indexers and two-argument `Add` methods. Keys and values each run once, in source order with named members and spreads. by @codex
- Deconstruction declarations, assignments, and `foreach` now call the extension `Deconstruct` selected by Roslyn. Nested outputs preserve the evaluation order of assignment targets, the source expression, and property setters. by @codex
- `foreach (var (x, y) in values)` now supports instance `Deconstruct` methods on ordinary classes. Nested calls run in order, and closures retain their iteration's values. by @codex
- Source-defined `this[Range]` indexers support reads and writes. A list pattern such as `[head, .. var rest, tail]` passes `1..^1` to the selected getter, preserving from-end bounds and accessor side effects. by @codex
- Source abstract classes support instance methods and properties. Calls and method groups bound through a base reference reach the concrete override, including properties whose getter and setter are implemented at different levels of the hierarchy. by @codex
- Source classes can implement `IDisposable` and `IAsyncDisposable` explicitly. C# modules and Jolt components honor those implementations in `using` and `await using`, including when a resource is accessed through an interface or base class. by @codex
- The C# quickstarts show how to debug a Vue page with F5 or `dotnet watch` and how to call a C# method from JavaScript. Each example includes the expected result. by @codex
- `is`, declaration patterns, and `as` support source interfaces when concrete types or generic constraints establish compatibility. Diagnostics identify both types when the result cannot be determined. by @codex
- `checked((char)value)` supports fixed-width integers, `float`, and `double`, and throws on overflow. Unchecked casts from `long` and `ulong` preserve the low 16 bits. by @codex
- Modules and member classes can declare delegate types for lambdas and method groups. Binding or calling a delegate with a `ref` or `ref readonly` return produces a diagnostic at the expression. by @codex
- Derived classes can use named arguments in base constructor calls, including in primary constructors. Arguments run once in source order and omitted parameters use the base constructor’s defaults. by @codex
- Generic `is T`, declaration patterns, and `as T` handle statically provable matches and null values. When `T` is known to be a reference type, `default(T)` emits `null`. Diagnostics identify expressions that require a concrete constructor, type token, or default value and explain how to supply it. by @codex

Bug Fixes

- Structural record reads, writes, initializers and deconstruction now diagnose custom property accessors that would skip backing-field updates or other side effects. by @codex
- Passing a static field exported by another module as a `ref` or `out` argument now reports the read-only binding at the field reference. Use a setter or method on the declaring module to update the field. by @codex
- Field-like events with by-reference delegate signatures now report the event name and identify the parameter modifier or the reference returned by the last handler. by @codex
- A value-returning `Changed?.Invoke(...)` now yields C# `null` when the event has no subscribers and skips argument evaluation. by @codex
- Wiki links to Chinese headings now reach the intended section, both from a direct URL and from another page. by @codex
- Fixed pointer operations that could compile to incorrect JavaScript. The compiler now rejects them, and build diagnostics point to the failing pointer or dynamic expression, including in a partial class member declared in another file. by @codex
- `stackalloc` diagnostics now highlight the allocation and explain the constraint for pointer or `Span<T>` / `ReadOnlySpan<T>` targets. by @codex
- Diagnostics for `[InlineArray]` identify the unsupported storage operation at the index, copy, initialization, or conversion. `sizeof` emits the C# compile-time byte count and identifies the type when that count is unavailable. by @codex
- Fixed record patterns on `object` that could match a different type with the same properties. Positional patterns on a statically typed nullable record now reject null before reading its members. by @codex
- Positional patterns support nullable tuples and report the source location when a match requires runtime `ITuple`, including constrained generic inputs and the empty `()` pattern. Combined patterns match deconstruction outputs first and skip property getters when a position fails. by @codex
- When a class declares a CLR finalizer (`~C()`), the compiler points to the declaration and explains how to clean up with `using` or an explicit method call. by @codex

## 2026-11-28

### Jazor 2.7.5

中文 | English

#### 体验优化

- ASP.NET Core 项目启动 Jolt 时复用已经验证的组件构建产物，并在 Vite 启动后预热首次增量编译。保存静态模板文本时可只重新发射受影响的组件，保留页面上已挂载组件的状态。by @codex

#### 问题修复

- 修复开发会话中浏览器 C# 生成物过期的问题。保存项目或引用项目中的浏览器 C# 后，Jolt 更新对应的 Vite 模块及其源映射。编译失败时保留上一次成功结果，修正后可再次保存。by @codex
- 修复 `.jazor` 的 `@code` 中条件编译使用错误分支的问题。构建、热更新和编辑器分析均读取宿主项目的预处理器常量。by @codex
- 修复链接源码的编译和发布问题，包括模块导入、源映射路径及编译输入变动后继续使用过期文件。by @codex
- 修复 Vite 插件通过相对路径监听项目外文件时，修改该文件后发布仍保留旧内容的问题。by @codex
- Jolt 生成的组件与浏览器 C# 模块现在共用 `clr/` 下的运行时文件。升级后完整构建一次，让组件导入和运行时文件一起更新。by @codex
- 修复普通 C# npm 投影无法发现部分真实调用及其依赖类型的问题，并在签名变动后重新投影。by @codex
- 修复 Jolt 编辑器对 HTML 转义文本和部分 C# 嵌入语法的语义着色与协议读取问题。by @codex

Improvements

- Jolt reuses verified component outputs when an ASP.NET Core project starts and prepares its first incremental compilation after Vite starts. Saving a static template text edit can emit only the affected component and preserve mounted component state. by @codex

Bug Fixes

- Fixed stale browser C# outputs in development sessions. Saving browser C# in the project or a referenced project updates the corresponding Vite modules and source maps. Compilation failures preserve the last successful result, and a subsequent save can retry. by @codex
- Fixed conditional compilation in `.jazor` `@code` selecting the wrong branch. Build, hot reload, and editor analysis all use the host project's preprocessor symbols. by @codex
- Fixed build and publish issues for linked sources, including module imports, source map paths, and stale files after compilation inputs change. by @codex
- Fixed stale publish output after editing an external file that a Vite plugin watches through a relative path. by @codex
- Generated Jolt components and browser C# modules now share the runtime files under `clr/`. Run a full build after upgrading to refresh component imports and runtime files together. by @codex
- Fixed ordinary C# npm projection missing some calls and their dependent types, and refreshed projections when signatures change. by @codex
- Fixed Jolt editor issues with semantic highlighting of escaped HTML text and some embedded C# syntax, as well as language server message handling. by @codex

## 2026-11-27

### Jazor 2.7.4

中文 | English

#### 其他变更

- **单次补丁破坏性迁移。** 维护者指定从 2.7.2 直接发布 2.7.4，跳过 2.7.3。将 2.7.2 的 `AddJazorFrontend` / `UseJazorFrontend` 改为 `AddJazorSPA` / `UseJazorSPA`，显式引用的 `JazorFrontendExtensions`、`JazorFrontendOptions`、`JazorFrontendUrls` 改用对应的 `JazorSPA` 类型。`UseJazorPathBase` 调用保持原样。by @codex
- 移除独立浏览器刷新。删除 `AddJazorReload`、`UseJazorReload`、`JazorReloadOptions`、`JazorHmrMapping` 及对 `/@jazor/client`、`/@jazor/reload` 的引用。Vue 项目改用 `AddJazorSPA` / `UseJazorSPA` 接入 Jolt 热更新，普通 C# 模块应用可继续使用通用 Vite 集成。by @codex
- Vue 项目的 Emit 和 Jolt 共用 `JazorDir`，默认为项目下的 `.jazor/`。入口和导入改用模块声明路径，例如 `/components/app-bootstrap.js`。Vite 输出到生成根的 `dist/`，ASP.NET Core 将浏览器资产发布到 `wwwroot/`。by @codex

#### 体验优化

- ASP.NET Core Vue 项目按 F5 或运行 `dotnet run` 即可随宿主启动 Jolt。保存 `.jazor` 和浏览器 C# 源码可触发热更新，包括引用项目中的模块。生产环境支持直接访问前端深链接，保留的后端路由前缀可通过 `options.Fallback.ExcludedPathPrefixes` 配置。by @codex
- `.jazor` 编辑器读取宿主工程纳入编译的 C# 文件，普通工程源码无需再手工列入 `jolt.csharpSources`。Jero 示例使用公共 SPA 宿主和项目源码布局。by @codex
- C# 模块可通过 `Global.Import<TModule>(specifier)` 按需加载类型化的模块。Jero 将编辑器和设计器延迟到相应页面加载，并在菜单、主题和通知更新之间复用侧栏导航。by @codex
- Vite 开发会话复用 Emit 模块清单和 npm 包边界查询。在开发期间新增、替换或移除包清单会更新解析结果。by @codex

#### 问题修复

- 修复 Windows 生产打包时，绝对和相对导入同一模块会产生两份模块状态的问题。by @codex
- 修复 ASP.NET Vue 项目显式设置 `JazorMode` 时，独立 Emit 与 Jolt 重复处理生成目录的问题。Jolt 发布仅包含 Vite 的浏览器构建产物。by @codex
- Jolt 启动失败时，ASP.NET Core 宿主会报告子进程退出码及启动错误。by @codex
- 修复源码引用的 Jolt 工具依赖更新后仍发布旧浏览器包，以及 Jero 打印设计器、支付金额和二维码操作读错 JavaScript 属性的问题。by @codex

Other Changes

- **One-time breaking migration in a patch.** The maintainer chose to release 2.7.4 directly after 2.7.2, skipping 2.7.3. Replace the 2.7.2 methods `AddJazorFrontend` and `UseJazorFrontend` with `AddJazorSPA` and `UseJazorSPA`. Change explicit references to `JazorFrontendExtensions`, `JazorFrontendOptions`, and `JazorFrontendUrls` to their `JazorSPA` counterparts. Keep existing `UseJazorPathBase` calls. by @codex
- Standalone browser reload has been removed. Delete `AddJazorReload`, `UseJazorReload`, `JazorReloadOptions`, `JazorHmrMapping`, and references to `/@jazor/client` and `/@jazor/reload`. Vue projects use `AddJazorSPA` and `UseJazorSPA` for Jolt HMR. Ordinary C# module applications can continue to use the generic Vite integration. by @codex
- Emit and Jolt share `JazorDir` in Vue projects. It defaults to `.jazor/` under the project. Update entries and imports to the declared module paths, such as `/components/app-bootstrap.js`. Vite builds into `dist/` under the generated root, and ASP.NET Core publishes the browser assets to `wwwroot/`. by @codex

Improvements

- Press F5 or run `dotnet run` to start Jolt with an ASP.NET Core Vue host. Saving `.jazor` components or browser C# sources can trigger HMR, including for modules in referenced projects. Production hosts support direct navigation to SPA deep links. Set `options.Fallback.ExcludedPathPrefixes` for reserved backend route prefixes. by @codex
- The `.jazor` editor reads C# sources included in the host project's compilation. Regular project sources no longer need manual entries in `jolt.csharpSources`. The Jero sample uses the shared SPA host API and project source layout. by @codex
- C# modules can load typed exports on demand with `Global.Import<TModule>(specifier)`. Jero loads editors and designers on the pages that use them and reuses sidebar navigation across account menu, theme and notification updates. by @codex
- Vite development sessions reuse the Emit inventory and npm package boundary lookups. Adding, replacing or removing a package manifest during development updates resolution. by @codex

Bug Fixes

- Fixed Windows production builds creating two copies of module state when absolute and relative imports pointed to the same module. by @codex
- Fixed standalone Emit and Jolt both processing the generated root when an ASP.NET Vue project explicitly set `JazorMode`. Jolt publish now includes Vite's browser build output. by @codex
- ASP.NET Core reports the Jolt child process exit code and startup error when Jolt fails to start. by @codex
- Fixed stale browser bundles after a source-built Jolt tool dependency changed. Corrected JavaScript property mappings in Jero's print designer, payment amounts and QR payment action. by @codex

## 2026-11-26

### Jazor 2.7.2

中文 | English

#### 体验优化

- `@code`、`@if` 等指令可在空白标记行或键入 `@` 时补全。HTML 开始标签可补全常用属性和 DOM 事件。by @devhxj
- 键入 `@using Npm.` 可选择项目声明的 npm 依赖。Jolt 可先提供已知的组件名，声明就绪后提供类型化参数、事件和原始声明导航。by @devhxj
- 从 `.jazor` 按 F12 可跳到 `jolt.csharpSources` 选中的共享 C# 声明。VS Code 使用未保存的共享 C# 编辑，Visual Studio 在共享文件保存、新增或删除后更新。by @devhxj
- 首次从 npm 组件按 F12 后继续编辑时，补全、语义着色和查找引用可复用已有的项目分析，缩短后续请求的等待时间。by @devhxj

#### 问题修复

- 修复生产编译错误导致 Jolt 编辑器请求失败的问题。组件尚未写完时，仍可查看已经能绑定的符号。by @devhxj
- 修复普通 C# 的 npm 投影将缺失文件传给实际运行编译器的设计时构建的问题。编辑器仍可发现打开项目后新建的根清单和锁文件。by @devhxj
- npm 元数据查询现在直接在进程内运行，修复项目临时脚本遇到“拒绝访问”时组件补全和定义导航失效的问题。by @devhxj

Improvements

- Complete directives such as `@code` and `@if` on a blank markup line or after typing `@`. HTML start tags offer common attributes and DOM events. by @devhxj
- Type `@using Npm.` to choose from the project's declared npm dependencies. Jolt can offer known component names before the declarations are ready, then provide typed parameters, events, and original declaration navigation. by @devhxj
- Press F12 in `.jazor` to navigate to shared C# declarations selected by `jolt.csharpSources`. VS Code uses unsaved shared C# edits. Visual Studio refreshes when shared files are saved, added, or deleted. by @devhxj
- When editing after the first F12 on an npm component, completion, semantic highlighting, and find references can reuse project analysis to shorten subsequent requests. by @devhxj

Bug Fixes

- Fixed Jolt editor requests that could fail because of production compilation errors. Incomplete components still offer editor information for symbols that bind. by @devhxj
- Fixed ordinary C# npm projection passing missing files to design-time builds that execute the compiler. Editors can still discover the root manifest and lockfile when they are created after the project opens. by @devhxj
- npm metadata queries now run in process, fixing missing component completions and definitions when access to a temporary script in the project was denied. by @devhxj

## 2026-11-25

### Jazor 2.7.1

中文 | English

#### 新增功能

- **破坏性变更，按维护者指定的补丁版本发布。** 手写绑定用 `[Boundary]` 指定 JavaScript 宿主名称的拼接终点。将原来用于截断的空别名替换为 `[Boundary]`，删除数据 record 上多余的空别名，并重新编译使用旧规则的绑定 DLL。by @devhxj

#### 体验优化

- 普通 C# 和 Jolt 组件在声明位置报告空名称错误 `JAZOR009`，包括 `[ECMAScriptName("")]` 和 `[Description("@#")]`。`[String]` 枚举字段可用 `[ECMAScriptName("")]` 表示实际的空字符串值。by @devhxj
- 新增 [Jero 管理应用示例](samples/Jero/README.md)，演示用 C# 和 `.jazor` 实现登录、路由、CRUD 页面和表单，并按需加载 Office 预览、Monaco 和打印设计器。by @devhxj

New Features

- **Breaking change, released as a patch at the maintainer’s request.** Use `[Boundary]` on the handwritten binding container where JavaScript host-name qualification stops. Replace empty aliases used for this purpose, remove redundant empty aliases from data records, and rebuild binding DLLs that used the previous convention. by @devhxj

Improvements

- C# and Jolt components report `JAZOR009` at the declaration for empty aliases, including `[ECMAScriptName("")]` and `[Description("@#")]`. A field on a `[String]` enum can use `[ECMAScriptName("")]` for the empty string value. by @devhxj
- The [Jero administration sample](samples/Jero/README.en.md) demonstrates sign-in, routing, CRUD pages, and forms in C# and `.jazor`, with on-demand Office previews, Monaco, and the print designer. by @devhxj

## 2026-11-24

### Jazor 2.7.0

中文 | English

#### 新增功能

- **发布补充。** JetBrains Rider 2026.3 可从磁盘安装 `jolt-rider-2.7.0.zip`，通过 Jolt 语言服务编辑 `.jazor` 文件。普通 `.cs` 文件仍由 Rider 的 C# 工具处理。[安装说明](editors/jolt-rider/README.md) by @devhxj
- npm 投影支持传统 `module` ESM 入口、命名空间内可调用的 `const` 别名，以及函数导出的附属成员。例如，可通过 `ElMessageMembers.Success(text)` 调用 Element Plus 的成功提示。by @devhxj
- 同一个 Web 工程中的浏览器 C# 可以从源码所在的子工作区使用 npm 投影。宿主打包目标可以依赖 `JazorDebug` 取得原始 ES 模块，再由 Jolt 生成部署资产。by @devhxj
- 普通 C# 和 Jolt 编辑器可在悬停和参数提示中显示 npm 声明的 JSDoc。更新上游声明中的说明后，编辑器会刷新相关文档。by @devhxj

#### 体验优化

- Jazor SDK 和 Jolt 共用用户级 npm 投影缓存。独立工作区可复用已验证的声明和生成代码，编辑器仍指向本项目实际安装的声明。by @devhxj
- Jolt 可在一次 TypeScript 查询中读取同一包入口下多个 Vue 组件的契约。开发时，只改变渲染方法体的静态文字或普通属性编辑可以复用其他组件的语法树和模块，包括路由页面和布局。by @devhxj
- Web 宿主可以还原仅供后端使用的多 RID 依赖。浏览器模块实际使用外部成员时，Jazor 会检查所需实现程序集的唯一性。by @devhxj

#### 其他变更

- **破坏性变更。** 移除 `ECMAScriptUndefinedDefaultAttribute` 和 `ECMAScriptUndefinedArgumentAttribute`。用新 SDK 重新生成 npm 绑定并重新编译包含这些绑定的 DLL。手写绑定如需区分省略实参与显式默认值，请在没有 CLR 默认值的可选形参上使用 `[System.Runtime.InteropServices.Optional]`。需要省略中间参数时，使用强类型重载，将实参转发到原有 JavaScript 参数位置。by @devhxj
- 直接调用 Jolt 编译器的工具需移除对 `JoltCompileOptions.NpmProjectionCacheDirectory` 的赋值。Jazor 自动管理用户级投影缓存。by @devhxj

New Features

- **Release addition.** Install `jolt-rider-2.7.0.zip` from disk in JetBrains Rider 2026.3 to edit `.jazor` files with the Jolt language server. Ordinary `.cs` files continue to use Rider’s C# tooling. [Installation](editors/jolt-rider/README.md) by @devhxj
- npm projection supports legacy `module` ESM entry points, callable `const` aliases in namespaces, and members attached to exported functions. For example, use `ElMessageMembers.Success(text)` to show an Element Plus success message. by @devhxj
- Browser C# in a Web project can use npm projection from a child workspace that owns the source files. Host packaging targets can depend on `JazorDebug` to obtain raw ES modules before Jolt produces deployment assets. by @devhxj
- Editors for ordinary C# and Jolt can show npm declaration JSDoc in hover and parameter help. Editing the upstream declaration documentation refreshes the displayed text. by @devhxj

Improvements

- The Jazor SDK and Jolt share a user-level npm projection cache. Independent workspaces can reuse verified declarations and generated code, while editor navigation points to the package installed in the current project. by @devhxj
- Jolt can read contracts for multiple Vue components from one package entry in a single TypeScript query. During development, edits to static text or ordinary properties that change only the render method body can reuse other components’ syntax trees and modules, including when editing routed pages and layouts. by @devhxj
- Web hosts can restore multi-RID dependencies used only by the backend. Jazor checks that the required implementation assembly is unique when a browser module actually uses an external member. by @devhxj

Chores

- **Breaking change.** Removed `ECMAScriptUndefinedDefaultAttribute` and `ECMAScriptUndefinedArgumentAttribute`. Regenerate npm bindings with the new SDK and rebuild DLLs that contain them. In handwritten bindings, use `[System.Runtime.InteropServices.Optional]` on optional parameters with no CLR default value to distinguish an omitted argument from an explicit default. Use strongly typed overloads that forward arguments to their original JavaScript positions when an intermediate parameter must be omitted. by @devhxj
- Tools that call the Jolt compiler directly should remove assignments to `JoltCompileOptions.NpmProjectionCacheDirectory`. Jazor manages the per-user projection cache automatically. by @devhxj

### Jazor 2.6.0

中文 | English

#### 新增功能

- 普通 C# 项目通过 Jazor SDK 按需投影 npm 导出，也可使用 pnpm 工作区的兄弟包。by @devhxj

- 原有 `Jolt.VisualStudio.vsix` 同时交付普通 Jazor C# 的 npm 原声明导航。在投影成员上按 F12 可查看生成的 C#，悬停中的文件名命令用于打开本机 TypeScript 声明。普通 C# 项目直接引用 Jazor，导航使用 Visual Studio 已加载的 C# 工作区。[安装说明](editors/jolt-visual-studio/README.md) by @devhxj

- 普通 Jazor 类库可把投影使用的 npm 依赖随 DLL 交付。独立宿主恢复生产者依赖，Jolt 开发与生产构建使用 Vue 应用锁定的包实例。项目引用支持通过 `dotnet watch` 把类库的修改送到已打开的页面。[作者示例](docs/03-guides/jolt-authoring.md#在-vue-应用中使用普通-jazor-类库的模块) by @devhxj
- 普通 C# 项目引用 Jazor 并还原后，可在 `using Dates = Npm.` 处发现已声明的 `date-fns`，在 `Dates.` 处查看其导出。VS Code 的 C# 语言服务在 Automatic 下还会随编辑更新参数提示和诊断。只修改本地链接包中已跟踪的 TypeScript 声明时，签名和悬停提示中的源文件位置也会更新。[候选包编辑器验收](scripts/csharp/verify-jazor-npm-editor.cs) by @devhxj

- Jolt 组件可通过 `jolt.csharpSources` 与宿主共用 DTO。npm 组件事件支持直接传入无参处理器、带类型的 DOM 事件及 Vue 的连字符事件名。只读记录数组、标量数组和常见标量联合可从组件公开声明推导。[列表页示例](docs/03-guides/jolt-authoring.md#在现有-vue-应用里迁移一个列表页) by @devhxj

- 具体 Vue I18n Composer 的公开投影按语言生成完整替换和递归合并方法。组件与普通 C# 类库都能在更新资源后继续使用带类型的翻译方法。 by @devhxj

#### 体验优化

- 宿主启动 Jolt 开发服务时可传 `--stop-on-stdin-close` 并重定向标准输入。宿主关闭管道时 Jolt 会结束其 Vite 会话。外部启动的开发会话继续由其启动者管理。[ASP.NET Core 样例](samples/Jolt.AspNetCore/) by @devhxj
- 引用 `ECMAScript.Vue` 的项目中，C# 方法可通过 Vue 的响应式代理读写实例私有字段。字段按声明类型区分，基类和派生类各自保留同名私有字段。[生成器回归](src/Jazor.CompilerTest/ESGeneratorScenarioCatalogTests.cs) by @devhxj
- Jolt 的顶层全局 CSS 与 scoped CSS 随组件打包，单元素插槽忽略元素两侧的换行缩进。[作者指南](docs/03-guides/jolt-authoring.md) by @devhxj

#### 迁移说明

- `jolt bindings` 已移除。保留手写扩展，删除旧生成命令及其可重新生成的输出。在普通 C# 项目中添加 `using Npm…` 并运行 `dotnet build`。跨项目公开的 API 通过类库的 C# 门面声明。普通 npm 选项的有限数值联合现在使用封闭的数值类型。对于 date-fns，请给生成的共享类型设置 `Day` 和 `FirstWeekContainsDate` 别名，将 `DateFns.Day.Value1` 改为 `Day.Value1`。指定星期日使用 `Day.Value0`，一年首周所含日期使用声明中的 `Value1` 或 `Value4`。从数值转换到字符串枚举时，请使用已声明的枚举成员，或有对应成员的编译期常量。[迁移示例](scripts/csharp/fixtures/jolt-npm-runtime/App.jazor) by @devhxj
- 本次工具链迁移按维护者指定的单次 MINOR 例外交付，迁移要求与发布门禁照常适用。by @devhxj

New Features

- In ordinary C# projects, reference Jazor directly, declare and lock npm dependencies, add `using Npm…`, and run `dotnet build`. This also supports packages within the same pnpm workspace. by @devhxj
- Jazor libraries can ship npm dependency information with their DLLs. Standalone hosts restore the library dependencies, and Jolt uses the Vue application lockfile. Project-reference changes can update the page through `dotnet watch`. by @devhxj
- The VS Code C# language service completes npm package and export names. Automatic mode updates signatures and diagnostics for unsaved edits. The existing Visual Studio extension also provides npm declaration navigation for ordinary C#. F12 opens the generated C# and hover offers the original TypeScript declaration. by @devhxj
- Jolt components can share C# DTOs with a host through `jolt.csharpSources`. More npm event parameters, array types, and scalar unions can be inferred. Concrete Vue I18n composers support typed replacement and recursive merge of message trees. by @devhxj

Improvements

- Vue reactive proxies support private C# instance fields, including separate same-name fields in base and derived classes. Jolt bundles top-level global and scoped CSS and trims indentation surrounding single-element slots. by @devhxj
- A host can start `jolt dev --stop-on-stdin-close` with redirected standard input and close the pipe to end its Vite session. by @devhxj

Migration

- Remove `jolt bindings` and its reproducible outputs, keep handwritten extensions, add `using Npm…` in the project that directly references Jazor, and run a clean build. Expose exports that downstream consumers need through a public C# facade. by @devhxj
- Finite numeric unions now use closed types. Alias the projected shared types as `Day` and `FirstWeekContainsDate`. For date-fns, replace `DateFns.Day.Value1` with `Day.Value1`, use `Day.Value0` for Sunday, and use the declared `Value1` or `Value4` for the first week. For string enums, use a declared enum member or its corresponding compile-time constant. by @devhxj
- The toolchain migration uses a one-time MINOR exception designated by the maintainer. Migration requirements and release gates still apply. by @devhxj

## 2026-11-22

### Jazor 2.5.0

中文 | English

#### 新增功能

- Jolt 可为跨 npm 入口共享的泛型记录、只读数组、可选字段和依赖布尔实参的返回类型生成强类型 C#。组件和独立类库可沿调用链保留类型推断与 JavaScript 对象身份。by @devhxj
- VueUse 投影增加双向 prop 绑定、存储、剪贴板、颜色模式、URL 参数和事件钩子的类型化调用。VeeValidate 增加表单上下文、多条字段错误和类型化字段读写。by @devhxj
- Vue Query 可从查询键、回调与选择器推断数据，支持读写查询缓存。Vue I18n 可读取、替换和合并消息树。by @devhxj

#### 体验优化

- 属性选择器按记录字段的 JavaScript 名称发射。无效的选择器会在编译时报告 `JAZOR008`。生成的调用保留省略实参与显式传值的区别，读取可选值时保留 `0` 和 `false`。by @devhxj

#### 迁移说明

- 用 2.5.0 的 CLI 重新运行项目原有的 `jolt bindings` 命令。可选泛型字段可先用生成的 `HasX` 判断是否存在再读取 `X`。存储等可清除值现在可读为 `null`，赋给不可空变量前请先判空或指定默认值。by @devhxj

New Features

- Jolt generates typed C# for generic records shared across npm entry points, readonly arrays, optional fields, and return types driven by boolean arguments. Components and standalone libraries retain type inference and JavaScript object identity across calls. by @devhxj
- VueUse projection adds typed two-way prop bindings, storage, clipboard, color mode, URL parameters, and event hooks. VeeValidate adds form context, multiple field errors, and typed field reads and writes. by @devhxj
- Vue Query infers data from query keys, callbacks, and selectors and supports reading and updating the query cache. Vue I18n can read, replace, and merge message trees. by @devhxj

Improvements

- Property selectors emit the JavaScript names of record fields. Invalid selectors report `JAZOR008` at compile time. Generated calls distinguish omitted arguments from explicit values, and optional reads preserve `0` and `false`. by @devhxj

Migration

- Rerun your existing `jolt bindings` command with the 2.5.0 CLI. For optional generic fields, check the generated `HasX` member before reading `X`. Values that can be cleared, such as storage entries, can now read as `null`. Check for null or provide a default before assigning to a non-nullable variable. by @devhxj

## 2026-11-21

### Jazor 2.4.0

中文 | English

#### 新增功能

- `jolt bindings` 可将项目锁定的 npm 导出生成公开 C# 声明，供普通 .NET 类库及其消费者独立构建。一次可生成多个入口，使共享 TypeScript 类型在 C# 中使用同一声明。by @devhxj
- Jolt 扩展了 VueUse、date-fns、Floating UI、VeeValidate、Vue I18n、Vue Query 和 Monaco 的类型投影，覆盖类型化事件参数、字面量枚举、插件注册、表单验证、查询回调及编辑器和模型句柄。by @devhxj

#### 体验优化

- Jolt 构建、语言服务和 `jolt bindings` 可以跨进程复用项目内的 npm 类型投影及生成的 C#。by @devhxj

#### 迁移说明

- DateFns、VueUse、FloatingUi、VeeValidate、VueI18n、VueQuery 和 Monaco 的独立 `ECMAScript.*` 包从本次默认发布清单移除。现有项目可以继续使用 2.3.0 的包。迁入 Jolt 时，在 `package.json` 中声明所需的 npm 依赖。普通 C# 类库可以用 `jolt bindings` 生成公开声明。by @devhxj
- Vue Query 的查询键改用集合表达式，例如将 `QueryKey = new ECMAScript.Array<string>("orders")` 改为 `QueryKey = ["orders"]`。显式引用按方法生成的 date-fns Duration 类型时，改用共享的 `Npm.DateFns.Exports.Duration`。by @devhxj

New Features

- `jolt bindings` generates public C# declarations from locked npm exports for use in independently built .NET libraries and their consumers. Generate multiple entry points together to share C# declarations for common TypeScript types. by @devhxj
- Jolt expands type projection for VueUse, date-fns, Floating UI, VeeValidate, Vue I18n, Vue Query and Monaco, including typed event arguments, literal enums, plugin registration, form validation, query callbacks, and editor and model handles. by @devhxj

Improvements

- Jolt builds, the language server, and `jolt bindings` reuse project-local npm type projections and generated C# across processes. by @devhxj

Migration

- The standalone `ECMAScript.*` packages for DateFns, VueUse, FloatingUi, VeeValidate, VueI18n, VueQuery and Monaco leave the default release catalog. Existing projects can continue using their 2.3.0 packages. For Jolt, declare the dependencies in `package.json`. C# libraries can generate public declarations with `jolt bindings`. by @devhxj
- Use a collection expression for Vue Query keys, for example changing `QueryKey = new ECMAScript.Array<string>("orders")` to `QueryKey = ["orders"]`. Replace explicit per-method date-fns Duration types with the shared `Npm.DateFns.Exports.Duration`. by @devhxj

## 2026-11-20

### Jazor 2.3.0

中文 | English

#### 新增功能

- 在同一个 Vite 项目中双向引用 `.vue` 和 `.jazor`。`jolt library` 可生成供 Vue SFC 和 TSX 应用安装的 ESM 组件包，包含 TypeScript 声明、组件子路径和 scoped CSS。by @devhxj
- 用 `jolt bundle --ssr <server-entry>` 构建混合应用的客户端与服务端资源。ASP.NET Core 按请求渲染，并把预取状态和 Teleport 内容交给客户端。`.jazor` 支持 `Teleport`、`Transition`、类型化动态组件和可选的 Vue Router `@page` / `@layout`。by @devhxj
- 直接调用项目锁定的 npm 函数、读取标量常量，并在每个组件实例的 `[Setup]` 中使用 Vue composable。编辑器支持参数检查、补全和到依赖声明的导航。by @devhxj
- 原生表单和 npm 命名模型支持双向绑定。`.jazor` 支持 `@key`、类型化 DOM 事件、事件修饰符，以及 `:get` / `:set` 和 `:after` 绑定。by @devhxj
- 模板支持 Razor 局部声明、`@for`、`@switch`、内联 `RenderFragment<T>`、多个受约束的泛型参数、具名子内容和目录级 `_Imports.jazor`。本地组件支持 Vue 命名模型、`[Expose]`、`@attributes` 和单目标 `@ref`。by @devhxj

#### 体验优化

- 混合项目修改本地 TypeScript 声明时，`jolt dev` 会重新检查调用方。编辑器诊断跟踪 Vue 组件引用的未保存 `.jazor` 参数类型，关闭缓冲区时恢复磁盘版本。仅修改 SFC 模板文字且公开契约与定义位置未变时，连续保存的热更新更快。by @devhxj

#### 迁移说明

- `jolt dev` 默认端口从 `5173` 改为 `15658`。更新固定使用旧地址的代理、测试或启动配置，或传入 `--port 5173` 保持原地址。by @devhxj
- 未支持的 Razor 指令现在产生源码诊断。已有 `@page` 的项目可在 `package.json` 启用 `jolt.router` 并将生成的路由记录传给 Vue Router，也可以移除指令并在应用中声明路由。by @devhxj

New Features

- Import `.vue` and `.jazor` components from each other in a Vite project. `jolt library` builds an installable ESM component package with TypeScript declarations, component subpaths and scoped CSS for Vue SFC and TSX consumers. by @devhxj
- Build client and server assets for mixed apps with `jolt bundle --ssr <server-entry>`. ASP.NET Core renders each request and passes prefetched state and teleports to the client. Jolt components support `Teleport`, `Transition`, typed dynamic components and opt-in Vue Router `@page` and `@layout` directives. by @devhxj
- Call functions and read scalar constants from the npm dependencies locked by your project. Use Vue composables in per-instance `[Setup]` methods. The editor checks arguments, offers completions and navigates to dependency declarations. by @devhxj
- Bind native form controls and named npm models in both directions. Jolt supports `@key`, typed DOM events, event modifiers, and `:get` / `:set` and `:after` bindings. by @devhxj
- Templates support Razor locals, `@for`, `@switch`, inline `RenderFragment<T>`, multiple constrained generic parameters, named child content and directory-level `_Imports.jazor`. Local components support Vue named models, `[Expose]`, `@attributes` and single-target `@ref`. by @devhxj

Improvements

- `jolt dev` rechecks callers when local TypeScript declarations change. Editor diagnostics follow unsaved Jolt prop types referenced by Vue components and revert to disk when the buffer closes. Consecutive saves update faster when SFC template text edits preserve the public contract and definition locations. by @devhxj

Migration

- `jolt dev` now defaults to port `15658`, previously `5173`. Update proxies, tests or launch configurations tied to the old address, or pass `--port 5173` to retain it. by @devhxj
- Unsupported Razor directives now report a source diagnostic. For existing `@page` directives, enable `jolt.router` in `package.json` and pass the generated route records to Vue Router, or remove the directives and declare routes in the app. by @devhxj

### Jazor 2.2.0

中文 | English

#### 新增功能

- Jolt 随 2.2 正式发布。用 `.jazor` 和 C# 编写 Vue 应用，直接使用 npm 包公开的 TypeScript 声明和 ESM 导出。支持类型化参数、回调与插槽、选定的泛型组件和 `<style scoped>`。Vue 组件是默认导出，公开静态方法、字段和公开常量是具名导出。by @devhxj
- VS Code 和 Visual Studio 2026 扩展提供语义高亮、类型化补全、诊断、定义导航、引用、改名、格式化和快捷修复。by @devhxj

#### 体验优化

- README 和作者指南提供计数器示例、npm 组件及 ES 模块导出写法。安装或升级 `Jazor.Jolt` 到 `2.2.0`，VS Code 使用 `jolt-2.2.0.vsix`，Visual Studio 2026 使用 `Jolt.VisualStudio.vsix`。by @devhxj

#### 迁移说明

- 纯 C# Vue 项目可直接引用 `ECMAScript.Vue`，并将使用的 Jazor 和 ECMAScript 包统一升级至 `2.2.0`。Jazor SDK 已移除旧组件生成器的专用接线。迁入 Jolt 的应用使用 `.jazor` 编写组件，通过 `package.json` 声明 npm 依赖。by @devhxj

New Features

- Jolt ships in the 2.2 stable release. Author Vue applications in C# with `.jazor` and consume public TypeScript declarations and ESM exports from npm packages. Jolt supports typed props, callbacks, slots, selected generic components, and `<style scoped>`. Modules default-export the Vue component and provide named exports for public static methods, fields, and public constants. by @devhxj
- The VS Code and Visual Studio 2026 extensions provide semantic highlighting, typed completion, diagnostics, navigation, references, rename, formatting, and quick fixes. by @devhxj

Improvements

- The README and authoring guide walk through the counter sample, npm components, and ES module exports. Install or update `Jazor.Jolt` to `2.2.0`. Install `jolt-2.2.0.vsix` for VS Code or `Jolt.VisualStudio.vsix` for Visual Studio 2026. by @devhxj

Migration

- C# Vue projects can reference `ECMAScript.Vue` directly. Upgrade the Jazor and ECMAScript packages together to `2.2.0`. The Jazor SDK has removed its previous component generator integration. Applications moving to Jolt author components in `.jazor` and declare npm dependencies in `package.json`. by @devhxj

## 2026-11-19

### Jazor 2.2.0-preview.1

中文 | English

#### 体验优化

- Jazor 的应用指南与验证命令以 Jolt 为主线。`.razor` 作者指南、样例和版本组合由 [RazorVue](https://github.com/devhxj/RazorVue) 维护。by @devhxj

#### 其他变更

- Vuetify、TDesign、Element Plus、Vue Data UI、Lucide、FilePond、VueDraggable 和 WangEditor 的 C# 绑定由 [RazorVue](https://github.com/devhxj/RazorVue#compatibility) 发布，保留原 NuGet 包 ID 和命名空间。by @devhxj
- Router 的 Razor 组件、Blazor 原生事件扩展和 `ECMAScript.VueContract.dll` 改由 `Jazor.Vue` 交付。使用 Router 代理或事件扩展的项目需对齐共享 SDK 与 RazorVue 版本，直接引用 `Jazor.Vue` 并重编译使用这些类型的程序集。`VueContract` 保留原程序集身份。by @devhxj

Improvements

- Jazor's application guides and verification commands describe the Jolt workflow. [RazorVue](https://github.com/devhxj/RazorVue) maintains the `.razor` guides, samples, and compatible versions. by @devhxj

Chores

- [RazorVue](https://github.com/devhxj/RazorVue#compatibility) publishes the Vuetify, TDesign, Element Plus, Vue Data UI, Lucide, FilePond, VueDraggable, and WangEditor bindings under their existing NuGet IDs and C# namespaces. by @devhxj
- `Jazor.Vue` now ships the Razor Router components, Blazor native event extensions, and `ECMAScript.VueContract.dll`. Align the shared SDK and RazorVue versions, reference `Jazor.Vue` directly, and rebuild assemblies using the Router proxies or event extensions. `VueContract` keeps its original assembly identity. by @devhxj

### Jazor 2.1.0-preview.6

- Jolt 成为 Jazor 的应用开发主线。发布验收覆盖已安装的 CLI、语言服务、浏览器和两套编辑器扩展。by @devhxj
- Vue 类型、组件契约和资源元数据由 ECMAScript.Vue 交付。使用 Vue Router、Pinia 等绑定的项目可通过传递依赖获得共享包。by @devhxj
- .razor 用户按 RazorVue 仓库列出的版本组合升级 Jazor 与 Jazor.Vue。Jazor.Admin 后续由同一个仓库发布。by @devhxj

- Jolt is the primary application authoring path. Release verification covers the installed CLI, language server, browser and both editor packages.
- ECMAScript.Vue provides the shared Vue types, component contracts and resource metadata. Vue ecosystem bindings acquire this package transitively.
- Existing .razor projects can upgrade Jazor and Jazor.Vue together using the compatibility table in the RazorVue repository. RazorVue also owns Jazor.Admin releases.

### Jazor 2.1.0-preview.5

中文 | English

#### 新增功能

- `.jazor` 新增语义高亮、跨文件引用与改名、格式化和导入快捷修复。Visual Studio 2026 使用独立的 `Jolt.VisualStudio.vsix`，VS Code 使用带 CLI 版本号的 VSIX。by @devhxj
- `.jazor` 支持顶层 `<style scoped>`、从集合参数推断泛型组件的回调与插槽类型，以及将公开静态方法、字段和常量作为 ESM 具名导出。泛型 npm 场景已覆盖 Reka UI 的 `ListboxVirtualizer`。by @devhxj

#### 体验优化

- 首次还原 npm 依赖期间可继续使用本地 C# 和组件的补全与导航。声明就绪后，编辑窗口自动刷新诊断和语义高亮。by @devhxj

#### 问题修复

- 修复 Windows 上语言服务与进程内 npm 首次还原同时运行时的阻塞，以及 VS Code 找不到已安装的 `jolt.cmd` 或无法启动手动指定的 CLI 的问题。by @devhxj

New Features

- Added semantic highlighting, cross-file references and rename, formatting, and import quick fixes for `.jazor`. Install `Jolt.VisualStudio.vsix` in Visual Studio 2026 and the versioned VSIX in VS Code. by @devhxj
- `.jazor` supports top-level `<style scoped>`, generic component callbacks and slots inferred from a collection parameter, and ESM named exports for public static methods, fields, and constants. The npm generic component scenario covers Reka UI's `ListboxVirtualizer`. by @devhxj

Improvements

- Local C# and component completion and navigation work during the first npm restore. Diagnostics and semantic highlighting refresh when npm declarations are ready. by @devhxj

Bug Fixes

- Fixed a Windows stall during the first npm restore in the language server. VS Code now finds the installed `jolt.cmd` and starts a manually configured CLI executable. by @devhxj

## 2026-11-18

### Jazor 2.1.0-preview.4

Jolt CLI 和 VS Code 扩展提供 C# Vue 组件编译、编辑、打包与热更新。修复 Windows 读取 npm Vue 类型时虚拟 TypeScript 声明入口的路径匹配。此前三个标签均在上传前被发布检查拦截。

Install `Jazor.Jolt` version `2.1.0-preview.4` from NuGet and the matching VSIX from this release. This preview fixes Windows path normalization for the TypeScript host used in direct npm imports.

### Jazor 2.1.0-preview.3

Jolt CLI 和 VS Code 扩展使用相同的语言服务。修复 Windows 上通过 .NET 工具的 `jolt.cmd` 启动入口运行编辑器与安装验收的问题。前两个预览标签均在上传前被门禁拦截。

Install `Jazor.Jolt` version `2.1.0-preview.3` from NuGet and the matching VSIX from this release. The Windows editor client now starts the SDK-installed command shim.

### Jazor 2.1.0-preview.2

提供 Jolt CLI 和 VS Code 预览扩展。通过 NuGet 安装 `Jazor.Jolt`，从本次 GitHub Release 下载同版本的 VSIX。修复了发布清单回归测试；首个预览标签在上传前被该检查拦截。

Install `Jazor.Jolt` version `2.1.0-preview.2` from NuGet and the matching VSIX from this GitHub release. The initial preview tag stopped at the package catalog check before upload.

### Jazor 2.1.0-preview.1

中文 | English

#### 新增功能

- Jolt 预览版支持用顶层 HTML、`@using` 和 `@code` 编写 Vue 组件，直接使用 npm 发布的组件及其类型声明。使用 `dotnet tool install --global Jazor.Jolt --version 2.1.0-preview.1` 安装，再用 `jolt dev` 运行项目。包含语言服务、Vite 热更新和源码映射。见 [Jolt 作者指南](docs/03-guides/jolt-authoring.md)。

Features

- Author Vue components in C# with Jolt, import typed Vue components from npm, and use the CLI to build, serve or bundle the project. The preview includes a language server, hot reload and source maps.

### Jazor 2.0.0

中文 | English

#### 改进

- 构建工具链和 SSR 升级至微软 LibNode `26.0.18`（Node.js 26.13.1）和 NodeApi `0.9.39`。原生资产覆盖 Windows 和 glibc Linux 的 x64、ARM64。Linux 需要 glibc 2.35 或更新版本和系统 OpenSSL 3。by @devhxj
- 移除 macOS 和 Windows x86 原生资产。将 Emit 和 SSR 移到受支持的平台，或使用 1.4.3。统一升级所有 Jazor 与 ECMAScript 包，并移除应用对旧版 LibNode 的直接引用。by @devhxj

Improvements

- Upgrade the build toolchain and SSR to Microsoft's LibNode `26.0.18` (Node.js 26.13.1) and NodeApi `0.9.39`. Native assets cover Windows and glibc Linux on x64 and ARM64. Linux requires glibc 2.35 or later and system OpenSSL 3. by @devhxj
- Remove macOS and Windows x86 native assets. Move Emit and SSR to a supported platform or use 1.4.3. Upgrade all Jazor and ECMAScript packages together and remove direct application references to older LibNode packages. by @devhxj

## 2026-11-16

### Jazor 1.4.3

中文 | English

#### 问题修复

- 修复包含多语言资源的 NuGet / ProjectReference 阻断普通类库导入的问题：本地化卫星程序集不再被误认为重复实现，正常构建输出仍保留这些资源。by @devhxj
- 将 Acornima 与 Acornima.Extras 升级至 `1.9.2`，采用上游 JavaScript 解析、诊断位置与浮点数 JSON 序列化修复；将 AngleSharp 升级至 `1.10.3`，同步文档采集脚本。by @devhxj

#### 其他变更

- 统一仓库和示例的 MSTest SDK / Framework / Adapter 至 `4.5.3`，升级 Microsoft.NET.Test.Sdk 至 `18.12.0`、Coverlet 至 `10.1.1`、MinVer 至 `8.0.0`，并修正 Test SDK 集中版本设置被覆盖的问题。Roslyn 继续匹配 .NET 11 GA SDK，NodeApi、LibNode 与 ILSpy 保持已核查的稳定版。by @devhxj
- 补充 Jazor.LibNode LTS 实施计划，明确复用微软 NodeApi 与测试、原生 ABI 移植、RID 迁移及发布门禁；该计划尚未交付新的原生包。by @devhxj

Bug Fixes

- Fix ordinary library imports when NuGet or ProjectReference dependencies include localized resources. Satellite assemblies no longer count as duplicate implementations, while normal build outputs retain those resources. by @devhxj
- Upgrade Acornima and Acornima.Extras to `1.9.2` for upstream JavaScript parsing, diagnostic-location and floating-point JSON serialization fixes. Upgrade AngleSharp to `1.10.3` and align the documentation collection script. by @devhxj

Chores

- Align repository and sample MSTest SDK / Framework / Adapter versions at `4.5.3`. Upgrade Microsoft.NET.Test.Sdk to `18.12.0`, Coverlet to `10.1.1`, and MinVer to `8.0.0`, and prevent the Test SDK from overriding the centralized version. Keep Roslyn aligned with the .NET 11 GA SDK and retain the verified stable NodeApi, LibNode and ILSpy versions. by @devhxj
- Document the Jazor.LibNode LTS implementation plan, including reuse of Microsoft's NodeApi and tests, native ABI porting, RID migration and release gates. The plan does not deliver a new native package. by @devhxj

## 2026-11-15

### Jazor 1.4.2

中文 | English

#### 问题修复

- 类库恢复跳过官方 Razor SG 的 `nameof` 参数名表达式，避免把 Vue Data UI 等组件的编译期属性名称误当作运行时依赖；仅引用 `Jazor.Vue` 且未启用核心工具链的项目继续按原引用边界构建。by @devhxj
- `v1.4.0`、`v1.4.1` 均在上传前被消费者门禁拦截，未公开发布包。本补丁保留两个标签及失败记录，交付其普通 NuGet / ProjectReference 自动按需导入；不要求额外导入配置或生产者标注，不增加新的 lowering 支持面。by @devhxj

Bug Fixes

- Skip compile-time `nameof` parameter expressions from official Razor SG during library recovery, avoiding false runtime dependencies on component properties such as Vue Data UI. Preserve the tooling boundary for Vue-only projects that do not activate the core compiler. by @devhxj
- Both `v1.4.0` and `v1.4.1` were stopped by consumer gates before package upload. Retain their tags and failure records and deliver their automatic ordinary NuGet/ProjectReference imports in this patch, without extra import configuration, producer annotations or additional lowering surface. by @devhxj

### Jazor 1.4.1

中文 | English

#### 问题修复

- 修复普通类库自动恢复对委托调用和结构化 record 的误识别，保持 Pinia callback 与 WebIDL options 等现有协议；补齐仓库源码 sample 的 ILSpy analyzer 依赖。by @devhxj
- `v1.4.0` 在上传前被消费者门禁拦截，未公开发布包；本补丁保留该标签并交付其普通 NuGet / ProjectReference 自动导入能力与文档，未增加新的 lowering 支持面。by @devhxj

Bug Fixes

- Preserve existing callable and structural-value protocols when recovery encounters delegates or records, including Pinia callbacks and WebIDL options. Supply ILSpy analyzer dependencies for source-built repository samples. by @devhxj
- The `v1.4.0` consumer gate failed before package upload, so no public packages were released. Retain that tag and deliver its ordinary NuGet/ProjectReference automatic imports and documentation in this patch, with no additional lowering surface. by @devhxj

### Jazor 1.4.0

中文 | English

#### 新增功能

- 普通 NuGet 与 ProjectReference 按实际使用点自动导入，无需额外构建项或生产者标注。复用 ILSpy 恢复、独立 Roslyn 绑定和既有编译链路，编译可达的受支持静态方法与普通 class，保留构造、属性、索引器、私有状态和跨库调用。未使用的不支持成员不会阻断编译；完整边界见[类库导入](https://github.com/devhxj/Jazor/blob/v1.4.0/docs/04-roadmap/ordinary-nuget-compilation-research.md)。by @devhxj
- 所有入口共享导入类和静态状态，RazorVue 使用可穿过 Vue reactive proxy 的存储表示；Debug/Release 与真实 Vue SSR 消费同一产物协议。内容哈希跟踪实现变化，source map 携带明确标识的恢复源码，缺失实现与未实现运行时协议继续提供诊断。by @devhxj

#### 体验优化

- 整理当前状态、类型与工具链指南，将已完成计划和旧验证数字归入历史；同步中英文首页、安装示例和宿主标注写法，补充 Markdown 文件及锚点检查命令。by @devhxj
- 当前能力说明去除旧预览版和“尚未发布”标签；文档检查同时校验安装示例与首页发布版本，并接入 Wiki Verify。记录 `.jazor` 的 `<template>` + `@code` 与语义智能感知提案，尚未实现该格式。by @devhxj

New Features

- Automatically import ordinary NuGet and ProjectReference implementations at their usage sites without extra build items or producer annotations. Reuse ILSpy recovery, separate Roslyn binding and existing lowering for reachable supported static methods and ordinary classes, including construction, properties, indexers, private state and cross-library calls. Unused unsupported members do not block compilation. See the [supported slice](https://github.com/devhxj/Jazor/blob/v1.4.0/docs/04-roadmap/ordinary-nuget-compilation-research.md). by @devhxj
- Share imported types and static state across entries, with private storage compatible with Vue reactive proxies. Debug/Release and real Vue SSR use the existing artifact contract. Content hashes invalidate changed implementations; source maps include explicitly identified recovered source. Missing implementations and unsupported runtime protocols still produce diagnostics. by @devhxj

Improvements

- Consolidate current status, type semantics and toolchain guides; archive completed plans and historical validation snapshots. Align installation examples and host attributes, and add a Markdown file/anchor verification command. by @devhxj
- Describe current capabilities without stale preview/unreleased labels. Verify installation and README release versions in Wiki Verify. Track the proposed `.jazor` `<template>` + `@code` format and semantic IntelliSense; the format is not implemented. by @devhxj

### Jazor 1.3.0

中文 | English

#### 新增功能

- 模式 switch 支持在原函数内保留 return、await、yield 和循环转移，包括带 await 的 guard 与 finally；新增宿主字段默认值扩展点，使 RazorVue 的回调、DOM 引用和泛型参数继续使用其已声明的运行时表示。新增支持面与扩展接口按 MINOR 通道发布。by @devhxj

#### 问题修复

- 修复整数除法、checked 溢出、unchecked 回绕、整数转换和更新的错误结果；保留求值顺序、零除异常和类型位宽。by @devhxj
- 正确初始化数组和模块字段；多维数组的维度只求值一次，结构化默认值独立分配，模块初始化表达式可读取后续字段的默认值。by @devhxj
- 修复表达式体中的空抑制等包装语法无法生成代码的问题；宿主 Number/BigInt 模式继续按 JavaScript 值域判定，保留宿主 union 的投影行为。by @devhxj
- 完成 35 项语法 bug 修复：缺少运行时协议的动态运算、内存/引用操作、接口分派、多播委托、泛型静态存储、record 复制/构造、自定义枚举器与 awaiter 提供带源码位置的诊断；数值装箱判定只采用可证明的 CLR 类型信息。此前会静默生成错误代码的写法现在明确拒绝，迁移替代方案见[逐项修复记录](https://github.com/devhxj/Jazor/blob/v1.3.0/docs/04-roadmap/compiler-syntax-bug-fixes.md)。by @devhxj

New Features

- Preserve return, await, yield and loop transfers inside the authored function for pattern switches, including awaited guards and finally blocks. Add a host field-default extension point so RazorVue callbacks, DOM references and generic parameters retain their declared runtime representations. The additional support and extension API use the MINOR channel. by @devhxj

Bug Fixes

- Correct integer division, checked overflow, unchecked wrapping, integer conversions and updates while preserving evaluation order, divide-by-zero failures and declared widths. by @devhxj
- Initialize allocated arrays and module fields with typed defaults. Evaluate rectangular dimensions once, allocate independent structured defaults, and make forward field defaults visible to module initializers. by @devhxj
- Compile expression-bodied null suppression and related wrapper syntax reliably. Preserve JavaScript value-domain checks for host Number/BigInt patterns and erased host union projections. by @devhxj
- Resolve 35 syntax bugs with correct output or source diagnostics for missing dynamic, memory/reference, interface dispatch, multicast delegate, generic static storage, record copy/construction, enumerator and awaiter protocols. Numeric boxing checks require provable CLR identity. Previously accepted forms that emitted incorrect code now fail deliberately; migration alternatives are listed in the [issue resolutions](https://github.com/devhxj/Jazor/blob/v1.3.0/docs/04-roadmap/compiler-syntax-bug-fixes.md). by @devhxj

## 2026-11-13

### Jazor 1.2.0

中文 | English

#### 新增功能

- 普通源码类型通过编译入口及源码依赖参与转换，无需逐类型添加 `[ECMAScript]`。未标注的辅助类和静态 helper 可生成真实实现，RazorVue direct render 复用相同的符号绑定；前端 Analyzer 覆盖这些辅助类型并保留后端范围隔离。by @devhxj

#### 体验优化

- 清理纯数据 record、枚举、回调委托和生成模板中的冗余标注；保留环境宿主、外部 ESM、extern 成员及宿主 union 的明确契约。by @devhxj
- **破坏性变更与迁移**：class 不再因 `[ECMAScript]` 与空名称配置而生成对象字面量。配置对象应由 `class JsOptions` 改为 `record JsOptions`，并保留属性名称配置；`ErrorOptions`、`PropertyDescriptorRef` 和 WebIDL callback literal 对象同步迁移为 record。普通业务类型移除仅为准入而添加的标注，外部 CLR 调用仍需受支持的实现或映射。维护者明确指定本轮以 MINOR 发布，作为版本规则的单次例外；升级前需迁移受影响的 class 声明与继承。by @devhxj

#### 问题修复

- 修复 RazorVue 元素快路径未规范化数组／对象形式的 class、style 和属性展开值，导致类名包含逗号或样式更新失败的问题；保留 Vue block 的更新行为。by @devhxj

New Features

- Compile ordinary source types and reachable helper implementations without per-type `[ECMAScript]` permission markers. RazorVue direct render shares compiler bindings, and frontend analysis covers source helpers while excluding unrelated backend code. by @devhxj

Improvements

- Remove redundant markers from data records, enums, callbacks and generator templates while retaining explicit host and erased-union contracts. by @devhxj
- **Breaking change and migration**: use `record JsOptions` for plain JavaScript configuration objects. A class with an ambient marker and an empty name no longer erases construction to an object literal. `ErrorOptions`, `PropertyDescriptorRef` and WebIDL callback literal objects now use records. Remove permission-only markers from ordinary business types; unsupported external CLR calls still fail at their use sites. The maintainer explicitly selected the MINOR channel as a one-time versioning exception; migrate affected class declarations and inheritance before upgrading. by @devhxj

Bug Fixes

- Normalize array/object class and style values, including attribute splats, on the RazorVue element fast path. This fixes comma-containing class names and failed style updates while preserving Vue block updates. by @devhxj

## 2026-11-12

### Jazor 1.1.0

中文 | English

> 本次按维护者指定使用 MINOR 发布底层工具链重构，C# 编译语义与组件作者面保持不变；宿主配置迁移是明确记录的版本规则例外，不改变以后破坏性变更进入 MAJOR 的规则。

#### 体验优化

- 工具链和 SSR 全局切换为进程内 Microsoft.JavaScript.NodeApi + LibNode + pnpm API：WebIDL、Emit、Vite/HMR、Vue SSR、运行时测试、浏览器驱动、脚本和 CI 使用同一执行路线，无需全局 Node/pnpm，不启动 JS 工具或 shell 子进程。固定 LibNode `20.1800.215`，仍属于 Node 20 系列；Windows 使用已接受的 `CETCompat=false` apphost。by @devhxj
- **破坏性变更与迁移**：移除 `--deno` / `JazorDenoPath` 和 Vite/SSR `TaskName`，WebIDL `--deno-config` 改为 `--node-project`；审阅并清理旧安装结果，改用 `pnpm-lock.yaml`，将 shell 构建定制迁入 Vite 配置。共享 store 使用 `--pnpm-store` / `JazorPnpmStoreDirectory`。依赖不执行 lifecycle shell scripts；pnpm 取消须等待原生安装实际结束。完整步骤见[迁移方案](https://github.com/devhxj/Jazor/blob/v1.1.0/docs/04-roadmap/nodejs-pnpm-migration-plan.md)。不覆盖已发布的 1.0.0。by @devhxj
- NuGet 携带共享宿主、七个构建机 RID 的 libnode 和 Windows Emit apphost；工具按构建机选取，运行资产按目标 RID 解析。修复 Linux/macOS 包路径、Linux addon 符号加载和 Windows Rolldown 绑定选择；Vite CSS 固定为官方同版本 Lightning CSS WASM 并保持压缩。发布 SSR 从 bundle 与程序集资源加载，不在请求期间生成工具文件。by @devhxj
- 保持 Vite/SSR 的取消与退出顺序，模块图检查不再打开 WebSocket；多个绑定共同声明相同外部包身份时正确合并，Pinia 恢复元数据对齐 Pinia 4.0.3 / Testing 2.0.1。四平台组合 CI、完整 48 项 Emit 消费者、Windows 23 包 SPA/SSR 浏览器发布、主线及默认覆盖率门禁通过。by @devhxj

Improvements

> The maintainer selected a MINOR release for this infrastructure refactor. C# compiler and component authoring semantics are preserved; the documented host configuration migration is a specific versioning exception. Future breaking changes still require MAJOR.

- Move WebIDL, Emit, Vite/HMR, Vue SSR, runtime tests, browser drivers, scripts, and CI to in-process Microsoft.JavaScript.NodeApi + LibNode + the pnpm API. No global Node/pnpm or JS-tool/shell child process is required. Pin LibNode `20.1800.215`, still in the Node 20 family, and use the accepted `CETCompat=false` apphost on Windows. by @devhxj
- **Breaking changes and migration**: remove `--deno` / `JazorDenoPath` and Vite/SSR `TaskName`; replace WebIDL `--deno-config` with `--node-project`. Review old installation artifacts, adopt `pnpm-lock.yaml`, and move shell build customization into Vite config. Select the shared store with `--pnpm-store` / `JazorPnpmStoreDirectory`. Lifecycle shell scripts are disabled; cancellation waits for native pnpm installation to finish. Follow the [migration plan](https://github.com/devhxj/Jazor/blob/v1.1.0/docs/04-roadmap/nodejs-pnpm-migration-plan.md); the published 1.0.0 remains unchanged. by @devhxj
- Package the shared host, libnode for seven build-host RIDs, and Windows Emit apphosts. Select tooling for the build host and runtime assets for the target RID. Correct Linux/macOS package paths, Linux addon symbol visibility, and Windows Rolldown binding selection; pin the official same-version Lightning CSS WASM implementation with minification. Published SSR loads its bundle and assembly resources without writing per-request tool files. by @devhxj
- Preserve Vite/SSR cancellation and shutdown ordering and keep module checks free of WebSocket listeners. Merge identical external package identities and align Pinia restore metadata with Pinia 4.0.3 / Testing 2.0.1. Four-platform CI, all 48 Emit consumers, Windows SPA/SSR browser gates from 23 packages, mainline tests, and default coverage gates pass. by @devhxj

## 2026-11-11

### Jazor 1.0.0

中文 | English

#### 体验优化

- 发布首个正式版本，冻结已声明的公共作者 API、包名与宿主契约；后续新增进入 MINOR、修复进入 PATCH、破坏性变更进入 MAJOR。支持范围继续以当前产品矩阵为准，Guidance 绑定不随正式版自动升级为 Support。by @devhxj
- **迁移**：安装 .NET SDK `11.0.100` 或允许的更新正式 SDK，将全部 Jazor/ECMAScript 包统一升级到正式版；从 preview.9 升级无已知作者 API 迁移，使用原生 `union` 的项目继续保留 `<LangVersion>preview</LangVersion>`。更早预览版按对应历史版本的迁移说明升级。冻结日期为本节日期；完整候选门禁通过后才创建正式 tag，[候选与发布证据](https://github.com/devhxj/Jazor/actions/workflows/release-candidate.yml)及[发布门禁](https://github.com/devhxj/Jazor/actions/workflows/nuget-publish-ref.yml)可重复核验。by @devhxj

#### 问题修复

- 修复空条件数组 Index/Range 访问在缓存接收者后仍读取空值 length 的问题；空接收者跳过全部索引求值，非空接收者保持一次求值。by @devhxj
- 修复 `VdPattern`、`VdPatternSeed` 缺少组件契约和管理示例使用已退役原始对象投影导致的构建失败；对象路由通过 `router.Resolve` 转为具体 URL。by @devhxj

#### 其他变更

- 开发与构建基线升级至 .NET 11 GA（SDK `11.0.100`、ASP.NET Core/EF Core `11.0.0`），同步正式 SDK 内置的 Roslyn `5.12.0-1.26529.118` 和 GA 参考程序集 `1.8.15`；SDK 选择禁用预发布，安装示例和工具链文档同步更新。by @devhxj

Improvements

- Ship the first stable release and freeze the declared public authoring APIs, package names, and hosting contracts. Future additions use MINOR, fixes use PATCH, and breaking changes use MAJOR. Existing support boundaries remain in force; Guidance bindings do not become Support automatically. by @devhxj
- **Migration**: install .NET SDK `11.0.100` or an allowed newer stable SDK and upgrade all Jazor/ECMAScript packages together. There is no known authoring API migration from preview.9; projects using native `union` must retain `<LangVersion>preview</LangVersion>`. Follow the historical migration notes for older previews. The freeze date is this section's date; the stable tag is created only after the complete candidate gate passes. [Candidate evidence](https://github.com/devhxj/Jazor/actions/workflows/release-candidate.yml) and [publishing gates](https://github.com/devhxj/Jazor/actions/workflows/nuget-publish-ref.yml) remain reproducible. by @devhxj

Bug Fixes

- Fix conditional array Index/Range access reading length after caching a nullish receiver. Nullish receivers skip all index evaluation; non-null receivers retain single evaluation. by @devhxj
- Fix build failures caused by missing component contracts on `VdPattern` and `VdPatternSeed` and retired raw-object projections in the admin sample; resolve object routes through `router.Resolve` to concrete URLs. by @devhxj

Chores

- Upgrade the development and build baseline to .NET 11 GA (SDK `11.0.100`, ASP.NET Core/EF Core `11.0.0`), matching the stable SDK's Roslyn `5.12.0-1.26529.118` and GA reference assemblies `1.8.15`. Disable prerelease SDK selection and update installation examples and toolchain documentation. by @devhxj

## 2026-10-10

### Jazor 1.0.0-preview.9

中文 | English

#### 新增功能

- 宿主可通过 `JazorBrowserEntry` 或 Emit 的 `--browser-entry` 选择浏览器启动模块，RazorVue 页面随路由导航加载，布局保持静态导入。**接入**：显式配置 `<JazorBrowserEntry Include="app.js" />`，并包含必须在启动时执行的模块；所有作者模块仍生成并检查。by @devhxj
- 新增固定字符串日期组件 `ElStringDatePicker`，支持 date/datetime 的选择和清空；Release HTML shell 可通过 `JazorFrontendUrls.GetStylesheets` 接入 manifest 中的样式。by @devhxj
- 数值与 union 绑定支持普通整数、float 和整数变量；嵌套 union 增加直接 `AsNumber`、`AsString`、`AsBool`、`AsDate` 等投影，保留原路径与强类型约束。属性提示由实际值域生成，覆盖现有绑定；可将 `Size="@(32d)"` 简化为 `Size="@(32)"`，将 `value?.AsSingle?.AsNumber` 简化为 `value?.AsNumber`。by @devhxj

#### 体验优化

- 普通日志显示 Emit 与 RazorVue 最终编译子阶段的耗时和即时工具输出，失败或取消说明当前阶段；启动期间取消会清理自身 Deno 进程树。by @devhxj
- 构建采样保留每个样本与原始日志，同时报告中位数、最大值和最慢样本；支持真实消费者、MSBuild 诊断、浏览器首屏/HMR 观测，以及 Release 入口、静态依赖和按需资源的原始/gzip 体积报告。gzip 为估算值，构建阶段计时不代表修改到可见延迟或长尾已经解决。by @devhxj
- RazorVue 页面编译减少重复语义绑定，复用仅限当前编译；内容未变化的库资源保持文件与时间戳，减少无关 Vite 更新。by @devhxj
- 本地候选准备可一次生成默认六包、本地源配置和身份报告，核对实际 nuspec 版本、SHA256、Git HEAD 与未提交源码指纹，并可恢复已选择同版本的消费者。by @devhxj

#### 破坏性变更

- Pagination 的 `OnCurrentChange` / `OnSizeChange` 回调参数改为 `Number`。**迁移**：handler 接收 `Number`，需要业务整数时使用 `(int)value`；日期组件设置 `ValueFormat`，清空接受 null。by @devhxj
- Union 投影按声明的分支判别，不匹配返回 null，接收者只求值一次；不会再把所有 `AsX` 当作原值。无法恢复精确标签的可赋值重叠分支、无法区分的结构化对象分支现在明确报错。**迁移**：使用可区分的模型或准确的显式宿主映射；读取原始路由的路径时可先调用 `router.Resolve(raw).Path`。by @devhxj
- 标准 Release 工程生成资源 manifest 并使用相对分包 URL。**迁移**：更新旧默认 Vite 配置或合并 `base: './'` 与 `build.manifest: 'manifest.json'`，随 `dist/**` 发布 manifest，通过 `GetStylesheets` 接入 CSS；可删除应用侧 `dist` 别名与目录扫描。by @devhxj

#### 问题修复

- 修复 Monaco 编辑器操作误用 ESM 根部导出，改为上游命名导出 `editor`；`Monaco.Create` 与模型操作的 C# 调用形式保持，消费者可删除自建 namespace 接线。by @devhxj
- 修复 Windows Vite 运行期间，作者模块重建重复安装未变化的依赖并覆写正在使用的原生包文件。已成功 restore/check 的 package/lock 身份未变化时复用外部依赖，作者模块继续检查；依赖改变或目录重建仍正常恢复。by @devhxj
- 标准前端工程可以重新生成缺失的 SDK 默认 Vite 配置，并明确 Vue feature flags；作者配置与替代构建工具继续由项目拥有。by @devhxj

#### New Features

- Select browser startup modules with `JazorBrowserEntry` or Emit's `--browser-entry`; RazorVue pages load during route navigation while layouts stay statically imported. **Setup**: specify `<JazorBrowserEntry Include="app.js" />` and include modules that must execute at startup. All authored modules are still emitted and checked. by @devhxj
- Add `ElStringDatePicker` for string-formatted date/datetime selection and clearing, and `JazorFrontendUrls.GetStylesheets` for manifest-based Release CSS links. by @devhxj
- Bind ordinary integers, floats, and integer variables to numeric unions. Nested unions gain direct `AsNumber`, `AsString`, `AsBool`, `AsDate`, and other projections while retaining existing paths and strong typing. Hints follow declared value domains across existing bindings. Simplify `Size="@(32d)"` to `Size="@(32)"` and `value?.AsSingle?.AsNumber` to `value?.AsNumber`. by @devhxj

#### Improvements

- Normal logs show Emit and final RazorVue compilation stages, timings, and live tool output. Failures and cancellation identify the current stage; startup cancellation cleans up the owned Deno process tree. by @devhxj
- Build measurements preserve every sample and raw log and report the median, maximum, and slowest sample. Measure real consumers, attach MSBuild diagnostics and browser first-screen/HMR observations, and inspect raw/gzip sizes for Release entry, static dependencies, and on-demand assets. Gzip is an estimate; stage timings do not establish edit-to-visible latency or prove that build tails are resolved. by @devhxj
- Reduce repeated semantic binding during RazorVue page compilation, with reuse confined to one compilation. Unchanged library resources retain their files and timestamps to avoid unrelated Vite updates. by @devhxj
- Prepare the default six local candidate packages, feed configuration, and identity report in one command. Check actual nuspec versions, SHA256, Git HEAD, and dirty source fingerprints, and optionally restore a consumer that already selects the same version. by @devhxj

#### Breaking Changes

- Pagination's `OnCurrentChange` / `OnSizeChange` callbacks now receive `Number`. **Migration**: accept `Number` and use `(int)value` for business integers. Configure the date component's `ValueFormat` and accept null when cleared. by @devhxj
- Union projections test their declared branches, return null on a mismatch, and evaluate the receiver once instead of treating every `AsX` as identity. Assignable branches requiring exact tags and indistinguishable structural object branches fail explicitly. **Migration**: use distinguishable models or accurate explicit host mappings; normalize a raw route with `router.Resolve(raw).Path` when a resolved path is needed. by @devhxj
- Standard Release projects emit an asset manifest and relative chunk URLs. **Migration**: refresh the old default Vite configuration or merge `base: './'` and `build.manifest: 'manifest.json'`, publish the manifest with `dist/**`, and link CSS through `GetStylesheets`; remove consumer-owned `dist` aliases and directory scans. by @devhxj

#### Bug Fixes

- Bind Monaco editor operations to the upstream named `editor` export instead of nonexistent ESM root exports. Keep the C# call forms for `Monaco.Create` and model operations; consumer namespace wiring can be removed. by @devhxj
- Stop source-only rebuilds from reinstalling unchanged dependencies and overwriting native package files held by Windows Vite. Reuse the external graph when successful restore/check package and lock identities match, continue checking authored modules, and restore normally when dependencies change or the directory is rebuilt. by @devhxj
- Regenerate missing SDK-default Vite configuration for standard frontend projects and declare Vue feature flags explicitly. Authored configuration and alternative build tools remain project-owned. by @devhxj

## 2026-10-09

### Jazor 1.0.0-preview.8

中文 | English

#### 新增功能

- Element Plus Select、Table、Dropdown 新增泛型组件，选项值、行事件、单元格 scoped slot 与 command 保留业务类型；新增强类型消息、通知、确认和 Prompt 服务。by @devhxj
- 官方 Razor SG 组件新增身份与 Vue 参数名冲突诊断；外部 wrapper 的常量默认 props 支持继承、调用处显式覆盖和 attribute splat 覆盖，错误指向作者源码。by @devhxj
- ASP.NET Core 前端宿主新增 `IServiceCollection.AddJazorFrontend`、`IApplicationBuilder.UseJazorPathBase` 和 `IApplicationBuilder.UseJazorFrontend`，Startup、`IStartupFilter` 与第三方框架可复用 HTTP、WebSocket、PathBase 和 Release 资源管线。by @devhxj
- Emit 按目标 RID 与 SDK runtime graph 选择兼容程序集，显式子路径导入复用唯一 npm/JSR 包身份；Release SSR 生成可独立运行的 `ssr/ssr-entry.js` 与本地 chunks，无需恢复 `node_modules`。by @devhxj
- 浏览器绑定补齐 live `DOMTokenList`、`IWindow.LiveLocation`（`WindowProxy` 同样可用）和 `Number` 到 `long`/`ulong` 的显式转换。超出 Number 安全整数范围的标识应保留字符串或 BigInt；结构化 JSON 通过调用方 replacer 将 BigInt 转为十进制字符串。by @devhxj
- 既有 C# DOM 事件通过 CLR 映射与 extension 访问原生浏览器属性，覆盖 12 种事件的精确 `NativeEvent`、input/drop `Files` 以及 `DataTransfer`、`DataTransferItem`、`TouchPoint`、`ElementReference` 投影。原生接口仍由 WebIDL 生成；`CurrentTarget` 与临时剪贴板/拖放数据应在 callback 中、首次 await 前读取。CLR `DataTransfer.Files`/`Items` 使用独立的 `NativeFiles`/`NativeItems` 入口。by @devhxj

#### 破坏性变更

- `Element.ClassList`、`Part`、`RelList` 等 token 属性从集合投影改为原生 live `DOMTokenList`。**迁移**：把 `Count` 改为 `Length`，通过 `GetItem(index)` 读取原生 `item(index)`，集合操作改用 `Add`、`Remove`、`Toggle` 等 DOM 方法。by @devhxj
- `ElTableColumn.ChildContent` 改为 `RenderFragment<ElTableSlotContext>` scoped slot；新增 `ElTypedTableColumn<TRow>` 使用 `ElTableSlotContext<TRow>` 保留行类型。**迁移**：Razor 自定义单元格通过 `Context="cell"` 访问 `cell.Row`、`cell.Column`、`cell.Index`；手工赋值 `ChildContent` 时改为接收该 context 的 fragment 工厂。by @devhxj
- Folder Publish 默认只复制 `dist/**` 和启用 SSR 时的 `ssr/**`，不再复制源码、根项目文件、lock 或 `node_modules`，source map 默认不发布。**迁移**：部署脚本托管 `dist/`，SSR 执行 `ssr/ssr-entry.js`；需要部署 source map 时设置 `JazorPublishSourceMaps=true`。by @devhxj

#### 问题修复

- 修复 inline getter 的空条件属性和方法访问丢失整链短路的问题；接收者保持单次求值。by @devhxj
- 修复 `ProgressEventArgs.Loaded`/`Total` 混用 Number 与 CLR BigInt carrier，原生 `NativeEvent` 继续使用 WebIDL Number。by @devhxj
- 修复外部组件显式参数仍被已覆盖的动态默认 initializer 拒绝的问题。by @devhxj
- RazorVue 保留 code-behind 产生的 Vue lifecycle helper import，条件分支使用稳定 Fragment 锚点；重复挂载、卸载及 loading/empty/data 切换保持资源清理与 DOM 范围正确。by @devhxj
- Development SSR 优先当前源码图，避免误用历史 Release bundle。by @devhxj
- npm/JSR 子路径包身份精确比较 Base64 完整性摘要，大小写差异在写出前报告冲突。by @devhxj
- MSBuild `JazorMode` 默认值改在 targets 阶段应用，项目条件属性可以覆盖；自定义或相对 `JazorDir` 只排除生成根，不吞掉 `Jazor/*.cs`、`.razor` 和其他作者输入。by @devhxj

#### 其他变更

- 开发者反馈回归纳入完整主线与覆盖率门禁；Release 包消费者验证运行闭包、PathBase、真实 Chrome 交互、Deno SSR 与 hydration，发布和 Wiki 验收同步新的目录与默认 source map 契约。by @devhxj
- 更新公共 API 基线并通过 Release 程序集比较、绑定生成与 inventory、XML 文档检查及 23 个 lockstep 包验证；当前指标与复现入口见[反馈验收](https://github.com/devhxj/Jazor/blob/v1.0.0-preview.8/docs/04-roadmap/preview8-developer-feedback.md)。by @devhxj

#### New Features

- Add generic Element Plus Select, Table, and Dropdown components that retain business types for option values, row events, scoped cell slots, and commands; add typed message, notification, confirmation, and Prompt services. by @devhxj
- Add component-identity and Vue parameter-name collision diagnostics to official Razor SG authoring. External wrapper constant defaults support inheritance, explicit parameters, and attribute splats, with errors located in authored source. by @devhxj
- Add `IServiceCollection.AddJazorFrontend`, `IApplicationBuilder.UseJazorPathBase`, and `IApplicationBuilder.UseJazorFrontend` so Startup, `IStartupFilter`, and framework integrations can reuse the HTTP, WebSocket, PathBase, and Release artifact pipeline. by @devhxj
- Select compatible assemblies by target RID and SDK runtime graph, and reuse one npm/JSR package identity for declared subpath imports. Release SSR produces an independently runnable `ssr/ssr-entry.js` with local chunks, without restoring `node_modules`. by @devhxj
- Add live `DOMTokenList`, `IWindow.LiveLocation` (also available on `WindowProxy`), and explicit `Number` to `long`/`ulong` conversions. Keep identifiers outside the safe Number integer range as strings or BigInt; serialize structural JSON with a caller-owned replacer that converts BigInt to decimal strings. by @devhxj
- Existing C# DOM events gain native browser properties through CLR mappings and extensions, covering precisely typed `NativeEvent` for 12 event families, input/drop `Files`, and `DataTransfer`, `DataTransferItem`, `TouchPoint`, and `ElementReference` projections. WebIDL still generates native interfaces. Read `CurrentTarget` and transient clipboard/drop data in the callback before the first await; use distinct `NativeFiles`/`NativeItems` entries for CLR `DataTransfer.Files`/`Items`. by @devhxj

#### Breaking Changes

- Change token properties such as `Element.ClassList`, `Part`, and `RelList` from collection projections to native live `DOMTokenList` values. **Migration**: replace `Count` with `Length`, use `GetItem(index)` for native `item(index)`, and use DOM methods such as `Add`, `Remove`, and `Toggle` for mutation. by @devhxj
- Change `ElTableColumn.ChildContent` to a `RenderFragment<ElTableSlotContext>` scoped slot; the new `ElTypedTableColumn<TRow>` keeps the row type through `ElTableSlotContext<TRow>`. **Migration**: use `Context="cell"` with `cell.Row`, `cell.Column`, and `cell.Index` in Razor cell templates; manual `ChildContent` assignments must accept that context and return a fragment. by @devhxj
- Folder Publish copies only `dist/**` and optional SSR `ssr/**`, excluding source, root project files, locks, and `node_modules`; source maps are excluded by default. **Migration**: serve `dist/` and run `ssr/ssr-entry.js` for SSR. Set `JazorPublishSourceMaps=true` when deployed maps are needed. by @devhxj

#### Bug Fixes

- Preserve null short-circuiting through entire inline getter property and method chains, with single evaluation of the receiver. by @devhxj
- Fix Number/CLR BigInt carrier mixing in `ProgressEventArgs.Loaded`/`Total`; native `NativeEvent` retains WebIDL Number values. by @devhxj
- Stop rejecting explicit external-component parameters because of an overridden dynamic default initializer. by @devhxj
- Preserve Vue lifecycle helper imports from code-behind and use stable Fragment anchors for conditional branches, keeping resource cleanup and DOM ranges correct across repeated mounting, unmounting, and loading/empty/data transitions. by @devhxj
- Prefer current source graphs for Development SSR instead of stale Release bundles. by @devhxj
- Compare npm/JSR subpath Base64 integrity digests exactly and report case-sensitive conflicts before writing output. by @devhxj
- Apply the `JazorMode` default in targets so project conditions can override it; custom or relative `JazorDir` values exclude only their generated root and keep authored `Jazor/*.cs`, `.razor`, and other inputs. by @devhxj

#### Chores

- Include developer-feedback regressions in the complete mainline and coverage gates. Release consumers verify runnable closures, PathBase, real Chrome interaction, Deno SSR, and hydration; release and Wiki checks follow the current layout and default source-map contract. by @devhxj
- Update the public API baseline and pass Release assembly comparison, binding generation/inventory, XML documentation, and 23 lockstep package checks. Current metrics and reproduction commands are in the [feedback validation](https://github.com/devhxj/Jazor/blob/v1.0.0-preview.8/docs/04-roadmap/preview8-developer-feedback.md). by @devhxj

## 2026-09-29

### Jazor 1.0.0-preview.7

中文 | English

#### 体验优化

- Development 的 Vite 代理现在经过统一宿主管线，代理响应会应用与 Release 资源和应用路由一致的安全响应头。by @devhxj
- Element Plus、FilePond、Floating UI 与 Lucide 的运行时依赖闭包现已完整物化；Deno 恢复会投影 npm alias，因此 `Select`、`Tooltip`、`Dropdown` 等 Popper 组件以及其他 Vue peer 依赖无需消费者额外添加 manifest 或 extern 垫片即可完成 Emit 与浏览器打包。by @devhxj
- JazorAdmin 的 Windows 浏览器 smoke 现在使用隔离的 Vite 动态端口与浏览器 profile；移动端会隐藏重复的桌面 IconBar，避免并行开发服务器、扩展写入和窄屏布局相互干扰。by @devhxj

#### 问题修复

- Emit 的程序集收集现在按真实程序集标识确定性去重 `lib/` 与 `runtimes/` 中的同一副本，优先显式根程序集和非 runtime 资产，并对同名但标识冲突的程序集给出明确错误，避免重复 `ModuleCatalog` 导致 Emit 以退出码 2 终止。by @devhxj

#### 其他变更

- Emit consumer 门禁按隔离 fixture 拆分并行运行，恢复包版本查询前的 MinVer 步骤；Windows SPA/SSR 发布消费者使用稳定一致的 headless Chrome 启动参数，Wiki 开发验证接受 Vite 内联 source map 并保留完整失败报告，同时移除已退役的生成产物快照。by @devhxj

#### Improvements

- Development Vite proxy responses now pass through the unified host pipeline and receive the same configured security headers as Release assets and application routes. by @devhxj
- Runtime dependency closures are now complete for Element Plus, FilePond, Floating UI, and Lucide. Deno restore materializes npm aliases, so Popper-based components such as `Select`, `Tooltip`, and `Dropdown`, along with the other Vue peer dependencies, emit and bundle without consumer-owned manifest or extern shims. by @devhxj
- The JazorAdmin Windows browser smoke now uses an isolated Vite dynamic port and browser profile; mobile layouts hide the duplicate desktop IconBar so concurrent dev servers, extension writes, and narrow viewport layout do not interfere. by @devhxj

#### Bug Fixes

- Emit now deduplicates identical assembly identities exposed through `lib/` and `runtimes/` deterministically, preferring explicit roots and non-runtime assets while reporting conflicting identities that share a simple name. This prevents duplicate `ModuleCatalog` discovery from terminating Emit with exit code 2. by @devhxj

#### Chores

- Split and parallelize isolated Emit consumer gates, restore MinVer before package-version lookup, use a stable shared headless Chrome launch contract for Windows SPA/SSR release consumers, accept Vite inline source maps in Wiki development verification while preserving complete failure reports, and remove retired generated-artifact snapshots. by @devhxj

## 2026-09-28

### Jazor 1.0.0-preview.6

中文 | English

#### 体验优化

- ASP.NET Core 前端宿主统一为 `AddJazorFrontend`、`UseJazorPathBase` 和 `UseJazorFrontend`：Development 由 `Jazor.AspNetCore.Dev` 通过 `DenoHost.Core.DenoProcess` 使用随包 Deno 启动、探测、代理并停止 Vite；其他环境直接托管 Release 产物。Visual Studio F5、Ctrl+F5 和 Folder Publish 不再依赖启动脚本、全局 Deno、`PATH`/`DENO_DIR`、SpaProxy 或 Hosting Startup。项目根、PathBase、请求前缀、Development/Release 入口和 Vite origin/task/timeout 由一份强类型 options 驱动，HTML shell 使用 `JazorFrontendUrls` 生成浏览器 URL。by @devhxj

#### 破坏性变更

- 删除 `AddJazorViteProxy`、`UseJazorViteProxy` 和 `JazorViteOptions`，不提供兼容别名或 fallback。**迁移**：把服务注册改为 `builder.AddJazorFrontend(...)`，在需要的中间件位置调用 `app.UseJazorPathBase()`，再调用 `app.UseJazorFrontend()`；删除 `Microsoft.AspNetCore.SpaProxy`、`SpaRoot`/`SpaProxy*` MSBuild 属性、`ASPNETCORE_HOSTINGSTARTUPASSEMBLIES` 以及手工设置 Deno `PATH`/`DENO_DIR` 的代码。新 API 仍随现有 `Jazor` 包交付，不新增 NuGet 包。by @devhxj

#### 问题修复

- 修复 RazorVue Release consumer 对 `components/` 目录下产物、source map 与 clean build 清单使用旧根路径的问题；DenoHost 执行与真实浏览器加载现在都按最终发射路径解析，删除或重建组件后产物保持确定。by @devhxj
- 修复 Windows 浏览器 smoke 的临时 HTTP 宿主偶发无效句柄问题，改由进程内 Kestrel 提供隔离静态文件服务，ElementReference、DOM 事件、框架原语、导航取消与异步生命周期场景可稳定验证。by @devhxj
- 修正 Pinia runtime manifest 的依赖闭包：普通 `pinia` 入口只恢复 `vue`，`nostics` 仅随 `@pinia/testing` 进入闭包，`@vue/devtools-api` 仅在显式选择时恢复。by @devhxj

#### Improvements

- Unify ASP.NET Core frontend hosting around `AddJazorFrontend`, `UseJazorPathBase`, and `UseJazorFrontend`. In Development, `Jazor.AspNetCore.Dev` uses `DenoHost.Core.DenoProcess` and the packaged Deno runtime to start, probe, proxy, and stop Vite; other environments serve Release artifacts directly. Visual Studio F5, Ctrl+F5, and Folder Publish no longer depend on launch scripts, global Deno, `PATH`/`DENO_DIR`, SpaProxy, or Hosting Startup. One strongly typed options graph drives the project root, PathBase, request prefix, Development/Release entries, and Vite origin/task/timeouts, while `JazorFrontendUrls` produces browser URLs for HTML shells. by @devhxj

#### Breaking Changes

- Remove `AddJazorViteProxy`, `UseJazorViteProxy`, and `JazorViteOptions` without compatibility aliases or fallback behavior. **Migration**: replace service registration with `builder.AddJazorFrontend(...)`, call `app.UseJazorPathBase()` at the required middleware position, and then call `app.UseJazorFrontend()`; remove `Microsoft.AspNetCore.SpaProxy`, the `SpaRoot`/`SpaProxy*` MSBuild properties, `ASPNETCORE_HOSTINGSTARTUPASSEMBLIES`, and code that mutates Deno `PATH`/`DENO_DIR`. The new API remains part of the existing `Jazor` package; no NuGet package is added. by @devhxj

#### Bug Fixes

- Fix RazorVue Release consumers that still resolved artifacts, source maps, and clean-build manifests from the old root instead of `components/`. DenoHost execution and real-browser loading now follow the final emitted paths, and component deletion or regeneration remains deterministic. by @devhxj
- Replace the Windows browser-smoke temporary HTTP host that could fail with an invalid handle with an isolated in-process Kestrel server. Element references, DOM events, framework primitives, navigation cancellation, and asynchronous lifecycle scenarios now verify reliably. by @devhxj
- Correct the Pinia runtime-manifest closure: the ordinary `pinia` entry restores only `vue`, `nostics` enters through `@pinia/testing`, and `@vue/devtools-api` is restored only when explicitly selected. by @devhxj

### Jazor 1.0.0-preview.5

中文 | English

#### 新增能力

- 首次以 lockstep `1.0.0-preview.5` NuGet 包发布 P3-A/B/C 与 Monaco 绑定：`ECMAScript.DateFns`、`ECMAScript.VueUse`、`ECMAScript.FloatingUi`、`ECMAScript.VeeValidate`、`ECMAScript.VueI18n`、`ECMAScript.VueQuery`、`ECMAScript.Monaco`、`ECMAScript.VueDraggable`、`ECMAScript.FilePond` 和 `ECMAScript.WangEditor`。这些包已进入默认 23 包发布目录；在补齐 browser smoke 与真实 RazorVue consumer 证据前仍保持 Guidance。by @devhxj
- Monaco 现已完整接入 solution、默认测试 lane、compiler/Emit materialization、公共 API 冻结与绑定文档门禁；发布包包含 editor、model、language、marker 以及显式声明的 worker ESM 入口。by @devhxj

#### 问题修复

- 发布候选与正式 tag 工作流统一使用 `publish-nuget.cs` 的默认公共包目录，移除会整体替换默认目录的旧显式选择器；SPA/SSR 发布消费者同时验证全部 23 个包存在且版本一致，避免已实现的生态包再次漏 pack 或漏 push。by @devhxj
- 公共 API 兼容性门禁扩展到 P3-A/B/C 与 Monaco，当前冻结快照为 76,105 条（8,948 个顶层声明、67,157 个成员声明），基线比较新增 0、删除 0；绑定文档门禁覆盖 26 个程序集并进入 RC 与主线 CI。by @devhxj
- 仓库自动化、测试宿主和 Windows workflow 将 TEMP、NuGet、Deno 与 npm 缓存统一限定在仓库目录内；TDesign `Icon` 样式入口修正为上游实际提供的 `tdesign-icons-vue-next/esm/style/index.css`。by @devhxj
- 明确 `ECMAScript.VuIcons` 已退役、`ECMAScript.Lucide` 是受支持的图标绑定；`ECMAScript.VueI18n` 继续维护并随本版本发布。by @devhxj

#### Features

- Publish the P3-A/B/C and Monaco bindings as lockstep `1.0.0-preview.5` NuGet packages for the first time: `ECMAScript.DateFns`, `ECMAScript.VueUse`, `ECMAScript.FloatingUi`, `ECMAScript.VeeValidate`, `ECMAScript.VueI18n`, `ECMAScript.VueQuery`, `ECMAScript.Monaco`, `ECMAScript.VueDraggable`, `ECMAScript.FilePond`, and `ECMAScript.WangEditor`. They now belong to the default 23-package release catalog and remain Guidance until browser-smoke and real RazorVue-consumer evidence is complete. by @devhxj
- Wire Monaco through the solution, default test lane, compiler/Emit materialization, public-API freeze, and binding-documentation gates. The package carries the editor, model, language, marker, and explicitly declared worker ESM entries. by @devhxj

#### Fixes

- Make release-candidate and official tag workflows consume the default `publish-nuget.cs` catalog instead of explicit selectors that replaced it. SPA and SSR release consumers now require all 23 packages at one lockstep version, preventing implemented ecosystem bindings from being omitted during pack or push. by @devhxj
- Extend public-API compatibility coverage to P3-A/B/C and Monaco. The frozen snapshot contains 76,105 entries (8,948 top-level declarations and 67,157 members) with zero additions and zero removals, while the binding-documentation gate covers 26 assemblies in RC and mainline CI. by @devhxj
- Keep TEMP, NuGet, Deno, and npm caches inside the repository across automation, test hosts, and Windows workflows. Correct the TDesign `Icon` stylesheet to the upstream `tdesign-icons-vue-next/esm/style/index.css` entry. by @devhxj
- Record `ECMAScript.VuIcons` as retired and `ECMAScript.Lucide` as the supported icon binding. `ECMAScript.VueI18n` remains maintained and ships in this release. by @devhxj

## 2026-09-22

### Jazor 1.0.0-preview.4

中文 | English

> **发布范围校正：** preview.4 的 tag 工作流只上传当时已接通的核心与既有生态包。`ECMAScript.DateFns`、`ECMAScript.VueUse`、`ECMAScript.FloatingUi`、`ECMAScript.VeeValidate`、`ECMAScript.VueI18n`、`ECMAScript.VueQuery`、`ECMAScript.Monaco`、`ECMAScript.VueDraggable`、`ECMAScript.FilePond` 和 `ECMAScript.WangEditor` 虽已具备主线源码、测试或接线，但没有随 preview.4 发布；发布链路现已统一到默认包集，计划随下一次 tag 一并发布。以下新增能力条目描述主线实现状态，不表示这些包已经可从 preview.4 NuGet 安装。by @devhxj

> **Release scope correction:** the preview.4 tag workflow uploaded only the core and previously wired ecosystem packages. `ECMAScript.DateFns`, `ECMAScript.VueUse`, `ECMAScript.FloatingUi`, `ECMAScript.VeeValidate`, `ECMAScript.VueI18n`, `ECMAScript.VueQuery`, `ECMAScript.Monaco`, `ECMAScript.VueDraggable`, `ECMAScript.FilePond`, and `ECMAScript.WangEditor` had mainline source, tests, or wiring but were not published with preview.4. The publishing path now uses the unified default package set, and these packages are planned for the next tag. The feature entries below describe mainline implementation status; they do not mean the packages can be installed from the preview.4 NuGet feed. by @devhxj

#### 新增能力

- 新增 `ECMAScript.DateFns` JS resource library（P3-A 首个交付物）：锁定 date-fns 4.4.0 上游（npm SHA-512 integrity + manifest schema 2 + 367 模块资源闭包 + MIT 许可证），提供解析、格式化、加减、比较、区间、模块默认选项共 59 个纯函数绑定与 12 个精选 locale（`date-fns/locale` 生成桥），日期参数统一使用 JavaScript `Date` 宿主类型。配套 `ECMAScript.DateFns.Test` 覆盖 manifest/哈希/inventory fingerprint、上游导出 drift 检查与编译器 emission；`Jazor.EmitTest` 验证真实 materialization 闭包自包含；`test-dotnet.cs` 新增 `date-fns` lane。真实 RazorVue 页面与浏览器 smoke 证据归属 P3-A 退出条件，进入 Support 矩阵前保持 Guidance。by @devhxj
- 新增 `ECMAScript.VueUse`（VueUse 15.0.0）：以组合式 API 绑定 69 个策展 composable，覆盖浏览器/元素、存储/设备、时间、事件与状态/工具分组；`Object`/`Any` 域改用泛型（`CreateEventHook<T>`、`UseAsyncState<T>`、`ComputedAsync<T>`、`ComputedEager<T>`、`UseSorted<T>`），响应式返回值投影到 `ECMAScript.Vue` 的 ref/computed 契约。资源闭包锁定 `@vueuse/core` 与 `@vueuse/shared` 两个逻辑入口。by @devhxj
- 新增 `ECMAScript.FloatingUi`（`@floating-ui/vue` 2.0.1）：提供 `useFloating` 组合式函数、`offset`/`shift`/`flip`/`size`/`arrow`/`autoPlacement`/`hide`/`inline`/`limitShift` 中间件工厂，以及 `autoUpdate`、`computePosition`；资源闭包跨 4 个 `@floating-ui/*` 包，各包版本分别锁定并记入 inventory，作者入口的 `vue` peer 由 `ECMAScript.Vue` 资源库提供。by @devhxj
- 新增 `scripts/csharp/generate-vueuse.cs` 与 `scripts/csharp/generate-floating-ui.cs`：按 registry integrity 锁定上游、按入口裸 import 推导闭包边，并在上游引入未收录包引用时显式失败；生成文本统一 LF 写出以保证 manifest 哈希在 fresh clone 后仍可校验。两个包的测试项目、`vueuse`/`floating-ui` 主线 lane、发布包目录与文档门禁同步接入。by @devhxj

- 新增 P3-C 交互组件与媒体资源绑定：`ECMAScript.VueDraggable`（vue-draggable-plus 0.6.1，`useDraggable` 与泛型组件代理 `VueDraggableList<TItem>`，SortableJS 常用选项与 12 个事件回调）、`ECMAScript.FilePond`（`vue-filepond` 8.0.0 + 核心 `filepond` 4.32.12，核心命令式 API 与 `FilePondInstance`，默认导出工厂代理 `VueFilePond`，随包交付 `filepond.css`）、`ECMAScript.WangEditor`（`@wangeditor/editor-for-vue` 5.1.12 + 核心 `@wangeditor/editor` 5.1.23，`Editor`/`Toolbar` 组件代理、双向 HTML 与生命周期配置，随包交付编辑器样式）。三包测试 12/13/11 项覆盖 manifest/样式哈希、上游导出 drift、组件代理契约、浏览器安全（无顶层 `process.env`）与编译器 emission；`Jazor.EmitTest` 新增 `Materialize_P3CComponentClosures_ResolveTheirEntryGraphs`。**注意**：`@wangeditor/editor-for-vue` 的 npm `latest` 是 Vue 2 版本，必须锁定 5.1.x。by @devhxj
- 新增 P3-B 表单、国际化与服务端状态绑定：`ECMAScript.VeeValidate`（vee-validate 4.15.1，`useForm`/`useField`/`useFieldArray` 与字段状态读写，返回类型为泛型 `VeeValidateFormReturn<TValues>` 等）、`ECMAScript.VueI18n`（vue-i18n 11.4.12，`createI18n`/`useI18n` 与 Composer 的 locale/messages/`t`/`te`/`tm`/`d`，闭包含 `@intlify/*` 三包）、`ECMAScript.VueQuery`（`@tanstack/vue-query` 5.103.1，`VueQueryPlugin`/`useQuery`/`useMutation`/`useIsFetching`/`useIsMutating`，闭包含 `@tanstack/query-core`、`@tanstack/match-sorter-utils`、`vue-demi`）。三包均满足强类型契约、manifest schema 2 与 MIT 许可证；`vue` 与 `@vue/devtools-api` peer 由 `ECMAScript.Vue` 资源库提供。配套测试 VeeValidate 14、VueI18n 8、VueQuery 9 项，含 manifest 哈希、上游导出 drift、inventory fingerprint 与编译器发射覆盖；`Jazor.EmitTest` 新增 `Materialize_P3BClosures_ResolveTheirEntryGraphs` 验证三包真实 materialization 与 peer provider 解析；`test-dotnet.cs` 新增 `vee-validate`/`vue-i18n`/`vue-query` lane。真实 RazorVue 页面与浏览器 smoke 证据归属 P3-B 退出条件，进入 Support 矩阵前保持 Guidance。by @devhxj

#### Features

- Add the P3-B form, internationalization, and server-state bindings: `ECMAScript.VeeValidate` (vee-validate 4.15.1 with `useForm`/`useField`/`useFieldArray` and field state reads/writes typed as generics such as `VeeValidateFormReturn<TValues>`), `ECMAScript.VueI18n` (vue-i18n 11.4.12 with `createI18n`/`useI18n` plus the Composer's locale/messages/`t`/`te`/`tm`/`d`, closing over three `@intlify/*` packages), and `ECMAScript.VueQuery` (`@tanstack/vue-query` 5.103.1 with `VueQueryPlugin`/`useQuery`/`useMutation`/`useIsFetching`/`useIsMutating`, closing over `@tanstack/query-core`, `@tanstack/match-sorter-utils`, and `vue-demi`). All three keep strongly typed contracts, manifest schema 2, and the MIT license; the `vue` and `@vue/devtools-api` peers come from the `ECMAScript.Vue` resource library. Tests cover 14, 8, and 9 cases respectively across manifest hashes, upstream export drift, inventory fingerprints, and compiler emission; `Jazor.EmitTest` adds `Materialize_P3BClosures_ResolveTheirEntryGraphs` for real materialization and peer-provider resolution; `test-dotnet.cs` gains `vee-validate`/`vue-i18n`/`vue-query` lanes. Real RazorVue page and browser smoke evidence belongs to the P3-B exit criteria, so the packages stay Guidance until they enter the Support matrix. by @devhxj
- Add the `ECMAScript.DateFns` JS resource library (first P3-A deliverable): locks date-fns 4.4.0 upstream (npm SHA-512 integrity, manifest schema 2, a 367-module resource closure, and the MIT license) and binds 59 pure functions across parsing, formatting, arithmetic, comparison, intervals, and module defaults, plus 12 curated locales through the generated `date-fns/locale` bridge; date arguments use the JavaScript `Date` host type. `ECMAScript.DateFns.Test` covers manifest/hash/inventory fingerprint checks, upstream export drift detection, and compiler emission; `Jazor.EmitTest` verifies the real materialization closure is self-contained; `test-dotnet.cs` gains a `date-fns` lane. Real RazorVue page and browser smoke evidence belongs to the P3-A exit criteria, so the package stays Guidance until it enters the Support matrix. by @devhxj
- Add `ECMAScript.VueUse` (VueUse 15.0.0): binds 69 curated composables across browser/element, storage/device, time, events, and state/utility groups; `Object`/`Any` domains become generics (`CreateEventHook<T>`, `UseAsyncState<T>`, `ComputedAsync<T>`, `ComputedEager<T>`, `UseSorted<T>`), and reactive returns project onto the `ECMAScript.Vue` ref/computed contracts. The resource closure locks the two logical entries `@vueuse/core` and `@vueuse/shared`. by @devhxj
- Add `ECMAScript.FloatingUi` (`@floating-ui/vue` 2.0.1): provides the `useFloating` composable, the `offset`/`shift`/`flip`/`size`/`arrow`/`autoPlacement`/`hide`/`inline`/`limitShift` middleware factories, and `autoUpdate`/`computePosition`. The resource closure spans four `@floating-ui/*` packages with per-package locked versions recorded in the inventory, and the author entry's `vue` peer is supplied by the `ECMAScript.Vue` library. by @devhxj
- Add `scripts/csharp/generate-vueuse.cs` and `scripts/csharp/generate-floating-ui.cs`: they lock upstream by registry integrity, derive closure edges from each entry's bare imports, and fail explicitly when upstream adds an unlisted package reference; generated text is written as LF so manifest hashes stay verifiable after a fresh clone. Both packages wire in their test projects, `vueuse`/`floating-ui` mainline lanes, publish catalog, and documentation gate. by @devhxj

- Add the P3-C interaction-component and media bindings: `ECMAScript.VueDraggable` (vue-draggable-plus 0.6.1 with `useDraggable` and the generic component proxy `VueDraggableList<TItem>`, plus SortableJS options and 12 event callbacks), `ECMAScript.FilePond` (`vue-filepond` 8.0.0 with core `filepond` 4.32.12, the core imperative API and `FilePondInstance`, the default-export factory proxy `VueFilePond`, shipping `filepond.css`), and `ECMAScript.WangEditor` (`@wangeditor/editor-for-vue` 5.1.12 with core `@wangeditor/editor` 5.1.23, `Editor`/`Toolbar` proxies, two-way HTML and lifecycle config, shipping the editor stylesheet). Tests cover 12/13/11 cases across manifest and style hashes, upstream export drift, component proxy contracts, browser safety (no top-level `process.env`), and compiler emission; `Jazor.EmitTest` adds `Materialize_P3CComponentClosures_ResolveTheirEntryGraphs`. **Note**: the npm `latest` of `@wangeditor/editor-for-vue` targets Vue 2, so 5.1.x is pinned instead. by @devhxj

#### 破坏性变更

绑定声明面、产物布局与 Emit 写入语义在本轮统一收敛到「标准前端项目」契约（详见 `docs/02-architecture/library-artifact-contract.md` 与 `docs/02-architecture/library-artifact-contract.md`）。以下迁移在 `0.x` 阶段以 `MINOR` 交付，逐项给出迁移路径。

- **`[ECMAScript]` 从三参数收敛为单参数**：删除 `Transform` 枚举与 `ECMAScriptAttribute.Validate` 的组合规则，`[ECMAScript]` 只保留一个 import specifier 参数。**迁移**：`[ECMAScript("pkg", Transform.Component, "Export")]` → `[ECMAScript("<上游公开入口>")]` + `[ECMAScriptName("Export")]`；仅当导出名不等于类型名时才需要 `[ECMAScriptName]`（2294 处声明已迁移，232 处补名字，1 处 `default` 显式化）。`[ECMAScript]`（无参）与 `[ECMAScriptModule("path")]` 语义不变。
- **绑定 specifier 改为上游公开入口**：`[ECMAScript("<specifier>")]` 逐字写进生成 import，不再经绑定私有的「逻辑名 → 真入口」别名表。**迁移**：把声明值与 `manifest.json` 的 `imports` 键一起改写为上游可解析路径，例如 `element-plus/affix/ElAffix` → `element-plus/es/components/affix/index.mjs`、`tdesign-vue-next/button/Button` → `tdesign-vue-next/es/button/index.mjs`、`monaco-editor` → `monaco-editor/editor/editor.api.js`。不迁移会在 Deno/NetPack 解析阶段直接失败（旧简写在上游并不存在）。
- **同一模块多处声明按「模块 × 导出名」归并**：一个上游模块导出多个组件是正常形态（`vuetify/components/VCard` 导出 6 个组件），`manifest.json` 的 `imports` 因而不再有「一组件一条」，改为「一模块一条」。**迁移**：只按 specifier 去重，不要假设一组件一条记录。
- **成对 profile 字段退役**：`manifest.json` 中 `development`/`production`、`developmentDependencies`/`productionDependencies` 等成对字段统一为单值；profile 差异交由上游 package 的 `exports` conditions 解析。**迁移**：删去生产向字段，`development` 保留为唯一取值（值必须相同）。
- **`packages/` 包投影退役**：ECMAScript 自有源码 carrier（`clr/**`、`runtime/vu-icons/**`、`dist/**`）按声明路径直接写入项目源码树，不再生成 `jazor/packages/<name>/` 合成本地包，也不再生成合成 `package-lock.json`。**迁移**：`jazor` 下引用 `packages/...` 的路径改为项目相对路径；依赖恢复统一交给 Deno（`node_modules` + `deno.lock`）。
- **Emit 改为就地写入**：删除 `--clean` 与整目录 staging/备份/回滚（`OutputTransaction`、`DirectoryTransaction`、`MaterializationTransaction`），改为逐文件 temp+rename + 清单差异收敛。**迁移**：从 `Jazor.targets` 调用或脚本中移除 `--clean true`；`jazor/` 不再出现 `.jazor-output-*`、`.jazor-emit-*`、`.jazor-library-*`、`.jazor-ssr-materialization-*` 等兄弟目录。增量收敛仍保证删除的组件不再残留。
- **`[Css]` 与形态判别退役，样式统一走 `[Style]`**：不再把样式边分为「JS 模块」与「样式表」两类。**迁移**：样式依赖改写为可重复的 `[Style("<specifier>")]`，挂在对应 `[ECMAScript]` 入口上；编译器在使用点发射普通 side-effect import，下游 CSS 处理交给标准工具链（Jazor 不产出样式清单、不注入 `<link>`、不拼接 CSS）。
- **组件身份改约定判定**：删除按 `Transform.Component` 跳过的逻辑，改为 `ComponentBase` 派生 + Vue marker 判定。**迁移**：自定义组件无需声明 `Transform.Component`，但必须实现 Vue 组件 marker 接口。

#### Breaking Changes

The binding declaration surface, artifact layout, and Emit write semantics now converge on the standard frontend project contract (see `docs/02-architecture/library-artifact-contract.md` and `docs/02-architecture/library-artifact-contract.md`). On `0.x` these land as `MINOR`, and each carries its migration path.

- **`[ECMAScript]` collapses from three parameters to one**: the `Transform` enum and `ECMAScriptAttribute.Validate` combination rules are removed; `[ECMAScript]` keeps a single import-specifier argument. **Migration**: `[ECMAScript("pkg", Transform.Component, "Export")]` becomes `[ECMAScript("<upstream entry>")]` plus `[ECMAScriptName("Export")]`, and the name attribute is only needed when the export name differs from the type name (2294 declarations migrated, 232 names added, 1 explicit `default`). Parameterless `[ECMAScript]` and `[ECMAScriptModule("path")]` keep their meaning.
- **Binding specifiers now name the upstream public entry**: `[ECMAScript("<specifier>")]` is written verbatim into the generated import instead of being resolved through a binding-private alias table. **Migration**: rewrite the declaration and the `manifest.json` `imports` key together to the resolvable upstream path, for example `element-plus/affix/ElAffix` to `element-plus/es/components/affix/index.mjs`, `tdesign-vue-next/button/Button` to `tdesign-vue-next/es/button/index.mjs`, and `monaco-editor` to `monaco-editor/editor/editor.api.js`. The old shorthands do not exist upstream and fail at Deno/NetPack resolution.
- **Multiple declarations of one module merge by module and export name**: a single upstream module exporting several components is normal (`vuetify/components/VCard` exports six), so `manifest.json` `imports` now holds one record per module rather than one per component. **Migration**: dedupe by specifier and do not assume a record per component.
- **Paired profile fields are retired**: `development`/`production` and `developmentDependencies`/`productionDependencies` and their siblings collapse to single values, and profile differences are resolved by the upstream package's `exports` conditions. **Migration**: drop the production-facing fields; `development` remains the single value and the two must agree.
- **`packages/` projection is retired**: ECMAScript-owned source carriers (`clr/**`, `runtime/vu-icons/**`, `dist/**`) are written straight into the project source tree at their declared paths instead of being projected into synthesized local packages under `jazor/packages/<name>/`, and no synthesized `package-lock.json` is produced. **Migration**: references to `packages/...` under `jazor` become project-relative paths, and dependency restore is handed entirely to Deno (`node_modules` plus `deno.lock`).
- **Emit writes in place**: `--clean` and whole-directory staging/backup/rollback (`OutputTransaction`, `DirectoryTransaction`, `MaterializationTransaction`) are removed in favor of per-file temp-plus-rename with manifest-diff convergence. **Migration**: remove `--clean true` from `Jazor.targets` invocations or scripts; sibling directories such as `.jazor-output-*`, `.jazor-emit-*`, `.jazor-library-*`, and `.jazor-ssr-materialization-*` no longer appear. Incremental convergence still removes deleted components.
- **`[Css]` and shape discrimination are retired in favor of `[Style]`**: style edges are no longer split into "JS module" and "stylesheet" classes. **Migration**: declare style dependencies as repeatable `[Style("<specifier>")]` on the corresponding `[ECMAScript]` entry; the compiler emits a plain side-effect import at the use site and leaves CSS processing to the standard toolchain (Jazor produces no style manifest, injects no `<link>`, and concatenates no CSS).
- **Component identity is now convention-based**: the `Transform.Component` skip logic is removed in favor of `ComponentBase` derivation plus a Vue marker. **Migration**: custom components no longer declare `Transform.Component` but must implement the Vue component marker interface.

## 2026-09-16

### Jazor 1.0.0-preview.3

中文 | English

#### 体验优化

- `Jazor.AspNetCore` / `Jazor.AspNetCore.Dev` 补全公开 API XML 注释，随 `Jazor` 包交付；新增 SPA、SSR、HMR 接入指南，说明中间件顺序、默认值和运行边界。by @devhxj

#### 问题修复

- 补齐 `Jazor.Analyzer` 的属性读写、运算符、闭合泛型与嵌套实参、推断局部类型、record struct 签名、外部 host 返回类型及 `as` 运行时别名歧义预诊断；保留泛型参数与编译域边界。by @devhxj

#### 其他变更

- **破坏性变更**：Vue Data UI 的 71 个组件及配套公开类型统一采用 `Vd` 前缀。将 Razor 标签与 C# 类型中的 `VueUi*` / `VueDataUi*` 改为 `Vd*`，例如 `VueUiDonut` → `VdDonut`、`VueDataUiTheme` → `VdTheme`。包名、命名空间和上游 JavaScript 导出不变。此命名调整在 1.0 稳定版前完成。by @devhxj
- 移除空的 `ECMAScript.Blazor` 项目及 `Jazor.Vue` 对应 DLL/PDB；删除手工配置的旧程序集引用。CLR 映射继续由 `Jazor.CLR` 提供。by @devhxj
- 统一当前文档与安装示例版本，明确镜像、预发布和主分支差异；修正人工完成核心首版及首批 500 个测试、历时近两年的开发说明。by @devhxj

#### Improvements

- Ship public API XML documentation for `Jazor.AspNetCore` and `Jazor.AspNetCore.Dev` in the `Jazor` package, with SPA, SSR, and HMR guides covering middleware order, defaults, and runtime boundaries. by @devhxj

#### Bug Fixes

- Complete analyzer pre-diagnostics for property accessors, operators, closed and nested generic arguments, inferred locals, record struct signatures, external host results, and ambiguous runtime aliases in `as` casts. Preserve type-parameter and compilation-domain boundaries. by @devhxj

#### Chores

- **Breaking change**: Rename all 71 Vue Data UI components and supporting public types to the `Vd` prefix. Migrate Razor tags and C# references from `VueUi*` / `VueDataUi*` to `Vd*`, such as `VueUiDonut` → `VdDonut` and `VueDataUiTheme` → `VdTheme`. Package names, namespaces, and upstream JavaScript exports are unchanged. This naming adjustment precedes stable 1.0. by @devhxj
- Remove the empty `ECMAScript.Blazor` project and DLL/PDB payload from `Jazor.Vue`; remove manual references to the retired assembly. CLR mappings remain in `Jazor.CLR`. by @devhxj
- Align current documentation and installation versions, explain mirror/prerelease/main-branch differences, and clarify the nearly two years of handwritten core implementations and first 500 tests. by @devhxj

## 2026-09-15

### Jazor 1.0.0-preview.2

#### 体验优化

- ECMAScript 基础库及 Vue、Pinia、Vue Router、Element Plus、Vuetify、TDesign、Style、Vu Icons、Vue Data UI 和 Devtools 绑定现在为公开类型、方法、属性、枚举和枚举值提供可直接指导开发的 XML 文档，并优先保留锁定上游版本的原始说明。by @devhxj
- NuGet 包现在随程序集交付 XML 文档，IDE 安装包后即可显示绑定 API 说明。by @devhxj

#### 问题修复

- Emit 输出目录被占用时现在保留原始锁定异常，便于定位残留终端或进程导致的构建失败。by @devhxj

#### 其他变更

- Web IDL 绑定接入带来源、许可证和采集日期的 MDN 文档快照，并增加生成器回归校验，确保原始注释换行可安全转换为 XML。by @devhxj

New Features

Improvements

- ECMAScript core and Vue, Pinia, Vue Router, Element Plus, Vuetify, TDesign, Style, Vu Icons, Vue Data UI, and Devtools bindings now provide actionable XML documentation for public types, methods, properties, enums, and enum values while retaining original comments from pinned upstream versions whenever available. by @devhxj
- NuGet packages now ship the assembly XML documentation so IDE help is available immediately after installation. by @devhxj

Bug Fixes

- Emit now preserves the original output-lock exception when an output directory is in use, making stale terminals or processes easier to identify. by @devhxj

Chores

- Web IDL bindings now use MDN documentation snapshots with source, license, and retrieval metadata, with generator regression checks for safe XML conversion of multiline comments. by @devhxj

## 2026-09-14

### Jazor 1.0.0-preview.1

> 首个 1.0 preview：核心公共 API 已冻结候选，支持范围内的编译、Razor-to-Vue、SSR、资源交付和 Vue 绑定能力已通过真实消费者验证。0.60.0 → 1.0.0-preview.1 无已知迁移要求；明确的 Guidance/Reject 边界保持不变。

- 公共 API 基线与当前快照一致（`76108` 条，新增 `0`、删除 `0`），所有 Jazor 与 ECMAScript 包继续 lockstep 版本。
- Compiler、CLR、Razor Source Generator、Emit 及生态主线测试全部通过；核心计数为 Compiler `10711/10711`、CLR `5089/5089`、Razor SG `4982/4982`、Emit `202/202`。
- RazorVue.Authoring 与 JazorAdmin 已通过 Release 隔离 NuGet consumer、PathBase 资源闭包和 Chrome 浏览器 smoke；typed bootstrap、诊断协议和 Element Plus、Vuetify、TDesign binding contract 门禁均通过。
- 继续明确拒绝完整 CLR、未映射外部 API、IJSRuntime 字符串互操作和 Microsoft/Blazor 内置 UI 组件；替代路径与支持子集见当前文档。

### Jazor 1.0.0-preview.1 (English)

> First 1.0 preview: the core public API is freeze-candidate ready, and the supported compiler, Razor-to-Vue, SSR, artifact-delivery, and Vue-binding paths have passed real-consumer verification. No known migration is required from 0.60.0 to 1.0.0-preview.1; the documented Guidance/Reject boundaries remain unchanged.

- The public API baseline matches the current snapshot (`76,108` entries, `0` added, `0` removed), with all Jazor and ECMAScript packages kept in lockstep.
- Compiler, CLR, Razor Source Generator, Emit, and ecosystem mainline suites pass; core counts are Compiler `10,711/10,711`, CLR `5,089/5,089`, Razor SG `4,982/4,982`, and Emit `202/202`.
- RazorVue.Authoring and JazorAdmin pass Release isolated NuGet consumer, PathBase artifact-closure, and Chrome browser smoke checks; typed bootstrap, diagnostics, and Element Plus, Vuetify, and TDesign binding-contract gates also pass.
- Full CLR, unmapped external APIs, string-based IJSRuntime interop, and Microsoft/Blazor built-in UI components remain explicitly rejected; supported subsets and alternatives are documented in the current guides.

### 后续产品收口

- Release Candidate 现在纳入 Release 样例业务回归矩阵；Vue Router development runtime 显式声明 `nostics` 依赖，确保浏览器资源闭包可物化。by @devhxj

- Release Candidate now includes the Release sample application regression matrix; the Vue Router development runtime explicitly declares its `nostics` dependency so the browser resource closure is materialized correctly. by @devhxj

- Release Candidate Verification 现在把 RazorVue diagnostics protocol 作为独立 stage 运行，并将成功/失败 JSON、SARIF 和摘要归档到候选目录。by @devhxj

- Vue binding contract reports now include stable component/export/prop/event/slot inventory counts and fingerprints for upstream drift review. by @devhxj

Product closure follow-up

- Vue binding contract reports now include stable component/export/prop/event/slot inventory counts and fingerprints for upstream drift review. by @devhxj

- Vue binding contract verification now emits schema `1.0` JSON and Markdown reports, and Quality Gates plus release candidates archive the evidence for review. by @devhxj

- 1.0 核心冻结复核已完成：公共 API 基线无新增/删除，Compiler、CLR、Razor SG、Emit 主线测试、三套绑定契约、typed bootstrap，以及两个 Release Chrome 样例消费者均通过；长期发布认证、多版本矩阵和性能趋势列为 1.0 后运营项。by @devhxj

- Core 1.0 freeze review is complete: the public API baseline has no additions or removals, and the Compiler, CLR, Razor SG, Emit, three binding-contract, typed-bootstrap, and two Release Chrome sample-consumer gates all pass. Long-term publishing authentication, version matrices, and performance trends are tracked as post-1.0 operations. by @devhxj

Product closure follow-up

- Vue binding contract verification now emits schema `1.0` JSON and Markdown reports, and Quality Gates plus release candidates archive the evidence for review. by @devhxj

- Release Candidate Verification now runs the RazorVue diagnostics protocol as an independent stage and archives its success/failure JSON, SARIF, and summary under the candidate directory. by @devhxj

- Quality Gates 新增 RazorVue diagnostics protocol 门禁，在隔离 fixture 中持续验证成功链路、source map 断链和 generated C# 缺失，并归档 JSON/SARIF remediation 证据。by @devhxj

- Add a RazorVue diagnostics protocol gate to Quality Gates. It continuously verifies successful chains, source-map breaks, and missing generated C# in isolated fixtures, archiving JSON/SARIF remediation evidence. by @devhxj

## 2026-09-13

### 后续产品收口

- RazorVue 链路检查器新增 schema `1.0` remediation 报告，可在成功和失败时统一输出链路事实、稳定诊断 ID、HelpLink 与最小修复建议；SARIF 复用同一诊断目录，便于 IDE/CI 集成。by @devhxj

Product closure follow-up

- Add a schema `1.0` remediation report to the RazorVue chain inspector. Successful and failed runs now expose the same chain facts, stable diagnostic IDs, HelpLinks, and minimal fixes; SARIF reuses the same catalog for IDE and CI integration. by @devhxj

## 2026-09-12

### Jazor 0.60.0

#### 其他变更

- 公共 API 兼容性门禁现在覆盖宿主、开发 reload、`Jazor.Admin`、`Jazor.Vue` 与已发布 ECMAScript 绑定程序集；缺失候选基线会阻断 CI，候选快照保存在 `docs/03-guides/public-api-baseline.snapshot.md`。by @devhxj
- Quality Gates 新增隔离输出的 Release 主线测试，并要求手动发布流程同样通过 Pinia 生态验证；Emit 当前套件为 `201/201`。by @devhxj
- 当前 TDesign 和持续浏览器门禁统一使用 Google Chrome；历史版本记录保持不变。by @devhxj
- 修正 TDesign 1.20.7 声明快照计数漂移，重新生成后保持 120/120 文档组件绑定与 118 个 runtime 组件门禁一致。by @devhxj
- Quality Gates 新增独立 Vue binding contract job，发布候选会强制检查三套生成快照、manifest 与上游版本一致性。by @devhxj
- Vue binding contract job 现在上传完整检查日志，失败运行也保留可追溯证据。by @devhxj
- 重新采集并统一 Compiler 与 Razor SG 覆盖率证据，当前分别为 `10711/10711`、`99.42%/97.15%` 与 `4982/4982`、`97.53%/94.30%`（行/分支）。by @devhxj
- Quality Gates 每周归档 RazorVue clean/incremental 构建趋势；benchmark 同时生成 JSON 与 Markdown 摘要，持续观测不等同于宣称优化收益。by @devhxj
- Wiki Chrome browser 与发布 consumer 现以 Node 20/22 矩阵持续验证；发布打包流程仍使用 Node 22。by @devhxj
- `inspect-razorvue-chain.cs` 新增 SARIF 2.1.0 输出，断链诊断可由 IDE 直接消费稳定 ID、HelpLink 和作者源位置。by @devhxj
- 发布 workflow 在 NuGet 打包前强制校验带日期的 CHANGELOG 版本章节，避免无整理的自动生成说明进入正式发布。by @devhxj
- 新增 `verify-release-candidate.cs` 与手动 Release Candidate workflow，统一归档 1.0 候选的 API、质量、包形状和 SPA/SSR consumer 证据。by @devhxj
- 发布候选覆盖率报告现在写入候选专用目录，并连同工具链矩阵一起归档，避免 RC 证据散落在共享质量目录。by @devhxj
- Wiki 文档导入器现在默认排除大型机器快照（`*.snapshot.md`），并提供显式开关用于完整检查，避免发布 consumer 因 C# 用户字符串池上限失败。by @devhxj

Other Changes

- Extend the public API compatibility gate to host, development reload, `Jazor.Admin`, `Jazor.Vue`, and published ECMAScript binding assemblies. CI now blocks when the candidate baseline is missing; the retained snapshot is `docs/03-guides/public-api-baseline.snapshot.md`. by @devhxj
- Add an isolated-output Release main test lane to Quality Gates and require Pinia ecosystem verification for manual publishing as well as tag publishing; the current Emit suite is `201/201`. by @devhxj
- Current TDesign and continuous browser gates consistently use Google Chrome; historical release entries are unchanged. by @devhxj
- Correct the TDesign 1.20.7 declaration snapshot count drift so the regenerated metadata remains aligned with the 120/120 documented bindings and 118 runtime component gate. by @devhxj
- Add a dedicated Vue binding contract job to Quality Gates so release candidates enforce generated snapshot, manifest, and upstream version consistency across all three binding libraries. by @devhxj
- Upload the complete Vue binding contract log, including failed runs, as traceable CI evidence. by @devhxj
- Recollect and align Compiler and Razor SG coverage evidence: `10711/10711` with `99.42%/97.15%`, and `4982/4982` with `97.53%/94.30%` (line/branch). by @devhxj
- Archive weekly RazorVue clean/incremental build trends in Quality Gates; the benchmark now emits JSON and Markdown summaries, preserving observation without claiming an optimization gain. by @devhxj
- Run Wiki Chrome browser and publish consumer checks across a Node 20/22 matrix; the packaging workflow remains on Node 22. by @devhxj
- Add SARIF 2.1.0 output to `inspect-razorvue-chain.cs`, allowing IDEs to consume stable IDs, HelpLinks, and authored source locations for broken-chain diagnostics. by @devhxj
- Require a dated, non-empty CHANGELOG version section before NuGet packaging so uncurated generated notes cannot enter an official release. by @devhxj
- Add `verify-release-candidate.cs` and a manual Release Candidate workflow to archive API, quality, package-shape, and SPA/SSR consumer evidence in one 1.0 candidate run. by @devhxj
- Write release-candidate coverage reports under the candidate directory and archive them with the toolchain matrix so RC evidence is not scattered across the shared quality directory. by @devhxj
- Keep large machine snapshots (`*.snapshot.md`) out of the default Wiki browser catalog, with an explicit full-import switch for evidence checks, so release consumers do not hit the C# user-string pool limit. by @devhxj

## 2026-09-11

### Jazor 0.50.0

> 三套 Vue 组件绑定库升级至最新稳定版本，更新生成契约与浏览器资源；TDesign 新版类型语法兼容性同步修复。
> Upgrade the three Vue component bindings to current stable releases, refresh generated contracts and browser assets, and fix compatibility with TDesign's newer TypeScript syntax.

#### 新增功能

- `ECMAScript.Style` 支持按值域安全地使用 `|` 组合 padding、transform 和 filter；padding 通过中间类型限制为最多四值，其它简写继续使用命名工厂。by @devhxj

New Features

- `ECMAScript.Style` now supports type-safe `|` composition for padding, transforms, and filters. Padding intermediate types cap shorthands at four values, while named factories remain available for other shorthands. by @devhxj

#### 体验优化

- 更新 Vuetify、TDesign Vue Next 与 Element Plus 绑定库至上游最新稳定版本 `4.2.1`、`1.20.7` 和 `2.14.5`，同步刷新生成契约、浏览器 ESM/CSS 资源、manifest 哈希与版本漂移门禁。by @devhxj

Improvements

- Update the Vuetify, TDesign Vue Next, and Element Plus bindings to upstream stable versions `4.2.1`, `1.20.7`, and `2.14.5`, including generated contracts, browser ESM/CSS resources, manifest hashes, and version-drift gates. by @devhxj

### Jazor 0.40.0

> 按维护者指定发布 `0.40.0`，从 `0.35.0` 跳过 `0.36`–`0.39`；这些版本未发布。
> Release `0.40.0` as requested by the maintainer, skipping the unpublished `0.36`–`0.39` versions after `0.35.0`.

中文 | English

#### 其他变更

- WebIDL inventory 更新至 WebRef IDL `3.83.1`、CSS `8.7.4`、Events `1.25.1` 和 XRef `1.2.16`，重新生成 332 个绑定文件；规范正文抓取失败时仅跳过对应文档增强，不影响绑定生成。by @devhxj
- **破坏性变更：** ECMAScript 绑定库统一移除浏览器类型和 ECMAScript 桥接类型的 `Jazor` 前缀，改用标准名称或 `Ref` 后缀：`JazorFile` → `FileRef`、`JazorDocument` → `DocumentRef`、`JazorWindow` → `WindowRef`、`JazorHistory` → `HistoryRef`、`JazorEvent` → `EventRef`、`JazorLocation` → `LocationRef`、`JazorPropertyKey` → `PropertyKeyRef`、`JazorPropertyDescriptor` → `PropertyDescriptorRef`。生成的 JavaScript/WebIDL 名称保持不变；请在源码中完成对应迁移。by @devhxj
- 建立 1.0 公共 API 冻结审查基线，明确包名、命名空间、`AddJazor*` / `UseJazor*` 扩展面、ASP.NET Core 配置模型和 SSR 数据模型；最终冻结仍以发布候选 ref 的全部质量门禁、SPA/SSR 消费者门禁和 API 兼容性证据为准。by @devhxj
- 更新 Vue runtime 至 `3.5.42`、Vue Router 至 `5.3.1`，Pinia 保持最新 `4.0.3`；同步刷新对应 ESM 资源、manifest 哈希和依赖闭包。Vue Router 4 → 5 属于破坏性升级，请按新版 API 迁移。by @devhxj
- Emit 测试按快速契约与 `emit-consumer` 消费者矩阵分层，减少日常门禁等待并保留发布前的完整包消费者验收。by @devhxj
- 增加 1.0 公共 API 基线清单，集中记录宿主扩展、配置模型、SSR 协议和 Jazor.Admin 壳契约。by @devhxj

Chores

- Update the WebIDL inventory to WebRef IDL `3.83.1`, CSS `8.7.4`, Events `1.25.1`, and XRef `1.2.16`, and regenerate 332 binding files. A specification prose fetch failure skips only that document's enrichment without blocking binding generation. by @devhxj
- **Breaking:** Remove the `Jazor` prefix from ECMAScript browser and bridge authoring types. Use the standard name or `Ref` suffix: `JazorFile` → `FileRef`, `JazorDocument` → `DocumentRef`, `JazorWindow` → `WindowRef`, `JazorHistory` → `HistoryRef`, `JazorEvent` → `EventRef`, `JazorLocation` → `LocationRef`, `JazorPropertyKey` → `PropertyKeyRef`, and `JazorPropertyDescriptor` → `PropertyDescriptorRef`. Generated JavaScript/WebIDL names are unchanged; migrate source references accordingly. by @devhxj
- Establish the 1.0 public API freeze baseline for package names, namespaces, `AddJazor*` / `UseJazor*` extensions, ASP.NET Core options, and SSR data models. The final freeze still requires API compatibility evidence plus all quality, SPA, and SSR consumer gates on the release-candidate ref. by @devhxj
- Update the Vue runtime to `3.5.42` and Vue Router to `5.3.1`; Pinia remains current at `4.0.3`. Refresh the ESM assets, manifest hashes, and dependency closure. Vue Router 4 → 5 is a breaking upgrade; migrate callers to the new API. by @devhxj
- Split Emit verification into a fast contract lane and an explicit `emit-consumer` matrix, shortening routine feedback while retaining complete package-consumer validation before release. by @devhxj
- Add a readable 1.0 public API baseline covering host extensions, options, SSR protocols, and the Jazor.Admin shell contract. by @devhxj

## 2026-09-10

### Jazor 0.35.0

> 编译器新增带标签 `break/continue` 支持，JazorAdmin Starter 完成一轮界面细节与响应式体验完善，并将开发基线更新至 .NET 11 RC1。所有 Jazor/ECMAScript 包继续使用同一版本。

中文 | English

#### 新增功能

- 编译器现在保留 C# 带标签 `break/continue` 的目标名称，并在嵌套循环中生成对应的 JavaScript 跳转；模式匹配 `switch` 跨 IIFE 的标签跳转仍会给出明确诊断。by @devhxj

#### 体验优化

- JazorAdmin 登录与解锁表单补齐浏览器自动填充、验证码输入提示和可访问性语义；Dashboard 增加图表加载态、空数据态、响应式网格与更清晰的 TDesign 视觉层次。by @devhxj

#### 其他变更

- 开发与构建基线更新至 .NET SDK `11.0.100-rc.1.26425.128`、Roslyn `5.11.0-1.26425.128` 及对应 ASP.NET Core/EF Core RC1 依赖；Razor Source Generator 探针同步支持 RC SDK。by @devhxj

New Features

- The compiler now preserves authored labels on C# `break` and `continue`, emitting the matching JavaScript targets for nested loops; labeled jumps that cross the pattern-switch IIFE boundary still report an explicit diagnostic. by @devhxj

Improvements

- Improve JazorAdmin login and unlock forms with browser autofill metadata, clearer captcha input guidance, and accessibility semantics. Refresh the Dashboard with loading and empty chart states, responsive grids, and clearer TDesign visual hierarchy. by @devhxj

Chores

- Update the development and build baseline to .NET SDK `11.0.100-rc.1.26425.128`, Roslyn `5.11.0-1.26425.128`, and matching ASP.NET Core/EF Core RC1 dependencies; update the Razor Source Generator probe for RC SDKs. by @devhxj

## 2026-09-09

### Jazor 0.34.1

> Jazor.Admin 完成公共 Razor 模板文件化并收紧导航渲染一致性。本版本按 PATCH 通道发布，所有 Jazor/ECMAScript 包继续使用同一版本。

中文 | English

#### 体验优化

- `Jazor.Admin` 公共组件现在均提供 `.razor` 模板与配对的 `.razor.cs` 代码后置；现有参数、插槽和生成产物契约保持不变，便于继续使用 Razor authoring。by @devhxj
- 侧栏在一次渲染中复用规范化导航快照，显示判断与实际条目保持一致。by @devhxj

#### 其他变更

- 补充路由目录 fallback、显式 catch-all、导航目标优先级和组件模板边界的回归验证。by @devhxj

Improvements

- `Jazor.Admin` public components now all provide a `.razor` template paired with `.razor.cs` code-behind. Existing parameters, slots, and generated artifact contracts remain unchanged, making Razor authoring easier to maintain. by @devhxj
- Sidebar rendering reuses one normalized navigation snapshot per render, so visibility checks and displayed items stay aligned. by @devhxj

Chores

- Add regression coverage for route-catalog fallbacks, explicit catch-all routes, navigation-target precedence, and component-template boundaries. by @devhxj
- Release-note generation now appends the version compare link to curated GitHub Release text. by @devhxj

## 2026-09-09

### Jazor 0.34.0

> Jazor.Admin 公共组件完成破坏性命名迁移。所有 Jazor/ECMAScript 包继续使用同一版本。

中文 | English

#### 破坏性变更

- `AdminLayout` → `JLayout`
- `ApplicationFrame` → `JFrame`
- `HeaderBar` → `JHeader`
- `SidebarMenu` → `JSidebar`
- `PageContainer` → `JPage`
- `AdminBreadcrumb` → `JBreadcrumb`
- `PageAction` → `JAction`
- `AdminComponentBase` → `JComponentBase`
- `AdminContentComponentBase` → `JContentComponentBase`

模型类型（例如 `AdminLayoutMode`、`AdminPageAction`、`AdminBreadcrumbItem`）保持原名。调用方需要同步更新 Razor 标签、C# 类型引用、容器替换声明和自定义组件基类。

#### Breaking Changes

- Rename the public components and base classes to short `J`-prefixed names: `JLayout`, `JFrame`, `JHeader`, `JSidebar`, `JPage`, `JBreadcrumb`, `JAction`, `JComponentBase`, and `JContentComponentBase`.
- Keep model contracts such as `AdminLayoutMode`, `AdminPageAction`, and `AdminBreadcrumbItem` unchanged. Update Razor tags, C# references, container injection declarations, and custom component base classes when migrating.

## 2026-09-09

### Jazor 0.33.0

> JazorAdmin 管理壳与 Starter 示例体验完成一轮可用性收口。本版本新增管理壳无障碍公共参数，按 `MINOR` 通道发布，所有 Jazor/ECMAScript 包继续使用同一版本。

中文 | English

#### 新增功能

- 管理壳导航支持可本地化的导航名称、分支展开/收起标签，并为当前导航与面包屑输出明确的当前页语义。by @devhxj

#### 体验优化

- JazorAdmin Starter 概览使用双系列折线面积图展示访问趋势，列表与卡片搜索状态互不影响，表格列标题随界面语言切换。by @devhxj
- 管理首页刷新按钮现在显示加载状态并重新请求平台概览，旧请求不会覆盖较新的刷新结果。by @devhxj
- Starter 页面分别显示刷新、导出、表单、卡片、登录和注册反馈，避免一个操作的成功提示出现在另一个页面。by @devhxj

#### 问题修复

- 修复空路由目录解析时访问不存在的首个路由导致的越界异常。by @devhxj
- 修复管理壳水平导航遗漏无障碍标签和展开/收起文案的问题，并补充键盘焦点样式。by @devhxj

New Features

- Admin-shell navigation now supports localized landmark and branch expand/collapse labels, and marks the current navigation and breadcrumb page explicitly. by @devhxj

Improvements

- Replace the Starter overview trend with a two-series line-area chart, isolate list and card search state, and localize table column titles with the interface language. by @devhxj
- Make the administration refresh action show loading state and fetch the platform overview again without allowing stale requests to overwrite newer results. by @devhxj
- Give Starter refresh, export, form, card, login, and registration actions separate feedback state so messages stay with the operation that produced them. by @devhxj

Bug Fixes

- Prevent empty route catalogs from indexing a missing first route during resolution. by @devhxj
- Add accessibility labels and localized expand/collapse text to horizontal shell navigation, with visible keyboard focus styles. by @devhxj
## 2026-09-08

### Jazor 0.32.0

> RazorVue P1/P2 协议与作者边界完成收口。本版本在 `0.x` 阶段按 `MINOR` 通道发布，所有 Jazor/ECMAScript 包继续使用同一版本。

#### 新增与改进

- SSR 首屏与浏览器 hydration 现在共享带版本的状态 envelope，支持 typed authentication snapshot、浏览器 history 子集和有限的组件构造函数服务注入；重复 hydration、无效 provider、导入或挂载失败都会显式失败。
- RazorVue 作者指南、诊断矩阵和 Golden Path 补齐，真实 Razor SG/浏览器验证覆盖认证、导航、生命周期、slot、`@key`、服务注入和发布交付路径。
- Element Plus、TDesign 和 Vuetify 绑定加入统一 contract 门禁与上游文档来源校验，发布资源闭包和参考应用验证路径同步完善。

#### 边界与修复

- 明确拒绝 `IJSRuntime`、完整 Blazor 内置 UI 组件、`StreamRendering`、复杂 localization/validation 以及未经协议化的服务器状态，统一返回可定位诊断并避免生成部分产物。
- SSR provider key 现在拒绝空白、重复和认证保留键冲突；hydration 首次异步导入前锁定 mount，避免并发入口造成状态覆盖。
- Emit 产物提交事务的目录重命名加入有限重试，吸收 Windows 上杀毒/索引器对刚写入文件的瞬时句柄占用，修复并行构建时偶发的 `MSB3075`（exit code 5）失败；永久失败仍按原样传播。

## 2026-09-07

### RazorVue SSR hydration boundary hardening

#### 修复

- SSR hydration 在首次异步组件导入前锁定 mount，重复入口会立即失败；无效状态、组件导入错误和挂载错误不会被标记为成功 hydration。`jazor-ssr-state` 同时拒绝空白 provider key、重复 key 和认证保留 key 冲突。

## 2026-09-06

### RazorVue SSR hydration boundary hardening

#### 修复

- SSR hydration 在首次异步组件导入前锁定 mount，重复入口会立即失败；无效状态、组件导入错误和挂载错误不会被标记为成功 hydration。`jazor-ssr-state` 同时拒绝空白 provider key、重复 key 和认证保留 key 冲突。

### RazorVue P2 protocol hardening

#### 修复

- SSR `jazor-ssr-state` envelope 现在拒绝重复 provider key；服务端生成和浏览器 hydration 入口使用同一唯一性约束，避免 provider 所有权被静默覆盖。

### RazorVue P1 protocol foundation

#### 改进

- P1 认证与浏览器 history 协议现在提供显式 typed browser provider：`JazorAuthenticationEnvelope` 固定 `jazor-auth-state` v1 endpoint 结果，登录、刷新、过期、403、登出、失败保持和请求竞态均有回归证据；`popstate`/`hashchange` 在取消时恢复已接受 URL，并处理 supersede 与 dispose。该能力不实现 `AuthenticationStateProvider`、`AuthorizeView`、server circuit 或完整 Blazor history parity。
- SSR 首屏与浏览器 hydration 现在共享带 `schema`/`version` 的 `jazor-ssr-state` 状态 envelope，props 和 typed providers 由同一份载荷交接；未知版本、缺失字段和无效 provider 会显式失败，不会静默回退到旧状态或空 HTML。
- 新增 RazorVue P1 执行计划，明确认证状态、有限构造函数 activation 和浏览器 history 的协议边界、消费者证据与剩余 Guidance/Reject 形状。
- 增加 typed `JazorAuthenticationState` 快照；SSR host 可把当前 principal 以协议保留键 `jazor:auth-state` 交给同一份 hydration state envelope。
- RazorVue 现在支持单一显式组件构造函数接收普通引用类型 browser service；参数按既有 `jazor:service:<type>` provider key 通过 Vue `inject()` 解析，并已用 direct 与 base-derived 官方 Razor SG/Deno consumer 验证。primary constructor、构造函数重载、`this(...)`、`base(args)`、值类型和 `ref/out/in/params` 仍明确拒绝。

### RazorVue P0 authoring and verification improvements

#### 新增

- 新增 Golden Path 指南和诊断矩阵，开发者可以从 `RazorVue.Authoring` 样本复制 typed CRUD 页面，并按稳定诊断 ID 查找最小替代写法。
- 新增统一组件绑定 contract 门禁和构建性能基线入口，发版前可一次校验 Element Plus、Vuetify、TDesign 的快照/文档/manifest 版本与 clean、增量、HMR、Release 测量协议。

### Jazor 0.31.2

> 绑定组件的 IDE 文档注释继续对齐上游原文。本版本按 `PATCH` 通道发布，所有 Jazor/ECMAScript 包继续使用同一版本。

#### 改进

- VuIcons 生成器现在强制读取上游 `web-types.json`，静态 icon 组件与公共 props 的 XML 注释保留 `vu-icons` 原始说明，并在 remarks 中保留按需加载约束。
- VueDataUi README 明确记录 npm 包缺少结构化 `web-types.json` 的限制和可追溯的上游 README、llms 与 TypeScript 声明来源。

### Jazor 0.31.1

> 三套 Vue 组件绑定补齐上游文档注释。本版本按 `PATCH` 通道发布，所有 Jazor/ECMAScript 包继续使用同一版本。

#### 改进

- Element Plus、TDesign 和 Vuetify 绑定在 IDE 中提供对应上游组件库的组件、prop、事件和 slot 原始说明。
- TDesign 生成链保存锁定版本的中英文 web-types 描述，Vuetify 生成链为缺失注释的参数补入官方说明。
- 三个绑定包 README 补充注释来源、C# 属性到 Vue 名称映射及查阅方式。

## 2026-09-04

### Jazor 0.31.0

> JazorAdmin 的 OpenIddict 应用管理流程完成 typed TDesign authoring 收口。本版本在 `0.x` 阶段按 `MINOR` 通道发布，所有 Jazor/ECMAScript 包继续使用同一版本。

#### 新增与改进

- OpenIddict 应用管理现在使用 typed `TForm<AppDraft>`、`TFormRules<AppDraft>`、字段 `@bind-Value` 以及 typed 提交/重置回调；应用预设、协议权限、授权类型、回调地址和 Scope 输入统一由一个强类型 draft 承载。
- 应用回调地址文本域直接绑定 TDesign `TTextareaValue` native union，并在请求边界显式选择字符串分支；提交失败保留用户草稿，重置恢复当前应用或所选新建预设。
- JazorAdmin Release browser smoke 新增应用表单的失败保留、重置、textarea 保存和生成模块契约验证，OpenIddict 应用与 Scope 页面形成一致的 authoring 体验。

## 2026-09-03

### Jazor 0.30.0

> JazorAdmin 的高频运营页面继续收束到 typed TDesign authoring；Jazor Wiki 现在在首屏清楚说明产品定义、价值与适用边界。本版本在 `0.x` 阶段按 `MINOR` 通道发布，所有 Jazor/ECMAScript 包继续使用同一版本。

#### 新增与改进

- JazorAdmin 的组织、角色、审计、排班与系统配置页面现在使用 typed TDesign 组件完成查询、筛选、编辑、校验与状态更新；配置文本域直接绑定 native union，失败提交保留草稿，参考应用 smoke 同步覆盖这些真实操作路径。
- OpenIddict Scope 管理页面现在使用 typed `TForm<ScopeDraft>`、字段绑定、规则、提交与重置回调；描述文本域保留 `TTextareaValue` 的显式分支，Scope 更新与失败边界继续由既有 API DTO 承担。
- Wiki 首页新增“Jazor 是什么、它解决什么、适用边界”三项导览，并直接复用 `docs/README.md` 的章节摘要；产品叙事、正文与导航因此保持同一份事实来源。
- 路线图收束为当前可依赖的能力、下一阶段投入与写入状态的验收门槛，历史实施过程继续由 Git 历史承载。

#### 修复

- Wiki 现在消费生成的浏览器 import map，发布后的模块解析不再依赖模板中的重复映射。
- ECMAScript 资源 hash 在不同 checkout 的行尾规则下保持稳定，避免相同资源因工作区格式差异产生无效变更。

### Jazor 0.29.0

> JazorAdmin 现在完整提供 TDesign Starter 的 22 个功能页面，并通过真实浏览器 smoke 验收。本版本在 `0.x` 阶段按 `MINOR` 通道发布，所有 Jazor/ECMAScript 包继续使用同一版本。

#### 新增与改进

- JazorAdmin 新增 Dashboard、List、Form、Detail、Result、User 和 Login 七组 Starter 页面，共 22 个可访问路由；页面直接使用 typed Jazor TDesign 组件，不再落到空白占位页。
- Starter 页面补齐多选、搜索、分页、删除确认、分步表单校验、通知筛选、审核状态变更、上传、图表和真实结果页资源等交互。
- Release browser smoke 现在逐一访问 22 个 Starter 路由，并验证关键表格、表单、对话框、图表和状态交互。

#### 修复

- 结构化 record 的自动属性初始化现在会保留在 RazorVue 状态对象中，避免默认字段缺失导致浏览器运行时读取 `undefined`。

### Jazor 0.28.1

> JazorAdmin 账户页的 typed form authoring 与浏览器验收补强。本版本仅包含示例体验、文档和验证改进，按 `PATCH` 通道发布，所有 Jazor/ECMAScript 包继续使用同一版本。

#### 改进

- JazorAdmin 账户管理页的创建账户和重置密码流程现在使用 typed `TForm<T>`、`TFormRules<T>`、字段 `@bind-Value` 以及 typed submit/reset 回调，保留现有 API request DTO 边界。
- 账户页 Release browser smoke 新增表单重置、提交后列表更新和密码重置清空的交互验收，便于示例消费者复现真实 authoring 行为。

### Jazor 0.28.0

> RazorVue 作者体验与 typed UI 交付继续收口。本版本在 `0.x` 阶段按 `MINOR` 通道发布，所有
> Jazor/ECMAScript 包继续使用同一版本。

#### 新增与改进

- 新增 RazorVue 快速开始和下一步开发计划，围绕 typed TDesign CRUD 页面、表单校验、应用自有
  route host、作者诊断和可复现验证入口给出完整起步路径。
- JazorAdmin 管理页改为直接使用 typed TDesign 组件，覆盖表单、输入、开关、单选、表格和对话框；
  sample-local 控件桥接已移除，现有页面无需维护额外的控件转发层。
- RazorVue authoring sample 现在覆盖 typed `TForm` 规则、校验回调、重置回调和异步提交，以及
  PathBase 下的 `ReplaceHistoryEntry`、`HistoryEntryState` 和 `LocationChanged` 订阅/释放。
- 对已由 compiler whitelist 完整声明的外部事件 accessor，analyzer 不再误报为不支持的运行时成员。
- 官方 Razor Source Generator 生成的模块新增最终 AST 完整性回归，避免生成模块出现未绑定标识符或
  不完整的 Vue artifact。

## 2026-09-02

### Jazor 0.27.0

> RazorVue framework 与 SSR 宿主的有界支持面完成一轮能力收口。本版本在 `0.x` 阶段按
> `MINOR` 通道发布，所有 Jazor/ECMAScript 包继续使用同一版本。

#### 新增与改进

- TDesign typed component authoring 已完成自然 Razor 的完整交付证明：泛型/非泛型组件、typed
  slots、`@bind`、union、required 参数和 attribute splat 可直接使用，不需要应用侧 bridge、cast
  或手写 `BuildRenderTree`。
- 独立 Release NuGet consumer 会物化 TDesign/Vue 资源并在真实 Edge 浏览器中完成表单输入和按钮
  交互；`ECMAScript.TDesign` 的作者指南与零摩擦路线图已同步这一 `Support` 边界。
- `NavigationManager.RegisterLocationChangingHandler(...)` 的同源内部 `NavigateTo` 子集已完成
  reference、official Razor SG、Deno、真实 HTTP-origin browser 和 isolated Release package consumer
  证明；`PreventNavigation`、异步 supersede/cancellation、query/hash、history state 与 registration
  dispose 可直接使用。`popstate`/`hashchange` cancellation、SSR/prerender route identity 和
  Microsoft Router/RouteView 等内置 UI 仍不在声明内。
- SSR 宿主现在可以通过 `JazorSsrRequest.Providers` 显式传递 browser service 的字符串 key 和
  JSON value；同一组 application providers 会在 Deno server render 与浏览器 hydration 中注册，
  因而普通 `[Inject]` 属性可在 SSR 首屏和水合后的组件中保持可用。constructor injection 和
  未证明的 server-only service 仍不在范围内。
- RazorVue 的已声明高频 framework 子集现已完成四层证据收口：ParameterView sparse/default/slot/queue、
  writable `[Inject]` provider、typed/named cascading、内部 route/navigation history，以及复杂 lifecycle
  的浏览器与首屏 SSR hydration 路径均按 Compatibility Adapter 提供；完整 SSR/prerender identity、
  深层 reference parity、SSR 更新/异常和 hydration side-effect parity 仍明确排除。

## 2026-08-31

### Jazor 0.26.3

> 修复已发布资源包的依赖闭包与 NuGet 打包元数据处理。本版本按 `PATCH` 通道发布，所有
> Jazor/ECMAScript 包继续使用同一版本。

#### 修复

- `ECMAScript.ElementPlus` 现在声明 `ECMAScript.VueRoute` 依赖，公开的
  `RouteLocationRaw` 参数在独立 NuGet 消费方中可以正常还原，Vue Router 的资源 locator 也会
  沿依赖闭包传递。
- NuGet 描述中的分号不再被 `NuspecProperties` 误解析为属性分隔符，包含该字符的包简介可以
  稳定打包。
- NuGet dry-run 入口覆盖全部已发布包，且发布 artifact 的版本只从核心 `Jazor` 包解析，避免
  发布前漏检包或误把 `Jazor.Admin` / `Jazor.Vue` 名称当作版本。

### Jazor 0.26.0

> 类库 JavaScript 资源一次性固定为两种 carrier，并统一引用传递与最终宿主物化。本版本在
> `0.x` 阶段按 `MINOR` 通道发布，不提供旧 provider/catalog 的兼容读取或中间过渡格式。

#### 破坏性变更

- **类库 carrier 固定为两种**：已有 JavaScript 资源的类库使用包内
  `manifest.json + dist/**`；由 Jazor 编译 C# 的纯 Jazor 类库只生成程序集内的
  `Jazor.Generated.ModuleCatalog`。`ECMAScriptCode` 只是后者的语义称呼，不是第三种类型。
- **旧读取入口全部退休**：`RuntimeProviderCatalog`、`ArtifactCatalog`、独立 source-map catalog
  和目录 fallback 不再由 Emit 读取。`src/ECMAScript` 改为标准 JS resource library，CLR
  `System/**` 模块由其 manifest/dist 交付。
- **工具资格不传递**：编写 Jazor 模块或 RazorVue 组件的项目必须直接引用相应工具包；只消费
  上游类库的中间项目不会获得 analyzer、generator 或 Emit。只有最终 `Exe`/`WinExe` 宿主在
  Build 后调用一次 Emit。
- **NuGet tooling 资产隔离**：`build/` 只在直接引用时注册 Jazor/RazorVue analyzer 和 Emit；
  `buildTransitive/` 仅传播 JS resource manifest locator。analyzer 依赖移至
  `tools/net11.0/analyzers/`，不再以自动 `analyzers/dotnet/cs` 资产间接激活。

#### 新增与改进

- **统一依赖图**：ModuleCatalog 模块和 resource manifest entry 使用显式 module/package
  依赖、稳定 identity、路径、hash、source map 与所属资源校验；缺失依赖、错误 hash 和路径冲突
  在写出前确定性失败。
- **直接原子物化**：Emit 从最终宿主的程序集闭包读取 ModuleCatalog，并从传递的 manifest
  locator 读取 JS resource，解析选中闭包后直接原子替换 `JazorDir`。Debug、Release、SSR 和
  HMR 只是同一闭包的输出投影，不构成新的类库 carrier。
- **引用链一致性**：ProjectReference 与 NuGet 的 A -> B -> Console 链使用相同的资源发现、
  去重和物化规则；中间类库不重编译上游 catalog，也不产生输出目录。

#### 迁移

- 从 `0.25.0` 或更早版本升级时，必须 lockstep 升级全部 Jazor/ECMAScript 包并重新构建类库与
  最终宿主。依赖旧 provider、artifact 或并列 source-map catalog 的自定义集成必须改为上述
  两种 carrier；本版本没有兼容 reader 或格式转换器。

## 2026-08-28

### Jazor 0.25.0

> 类库 artifact/resource 依赖与 CLR runtime provider 统一为一张可验证的 artifact graph。本版本在 `0.x` 阶段按 `MINOR` 通道发布，并明确切换到新的 provider 载体，不提供旧 catalog 的兼容读取。

#### 破坏性变更

- **CLR provider 载体切换**：`Jazor.Emit` 现在只读取标准 `Jazor.Artifacts.RuntimeProviderCatalog`。旧 `ECMAScript.Catalog` 不再读取或 fallback；从 `0.24.0` 或更早版本升级时，必须 lockstep 升级所有 Jazor 包并重新构建类库 provider/catalog。
- **工具引用边界收紧**：定义 ECMAScript 模块或 RazorVue 组件的类库必须直接引用对应工具包；只消费上游类库的中间项目不因传递 catalog 增加 `Jazor`/`Jazor.Vue`。封装包对工具依赖使用 `exclude="Build,Analyzers"`，最终宿主仍需直接引用并配置 Emit。

#### 新增与改进

- **统一 provider 读取**：inline content 与 embedded resource 经过同一 schema、路径、哈希、source map、asset、import-map 和依赖校验，归一化为相同的模块记录。
- **按真实入口裁剪闭包**：CLR/runtime provider 只有在应用生成模块实际导入时才激活，并沿声明的依赖闭包传播；未使用的 provider 模块不会污染最终输出。
- **统一类库资源传播**：生成模块、CLR runtime、组件 ESM/CSS、许可证和 source map 通过声明的 artifact graph 到达最终宿主；冲突路径、缺失依赖和不一致元数据会在 Emit 阶段确定性失败。

### Jazor 0.24.0

> Blazor CLR 模块生成与归属边界收敛，并交付扩展 DOM 事件参数的最小垂直切片。本版本按 `MINOR` 通道发布；尚未完成真实浏览器、reference oracle 与独立 package consumer 证据的能力继续标记为 `InProof`。

#### 新增

- **统一 Blazor CLR 模块管线**：受支持的 Blazor framework 类型先由 `Jazor.CLR.Generator` 从真实 reference symbol 生成初始 module/doc，再由 `Jazor.CLR` 持有 mapping、carrier 与 runtime helper；`Jazor.Compiler` 的静态 whitelist 与既有 `ECMAScript.Catalog` 继续由各自 owner 生成/物化。
- **扩展 DOM 事件参数切片**：Pointer、Wheel、Drag/DataTransfer、Clipboard、Touch、Error 和 Progress 的原生事件只读 getter 已接入 `Jazor.CLR`，TouchList 在属性访问时惰性转换为数组 carrier；未批准的构造器、setter、合成 payload、文件/items 和 TouchList 非 getter 操作继续明确拒绝。
- **发布包边界验证**：核心 `Jazor` consumer 不携带 `ECMAScript.Blazor` 或 ASP.NET Core framework；`Jazor + Jazor.Vue` consumer 保留 Razor/Vue authoring payload，并由独立 Release package consumer 回归验证。

#### 边界与迁移

- `ECMAScript.Blazor` 现在只提供标准 ECMAScript 模拟/投影扩展，不再贡献 `[Jazor]` mapping、CLR whitelist 或 runtime module；Blazor CLR mapping 由 `Jazor.CLR` 唯一持有。需要 Blazor 类型支持的应用无需复制 mapping 源码或注册 provider。
- RazorVue 仍保留 `ComponentBase`、`EventCallback`、`RenderTreeBuilder` 和 current-component 等产品 hook，但这些 hook 的获准 CLR surface 也必须经过模块生成器并在 `Jazor.CLR` 声明；组件入口仍要求 `ComponentBase + IVueComponent + ECMAScript` 导入描述。
- S5 认证状态/provider 不实现且不进入本版本；`IJSRuntime` 家族继续是 Reject。浏览器 API 应使用强类型 ECMAScript/WebIDL binding，内置 Blazor UI、表单、文件和认证 UI 不因本次 CLR 切片而获得支持。

## 2026-08-26

### Jazor 0.23.0

> ECMAScript 外部绑定元数据收敛为统一协议。本版本删除旧组件 Attribute 公共 API，按 `MINOR` 通道发布。

#### 新增

- **统一 ECMAScript binding 协议**：`ECMAScriptAttribute` 现在通过 `Transform.Allow`、`Transform.Import` 和 `Transform.Component` 区分环境宿主、普通外部 ESM binding 与组件 binding，并支持组件 default/named export。
- **保留外部 ESM specifier**：bare、相对、root-relative 与 URL specifier 原样进入模块 import，不补 `.mjs` 或改写 `.js`；Windows 盘符和 UNC 磁盘路径会明确失败。

#### 破坏性变更

- 删除 `LibraryComponentAttribute` 与 `VueLibraryComponentAttribute`，不保留 obsolete 兼容层。组件代理应从 `[VueLibraryComponent("package", "Export")]` 迁移到 `[ECMAScript("package", Transform.Component, "Export")]`；省略第三个参数表示 default export。

#### 边界

- RazorVue 组件仍必须同时满足 `ComponentBase + IVueComponent`，统一 Attribute 不能绕过组件身份约束。Blazor JS interop 继续保持现有 Reject 边界，不属于本协议。

## 2026-08-25

### Jazor 0.22.0

> RazorVue 组件入口约束统一，并交付首批 Blazor CLR 映射能力。本版本按 `MINOR` 通道发布；未完成真实浏览器 profile 证据的切片仍按路线图保持 `InProof`，不扩大为完整 Blazor UI 兼容。

#### 新增

- **统一 RazorVue 组件契约**：组件必须继承 `ComponentBase` 或其派生类，实现 `IVueComponent` 或其派生接口，并声明 `[ECMAScriptModule]` 或 `[VueLibraryComponent]` 导入描述。Vuetify、TDesign、Element Plus、VueDataUi、VuIcons 和 VueRoute 的生成/绑定组件沿用该契约。
- **Blazor CLR 映射首批切片**：`Jazor.Vue` 携带 `ECMAScript.Blazor` 映射，支持 DOM 事件参数的强类型只读投影、`ChangeEventArgs.Value` 的事件时刻捕获，以及 `ElementReference.FocusAsync` 的受控 DOM 焦点操作。

#### 边界与兼容性

- **内置 Blazor UI 组件不在产品契约内**：`Router`、`RouteView`、`NavLink`、`DynamicComponent`、`ErrorBoundary`、`EditForm`、`Input*`、`AuthorizeView` 等标签现在稳定报告 `JAZORVGA021`。请使用自定义 `ComponentBase + IVueComponent` 组件或现有的 TDesign/Vuetify/Element Plus 组件库。
- `ECMAScript.Blazor` 仍只随 `Jazor.Vue` 交付；核心 `Jazor` 包保持框架无关。事件参数构造、setter、runtime identity、`InputFile`/`IBrowserFile` 以及完整内置表单/认证 UI 仍不支持。

### Jazor 0.21.0

> CLR 运行时语义加固与泛型集合能力补齐。本版本包含新的 `Queue<T>` / `Stack<T>` 支持面，按 `MINOR` 通道发布。

#### 新增

- **`Queue<T>` 与 `Stack<T>` 核心操作**：新增构造、`Count`、入队/入栈、出队/出栈、`Peek`、`TryPeek`、`TryDequeue`、`TryPop`、`Contains`、`Clear` 与 `ToArray` 的受支持运行时映射。

#### 修复与一致性改进

- **数值语义**：修正 `long` / `ulong` 十进制解析、`IsPositive(0)`、窄整型最小值 `Abs` 溢出、负数奇次根、`ExpM1` / `Log*P1` 精度、`IsPow2` 边界判断，以及 decimal 超范围指数输入。
- **集合与数组**：修正只读数组视图对全部原型突变方法的拦截；`Array.Clear(array)` 现在清除元素但保持数组长度；集合比较器、哈希、批量操作及 `Queue<T>` / `Stack<T>` 的载体行为保持一致。
- **字符串与日期时间**：无分隔符 `Split` 保留 .NET 的连续空白空条目；`DateTime` carrier 的时区转换与 `GetTicks(Date)` 保持一致。

#### 兼容性

- 未引入包名、程序集边界或现有公共 API 的破坏性变更；既有代码可直接升级，新增集合成员按需使用即可。

## 2026-08-24

### Jazor 0.20.0

- **Breaking package boundary:** `Jazor` is now framework-neutral and can be used for ordinary C# -> ECMAScript libraries without Vue payloads. Vue authoring, Razor-to-Vue integration, Vue bindings, and local Vue browser runtime assets are delivered by the explicit `Jazor.Vue` package; Vue ecosystem packages now depend on the same-version `Jazor.Vue` package.
- `ECMAScript.Blazor` is introduced as the first-party Blazor framework-to-browser mapping contribution. Its initial Mouse/Keyboard/Focus event getter declarations ship as a `Jazor.Vue` payload; the `Jazor` package does not install that assembly or add a Blazor framework reference. Runtime modules/helpers remain owned by `Jazor.CLR`.
- RazorVue browser navigation now supports `NavigationManager.RegisterLocationChangingHandler(...)`. Handlers receive `LocationChangingContext`, can call `PreventNavigation()`, and observe cancellation when a later navigation supersedes an in-flight handler. The browser runtime now provides the required `ValueTask`, `CancellationToken`, `CancellationTokenSource`, and `CancellationTokenRegistration` slice.
- **Breaking:** ECMAScript property-key and property-descriptor authoring types are now named `JazorPropertyKey` and `JazorPropertyDescriptor`. Update source references from `JPropertyKey` and `JSPropertyDescriptor`; generated JavaScript property-key and descriptor behavior is unchanged.
- Browser lowering now rejects exception families without a stable supported JavaScript identity, including `InvalidOperationException` and `DivideByZeroException`. Use the supported `System.Exception` surface where a general browser error is intended.

## 2026-08-21

### Jazor 0.19.0

- RazorVue browser navigation now supports `NavigationManager.OnNotFound` subscriptions and `NavigationManager.NotFound()` dispatch, including a browser-side `NotFoundEventArgs.Path` payload for component callbacks.
- `NavigationManager.ToAbsoluteUri(...)` now returns a URL-backed `System.Uri` value. RazorVue components can use the supported absolute URI, path, query, fragment, host, authority, scheme, port, and path-and-query members without losing the resolved browser URL.
- Packaged Wiki SPA consumers now materialize their documentation catalog before publish, so detached release verification retains the generated documentation routes.

## 2026-08-20

### Jazor 0.18.0

- ECMAScript browser bindings now use `JazorFile` and `JazorWindow` as their C# authoring names for the browser `File` and `Window` interfaces. Generated JavaScript ABI names remain `File` and `Window`; update source references from the retired `Files` and `Window` names.
- The ECMAScript host now exposes `Global.IsUndefined(value)` for strict JavaScript `undefined` checks. It remains distinct from C# null checks, so authors can distinguish an omitted browser value from an explicit `null`.
- RazorVue browser navigation now supports `NavigationManager.Refresh(false)` and reliably appends or replaces query parameters through `NavigationManagerExtensions`.
- RazorVue continues to lower `base.StateHasChanged()` and `base.InvokeAsync(...)` as component lifecycle protocol calls while leaving unrelated framework base members on the normal CLR whitelist path.
- The RazorVue acceptance gate temporarily requires 94% branch coverage while its active integration work continues; the core compiler gate remains at 97%.

- **Breaking:** JazorAdmin retires the 22 upstream TDesign Starter replica/result routes and their branded result assets, and adds an audit trail plus a `JazorAdmin.DemoClient` sample. Migrate bookmarks and demos to the portal, IAM, and platform-operations routes documented by the JazorAdmin reference application; the retained shell, appearance drawer, and dashboard are not replacement route aliases.
- RazorVue member closure now overlays `ParameterView` state: an effective `SetParametersAsync` override participates in component initialization, and parameter auto-property storage is retained even before render code reads it, so missing parameters keep their CLR default or previous value.
- New RazorVue compatibility analyzers `JAZORVCA001`/`JAZORVCA002` report injected `DbContext` and other server-only ASP.NET services in RazorVue browser components at the authored source location instead of failing during artifact generation.
- Jazor now has an official website deployed to GitHub Pages from the repository `docs/` tree: a docs-driven generated route catalog, static full-route export, and a Material 3 (Sober web components) responsive shell with overlay navigation drawers on mobile.

- RazorVue now lowers official Razor Source Generator generic component type-inference helpers and open generic `OpenComponent<T>` calls. Generic type parameters remain erased at runtime, and generated artifacts no longer leak render-builder symbols from nested fragments.
- Reachable `RenderFragment` properties and methods are retained when ordinary component members reference them, preventing generated modules from silently calling an omitted helper.
- Final RazorVue artifact generation validates the final compilation before artifact fan-out, so invalid Vue injection metadata reports one mapped diagnostic without leaving a partial module catalog.
- The C#-to-JavaScript compiler now supports indexed nested initializers such as `Items[0] = { ... }` while preserving the enclosing initializer target and evaluation order.
- Checked-in sample manifests use portable root assembly identity instead of developer-specific absolute assembly paths.

## 2026-08-18

### Jazor 0.16.3

- Compiler and RazorVue acceptance gates now require at least 97% branch coverage, with targeted boundary regressions covering the supported lowering and component-generation paths.

## 2026-08-17

### Jazor 0.16.2

- RazorVue components now replay field/property initialization and parameterless source constructors from base to derived setup order, keep static component members at module lifetime, and route supported source-base lifecycle/dispose dispatch through the established Vue hooks.
- Direct RazorVue render lowering now preserves ordinary `break` and `continue` in verified `for`, `foreach`, `while`, and `do while` content segments. Labeled branches, branches across open RenderTreeBuilder frames, and `goto` remain explicit diagnostic boundaries.
- RazorVue component inheritance now retains required base declarations locally while the most-derived declaration owns a conflicting public ES module export name, avoiding invalid duplicate exports without changing source-level dispatch.

### Jazor 0.16.1

- RazorVue direct lowering now preserves the parent instance context for dynamic slot descriptors, retains explicit loop-item keys when scoped lowering cannot use `renderList`, and imports `createStaticVNode` only when retained module hoists require it.
- Supported C# collection initializers now retain their declared or configured `Add` runtime name, preventing an empty JavaScript member call for current-module and mapped runtime types.

### Jazor 0.16.0

- RazorVue now reports final-compilation failures through stable `JAZORVGA020`-`026` diagnostics. Direct-render, compiler bridge, component binding, member closure, VueInject, and Vue module failures point back to mapped `.razor` or authored C# locations where available, include actionable documentation links, and suppress partial artifact catalogs when a component generation fails.
- Runtime member classes captured by RazorVue components are now safe to use through Vue deep Proxies. Private fields, auto-property backing storage, primary-constructor capture, and field-like event storage use collision-checked internal properties while preserving class, inheritance, and event behavior.
- RazorVue explicitly rejects labeled `break` and `continue` shapes that have no verified lowering contract, including future Roslyn branch representations, instead of silently changing control flow.
- Release validation now publishes an isolated `JazorSSR=true` RazorVue TodoList consumer from the generated NuGet packages, verifies packaged SSR output and PathBase resource resolution, then confirms Edge hydration restores interaction.

## 2026-08-15

### Jazor 0.15.0

- `ECMAScript.Pinia` now ships Pinia 4.0.3 and `ECMAScript.Pinia.Testing` ships `@pinia/testing` 2.0.1. Installing a Pinia root with `app.Use(pinia)` automatically registers its development panel with the Vue Devtools browser extension; production Pinia output omits that Devtools dependency closure. The retired `TestingOptions.WritableComputed` option has been removed because Testing 2 applies its writable-computed behavior internally.
- `ECMAScript.Vue.Devtools` is now an independent NuGet binding for the public `@vue/devtools-api` 8.1.5 plugin-authoring API. It covers typed plugin descriptors and settings, custom inspectors, timelines, component hooks, custom tabs/commands, and Devtools connection callbacks. The package reuses Jazor's local Vue Devtools runtime closure without exposing `@vue/devtools-kit` or altering Pinia 4's automatic Devtools registration.
- `ECMAScript.VueDataUi` now exposes all 71 public `vue-data-ui` 3.23.4 entries as typed RazorVue components. Components keep per-entry ESM imports, and PDF-capable entries use a browser-ready local `jspdf` ESM runtime instead of a bare dependency import.
- `ECMAScript.VuIcons` is a new binding for all 1,821 Vue 3 wrappers in `vu-icons` 1.5.4. Known `Vu*` components materialize only their own SVG module; the typed `VuIcon` dynamic-name bridge intentionally brings the full catalog when runtime selection requires it.
- RazorVue direct render lowering now supports official Razor `@for`, `@while`, and `@do while` alongside `@foreach`. It preserves C# loop-local closure behavior, body/condition evaluation order, and keyed/unkeyed dynamic Fragment metadata. `break` and `continue` remain explicit unsupported control-flow boundaries in this direct-render slice.
- RazorVue generated modules now retain collision-safe aliases for nested static member imports and preserve conditional branch vnode shapes without synthetic wrappers around opaque roots.
- `Jazor.Admin` and the JazorAdmin sample add overview and notification modules, improve scheduling query support, and refresh the administration shell, navigation, account, access-control, organization, settings, and SSO surfaces.

## 2026-08-14

### Jazor 0.14.0

- RazorVue direct render modules now generate Vue child block trees for a single dynamic string child, static-plus-dynamic text, and nested stable elements. These artifacts use Vue `TEXT` patch flags and `createTextVNode` only where the generated Razor C# proves the text surface, reducing ordinary child traversal during updates without changing C# evaluation, formatting, slot, loop, or raw-markup behavior.
- Conditional content, slots, render sequences, dynamic raw markup, and ordinary component children intentionally retain Vue's full `h(...)` children diff until their own stability and closure contracts are proven. Production Vue browser and SSR verification now exercises the new child block and text patch shapes alongside static markup and hydration coverage.
- Proven simple Razor `foreach` loops now lower to Vue `renderList` inside `openBlock(true)` fragments. Explicit `@key` emits `KEYED_FRAGMENT (128)`, unkeyed loops emit `UNKEYED_FRAGMENT (256)`, and the path deliberately retains Vue's original collection protocol instead of converting object/iterable/range sources through `Array.from(source ?? [])`. Production Vue verification confirms keyed DOM identity during reorder and rejects an accidental stable-fragment flag for unkeyed lists.
- RazorVue now classifies component slots instead of marking every slot dynamic. Fixed authored, named, and scoped slots use `withCtx` with `_: 1`; conditional, forwarded, nullable, and non-stable-scope slots use `createSlots({ _: 2 }, descriptors)` with `DYNAMIC_SLOTS (1024)`. Slot components retain a Vue block boundary, branch-specific functions and keys are preserved, and production Vue verification covers stable parent updates plus conditional DOM replacement.
- Roslyn-proven direct `string` value and `bool` checked binds now emit a single DOM event arrow instead of the generic event/value discriminator and rest-forwarding adapter. Complex setters, modifiers, method groups, bind callbacks, and conversion-bearing binders remain on the semantic-preserving general path.
- `OnParametersSet` and `OnParametersSetAsync` now watch a stable shallow projection of declared Vue props rather than recursively traversing the props object graph. Scalar changes and reference replacement trigger the lifecycle; nested mutation of the same reference intentionally does not. Async serialization, stale-generation suppression, rerender behavior, and initial invocation are unchanged.
- ASP.NET Core SSR now uses a bounded persistent DenoHost worker pool with a line-delimited stdin/stdout protocol. The artifact manifest, SSR import map, and packaged runner identify an ESM generation; new generations retire old workers without interrupting in-flight renders. Per-request temporary JSON and process startup are removed, while cancellation discards the leased worker, crashes recover on demand, concurrency stays within `WorkerCount`, and application disposal drains renders before stopping processes.
- RazorVue artifact generation now builds independent component artifacts through a bounded worker pool while preserving stable discovery, output order, diagnostics, module text, and source maps. Larger component sets can therefore use available build concurrency without making HMR or generated output non-deterministic.
- Release artifact materialization now follows the generated application's actual package imports and each package's declared runtime-file closure. Browser output no longer copies unrelated Vue server-renderer or devtools files; SSR explicitly carries its Vue/server-renderer graph. This reduces publish and deployment footprint without claiming a network saving for modules a browser never requested.
- Jazor-owned CLR runtime modules now materialize from the application's reachable runtime-import closure instead of copying an unused full catalog. Applications retain their required runtime behavior while release artifacts avoid unrelated CLR modules.

## 2026-08-13

### Jazor 0.13.0

- Windows SPA release publishing now has a real package-consumer gate. It packages `Jazor`, `Jazor.Vue`, and `ECMAScript.Style` locally, restores an isolated copy of Wiki without source-project references, publishes it with `JazorMode=release`, verifies the `<publish>/jazor/` release layout, and drives Microsoft Edge through a `/docs` PathBase. The tag publishing workflow runs this gate before any NuGet upload.
- Wiki is now a live `ECMAScript.Vue` `H()` and `ECMAScript.Style` consumer. Its H-function authoring page renders a generated `ecs-*` class and the CSS runtime's managed `#ecmascript-style` element; debug and release browser gates assert the generated selector, shorthand CSS, source maps, routing, and production HMR boundary in a real browser.
- Wiki publish and preview commands now explicitly select release output and serve `bundle.js` in production. Its custom HTML shell supplies the generated `style.mjs`, `components/`, and `System/` import-map namespaces under a PathBase, so emitted modules resolve consistently and absent generated assets remain HTTP 404s instead of silently becoming SPA HTML.
- `JazorWebApplication.CreateBuilder()` now ignores empty copied `bin/.../jazor/` directories and selects a ready artifact graph. Debug and `dotnet watch` hosts therefore keep serving the project-root `jazor/` output instead of an empty copied directory.
- Params-array preservation now recognizes `PreserveAttribute`. CSS shorthand calls such as `padding(px(4), px(8))` retain both values and emit `padding:4px 8px;`; generated CSS naming and the public `style.mjs` export ABI remain unchanged.
- Double and single decimal rounding now compares the original IEEE-754 payload instead of a lossy JavaScript decimal multiplication. `Round(2.675, 2)` and equivalent `Math.Round` calls preserve .NET's rounding side, while exact values and midpoint modes retain their original results.

## 2026-08-12

### Jazor 0.12.0

- Generated Jazor artifacts now default to the project-root `jazor/` directory instead of `wwwroot/jazor/`. `debug` continues to emit modules, source maps, and `jazor-manifest.json`; `release` continues to emit the browser bundle, and SSR release builds retain the raw module graph they require.
- `dotnet publish` now copies the generated graph explicitly to `<publish>/jazor/` for both Web SDK and non-Web SDK hosts. `UseJazorHost()` mounts the project or publish `jazor/` directory at the existing browser URL `/jazor/*` before ordinary web-root files, so a stale `wwwroot/jazor/` directory cannot shadow generated assets. There is intentionally no `wwwroot/jazor/` fallback: move checked-in or custom artifacts to the new root, or configure an explicit artifact root.
- Development reload is now configured through `AddJazorReload()` and `UseJazorReload()`. Its defaults observe both `jazor/` and `wwwroot/`, map `jazor/` to `/jazor`, and keep generated artifacts out of MSBuild's normal watch inputs to avoid rebuild loops. Use `dotnet watch run` as the development entry point when Jazor artifacts should rebuild and refresh; the reload service observes the emitted graph after the build completes.
- ASP.NET Core authoring APIs now use concise, consistent names: `AddJazorSSR` / `UseJazorSSR` become `AddJazorSsr` / `UseJazorSsr`; `AddJazorDevelopmentReload` / `UseJazorDevelopmentReload` become `AddJazorReload` / `UseJazorReload`; `UseJazorDevelopmentAssets` and `UseJazorWebAssets` become `UseJazorArtifacts` and `UseJazorAssets`. Their option models are likewise shortened to `JazorArtifactOptions`, `JazorAssetOptions`, `JazorSsrOptions`, `JazorReloadOptions`, and `JazorHmrMapping`. Host, SSR, and reload extension implementation types are now `JazorExtensions`, `JazorSsrExtensions`, and `JazorReloadExtensions` rather than receiver-type-heavy names.
- The browser-facing HMR ABI is unchanged: `/@jazor/client`, `/@jazor/reload`, `JazorHmr`, module-update messages, and the generated `/jazor/*` URLs remain stable. Existing browser bootstraps do not need a casing or protocol migration.
- `ECMAScript.Style` uses CSS-facing `lower_snake_case` for generated declaration properties, `css` facade members and tokens, and rule members such as `additional` and `children`. CSS models and configuration records such as `CssRule`, `CssDeclarations`, `CssAtRule`, `CssShadow`, `CssChild`, and `CssOptions` remain PascalCase. A CSS declaration such as `background_color` serializes as `background-color`, while generated WebIDL members retain their native DOM spelling such as `backgroundColor`; no implicit casing bridge is introduced at that API boundary. Generated CSS and the `style.mjs` export ABI remain unchanged.
- `Jazor.Analyzer` now reports contradictory `Description("@#...")` and `ECMAScriptName` metadata, plus duplicate final JavaScript names in module exports, generated runtime classes, and structural-record object keys.
- External component wrappers now share the framework-neutral `LibraryComponentAttribute` contract. `Jazor.Analyzer` no longer special-cases Vue metadata, while `VueLibraryComponentAttribute` remains a compatible Vue-specific derived attribute.
- Local package builds now use NuGet's standard `$version$` nuspec token, keeping custom-nuspec package output discovery compatible with the current .NET 11 preview SDK.

### Jazor 0.11.0

- Element Plus bindings now ship the local `2.14.4` runtime, stylesheet, license, manifest, and regenerated authoring contracts. The update includes typed `ElTransfer.VirtualScroll` and `ElTransfer.ItemSize` parameters.
- `Jazor.Analyzer` now reports unsupported concrete external types earlier when they appear in generic containers, ECMAScript interface or delegate signatures, and runtime type filters such as `is`, pattern matching, `switch`, and `catch`.

## 2026-08-11

- Generated WebIDL bindings now expose the browser `File` interface as `ECMAScript.Files`, avoiding an authoring collision with `System.IO.File`. Its JavaScript ABI remains `File` through the generated `Description("@#File")` mapping; C# callers should update `ECMAScript.File` references to `ECMAScript.Files`.
- `ECMAScript.Style` now refreshes its WebRef grammar catalog to 817 properties and exposes modern anchor-positioning and intrinsic-sizing syntax through dedicated typed domains. `anchor()`, `anchor-size()`, `calc-size()`, and `fit-content()` remain constrained to the CSS properties that accept them instead of falling back to an untyped string or generic CSS value.
- `ECMAScript.WebIDL.Generator` now refreshes its WebRef sources and emits developer-facing XML documentation from source-authored W3C/WHATWG specification prose, exact definition anchors, and available specification examples. Unverified or unrelated prose is omitted rather than synthesized.
- `Jazor.Emit` now consumes framework-neutral `Jazor.Generated.ArtifactCatalog` and `Jazor.Artifacts.RuntimeProviderCatalog` contracts. Vue runtime resources, internal import-map entries, and Vue HMR details are supplied by RazorVue; assemblies built against the retired `Jazor.Generated.VueRenderCatalog` contract must be rebuilt.
- Vue 3 core bindings are now published as `ECMAScript.Vue`, with the C# authoring host renamed from `Vue3` to `Vue`. The `vue3` runtime library ID remains stable so existing manifests and emitted asset paths continue to resolve.
- Jazor 0.8.4 reorganizes the documentation center into stable overview, architecture, guide, roadmap, and history sections. Current installation, quick-start, package configuration, module documentation, and example entry points now use one consistent Chinese-first format; superseded exploration material is condensed into a single evolution record.
- The RazorVue release gate now verifies 4,689 official Razor Source Generator scenarios with 97.63% line coverage and 96.03% branch coverage, including source-text carrier and logical-to-physical Razor path resolution boundaries.
- Development reload now registers generated RazorVue components with Vue's HMR runtime. Compiler-proven template-only updates reload the affected component in place and preserve parent component state; unavailable Vue HMR support, failed module imports, descriptor or logic changes, and other unproven boundaries still use a full-page reload.
- RazorVue debug modules now declare their external source map and embed the authored Razor text as `sourcesContent`. Browser DevTools can open the originating `.razor` source directly from generated render-function code without an additional source-file HTTP route.
- ASP.NET Core applications can now opt into Vue SSR. The generated artifact graph includes local Vue server-renderer assets, import maps, styles, server HTML, and browser hydration without application `node_modules`, a CDN, or remote imports. DenoHost is the SSR runtime executor, while Netpack produces browser bundles; Jint is not part of the supported execution path.
- Pinia sample applications now retain authored C# member names and declare Pinia's lowercase protocol keys explicitly where the runtime requires them, so generated browser modules and test workflows remain compatible with the explicit naming contract.
- Current Pinia and Vue Router samples now validate Netpack release bundles separately from their DenoHost-backed runtime smoke paths. Retired generated-SFC/Deno-bundle sample fixtures are removed from the active product tree.

## 2026-08-10

- Jazor 0.8.0 makes ECMAScript name resolution explicit. Unmapped C# symbols retain their authored names, while JavaScript ABI differences are declared per member with `Description("@#...")` or `ECMAScriptName`; RazorVue no longer infers prop, listener, or slot names from casing or Vue conventions.
- JazorAdmin now restores saved appearance preferences before its first render, so returning after changing theme or layout preferences no longer interrupts the session transition.
- Vuetify bindings are updated to 4.1.8. Vue3, Vuetify, Element Plus, TDesign, Pinia, Pinia Testing, and Vue Router each complete the public binding-contract audit at 100%, exceeding the 0.8 per-package 96% gate.
- The release baseline rechecks 10,318 compiler scenarios at 98.91% line and 96.01% branch coverage, plus 4,684 official Razor Source Generator scenarios at 97.57% line and 96.00% branch coverage.
- Jazor 0.7 raises the independent public Vue binding-contract audit gate to 90%. Vue3, Vuetify, Element Plus, TDesign, Pinia, Pinia Testing, and Vue Router pass every currently audited contract unit and their corresponding test lanes.
- Development reload can now dynamically import a compiler-proven template-only module update and pass it to a consumer-registered `JazorHmr.accept(moduleId, handler)` callback. Missing handlers, failed imports, descriptor or logic changes, and all other unproven boundaries fall back to a full-page reload. This does not automatically replace Vue instances or preserve component state.
- The release baseline now includes a real-browser HMR workflow: a manifest template diff reaches the browser over WebSocket, loads a cache-busted module, and invokes the registered handler. The G2 performance report remains a measured baseline with its gzip and retired-line comparison warnings visible.
- Jazor 0.6 now verifies every supported Vue binding package independently. Vue3, Vuetify, Element Plus, TDesign, Pinia, Pinia Testing, and Vue Router all meet the 80% public binding-contract audit gate, while their corresponding test lanes complete without failures.
- Development reload now offers a first opt-in `.mjs` module-update path: capable clients receive a cancellable `jazor:module-update` browser event, while older clients, unhandled updates, and non-module changes continue through full-page reload. This is a controlled first HMR phase and does not claim dynamic import or state preservation.
- RazorVue G2 now records a repeatable release performance baseline from an external official Razor SG consumer, generated modules and source maps, Node measurements, and a real-browser heap/timer lane. Any threshold warnings and unavailable retired-line comparison remain visible in the report.
- Jazor 0.5 raises the RazorVue quality gate to 96% branch coverage: 4,675 official Razor Source Generator scenarios now pass with 97.71% line coverage and 96.01% branch coverage.
- RazorVue direct-render and generated-C# binding regressions now cover metadata-only render methods, generic scoped content, helper fragment propagation, import boundaries, and render-frame ordering without weakening the official Razor SG input contract.

## 2026-08-09

- Jazor 0.4 now meets its RazorVue release gate: all 4,613 official Razor Source Generator scenarios pass, with 90.01% branch coverage. Local NuGet package consumers also pass the Deno execution and real-browser Counter smoke paths.
- The embedded DenoHost runtime is updated to 2.9.5. Deno bundling and the explicit Deno and Netpack production-toolchain checks remain verified against the current source.
- JazorAdmin now reproduces the TDesign Starter administration shell with Tencent Cloud's rounded theme, compact page spacing, medium-size route tabs, and an administrator-only appearance configurator fixed at the bottom center. Administrators can switch theme, brand color, layout, menu split, sidebar behavior, header, breadcrumb, footer, tabs, and menu-collapse preferences from the same global panel.
- The mixed navigation shell now keeps the IconBar as its primary navigation, fixes the selected primary module title in a 64px secondary-rail header, and scrolls only the secondary menu. Collapsing removes the secondary rail completely and lets the content reclaim its width; the logo, header toggle, content gutters, and mobile layout remain aligned without horizontal overflow.
- IconBar quick actions now open from a breathing circular trigger into four square actions distributed at 22.5-degree intervals on a 90-degree arc. The shell also restores route-aware multi-page tabs and keeps the login artwork visually continuous with its form surface.
- `ECMAScript.Style` now models common Starter layout values such as gradients, gaps, radii, flex shorthand, grid lines, and background sizes with typed CSS value domains, and `important(value)` preserves the original value domain. TDesign multi-argument events expose their first runtime Vue argument as the generated `EventCallback<T>` payload, matching the component runtime contract.

## 2026-08-07

- JazorAdmin now creates a development-only bootstrap platform administrator when its store has no platform administrator: `admin@jazor.local` / `JazorAdmin123!`. Production and staging deployments must supply the first administrator and exact OpenIddict callback origins from their deployment configuration; `localhost` is confined to development settings. Startup fails with an actionable configuration error rather than exposing an unusable login or SSO path. Bootstrap creates or promotes only the first administrator and never resets an existing password.
- JazorAdmin now has an original Jinsha sunbird-inspired local mark for login, shell, consent, and browser-tab branding. The mark ships as a scalable SVG plus a 16/32/48/64px ICO fallback, without a CDN, custom font, or runtime image dependency.
- JazorAdmin login now uses a local cyan-green ink/mineral landscape behind an Aero-style glass form. Anonymous password sign-in also requires a server-issued, one-time four-character image captcha valid for three minutes; the login artwork and captcha have no external image, font, or CDN dependency.
- `ECMAScript.Style` now models border shorthand and filters as typed value grammars. `px(1) | solid | var("--border")` produces a `CssBorder` accepted only by border properties; `blur`, `grayscale`, `saturate`, and `filters(...)` cover common filter values. Named border widths/styles are composable token types because C# enums cannot implement `|`; closed non-composite keyword domains remain string enums. `!important` remains declaration-level through `important(...)` rather than becoming a value token.
- JazorAdmin now covers the active OpenIddict administration surface: applications, scopes, authorizations, and tokens. Application profiles model interactive, machine, and API clients with public/confidential client types, one-time secret creation and rotation, consent and PKCE, URI and scope assignment, plus endpoint, grant, and response permissions. Scope resources determine token audiences; authorization and token records can be inspected and revoked.
- Explicit and systematic consent requests now render a local confirmation page that posts every validated OAuth parameter as form data, which preserves authorization-code, state, PKCE, nonce, prompt, and custom request values across the browser consent step.
- JazorAdmin's local-package browser smoke now exercises Machine/API registration, one-time secret display, Scope edits, authorization/token revocation, and mobile application-page viewport containment. It also catches RazorVue output that would use ECMAScript reserved words as local function names.
- JazorAdmin now has three independent operating centers: SSO management, typed configuration, and task scheduling. The configuration center supports text, boolean, number, and JSON values. The task center uses Quartz.NET for Cron triggers, misfire handling, and single-task concurrency; administrators can enable, pause, manually run, and inspect catalogued tasks, without submitting arbitrary executable code. The initial task safely prunes expired OpenIddict records.
- JazorAdmin uses the concise `ja-*` CSS namespace consistently across its shell, pages, generated modules, and browser verification.
- Vue Router and Pinia development builds now resolve their Vue Devtools API from a local, licensed Vue3 package resource. Browser development no longer requires a CDN, `node_modules`, or an unresolved bare module import.
- WebIDL string-enum generation now preserves the source wire token in `Description`, rather than deriving it from the PascalCase C# member. This fixes `RequestCredentials.SameOrigin` to emit `"same-origin"` and corrects the same defect for all generated enum values. JazorAdmin's API client also omits unset `headers` and `body` members instead of passing invalid explicit `null` values. Its isolated local-package smoke asserts both production paths, and its test project explicitly identifies itself as a test project so isolated `dotnet test` runs cannot silently skip API coverage.

## 2026-08-06

- Jazor 0.3.2 corrects the first 0.3 package release: `ECMAScript.Pinia.Testing` now carries its `@pinia/testing` browser ESM, manifest, and MIT license; Pinia is updated to 3.0.4 to satisfy that upstream dependency. Manifest materialization now distinguishes application modules such as `host/app.mjs` from external library imports, so package consumers do not need npm or a CDN.
- Vue component-library authoring now relies on ordinary C# and Razor contracts for props, events, model updates, and slots. The retired `VueProp`, `VueSlot`, library marker, style/plugin declaration, component flags, and emit-kind APIs are removed instead of requiring authors to duplicate information already expressed by `[Parameter]`, `EventCallback<T>`, `RenderFragment`, and member-level names.
- RazorVue now infers every `X` plus `XChanged` model update and converts conventional `OnX` callbacks to kebab-case Vue event names. Vuetify callback properties consistently use `OnX`; explicit emit metadata remains only for raw names that cannot be reconstructed, such as colon events and `loadstart`.
- All 113 Vuetify erased-value domains now use native C# unions. Existing `AsX` projections, scalar and array assignments, and collection expressions remain available, while handwritten tag/state wrappers and redundant `From(...)` factories are removed.
- TDesign's 14 erased-value domains now use native C# unions, and ElementPlus uses native unions for 45 of 46 domains. The one required tagged contract preserves exact `File` versus `Blob` projections for upload callbacks; neither library requires `From(...)` factories.
- Element Plus and TDesign component authoring types now follow their component names as `El*` and `T*`. The `ElementPlus` / `TDesign` root hosts and `IElementPlusComponent` / `ITDesignComponent` marker interfaces retain the package identities for clear cross-library references.
- Vue binding packages now keep their browser modules, styles, and licenses as local manifest-owned resources. RazorVue materializes those package resources directly; component contracts no longer carry stylesheet URL metadata, and applications need no duplicate library stylesheet declaration.
- Element Plus, Vuetify, and TDesign binding maintenance now uses one reproducible generator with deterministic validation commands. Frozen upstream inputs are maintained only with that generator, while published binding packages retain their contracts and local runtime resources.
- Jazor 0.3.0 packages Vue 3, Vue Router, Pinia, Vuetify, Element Plus, and TDesign browser ESM, styles, licenses, and resource manifests locally. Applications build and bundle from restored NuGet resources without a project `node_modules`, CDN imports, npm downloads, or network access.
- JazorAdmin now follows the TDesign Starter navigation hierarchy with an independent IconBar for primary work areas and a scoped TDesign secondary menu. Both tiers share one route catalog; desktop collapse retains the 64px IconBar, and mobile reflows the IconBar and secondary menu above the work surface without horizontal overflow.
- TDesign string-literal props now emit their authored values such as `"light"`, `"text"`, and `"primary"` instead of numeric enum ordinals, so generated menus, buttons, layouts, and other components receive the runtime values their typed C# contracts represent.

## 2026-08-05

- ElementPlus binding generation now emits ordinary Razor parameters, standard `EditorRequired` metadata, and member-level `ECMAScriptName` only when a prop or slot differs from naming conventions. Regenerated components no longer contain `VueProp`, `VueSlot`, style, or plugin descriptor duplication.
- TDesign bindings now use inherited standard `class` / `style` / default-slot conventions and member-level `ECMAScriptName` for exceptional content, styling, and camelCase slot names. They no longer declare `VueProp` or `VueSlot` metadata.
- Vuetify authoring bindings no longer declare `VueProp` or `VueSlot` metadata. Exceptional prop names and dot-qualified slots now use the same member-level `ECMAScriptName` contract as ordinary compiler naming, while Razor property names and component usage remain unchanged.
- RazorVue component names now come from the effective `[Parameter]` symbol: member-level `ECMAScriptName` or `Description("@#...")` mappings override legacy class descriptors, derived `new [Parameter]` members replace hidden base parameters, and duplicate final Vue names fail explicitly. `VueProp` and `VueSlot` remain migration-only compatibility metadata until generated bindings are updated.
- Vuetify RazorVue bindings now favor ordinary C# and Razor contracts: `X` plus `XChanged` supplies two-way binding, `OnX` supplies ordinary listeners, and `ChildContent` / `DefaultContent`, `XContent`, and PascalCase named fragments supply Vue slots. Bare `Save`, `Load`, `Next`, `Prev`, `AfterEnter`, `AfterLeave`, and `Submit` callback parameters were renamed to their `OnX` forms. Only Vue names that C# cannot express, such as colon events and dot slots, retain explicit metadata.
- `VuetifyGridSpanValue` now uses the native C# union contract while retaining its boolean, number, string, and numeric assignment authoring forms.
- `VCalendar` date, allowed-date, and interval-format values now use native C# unions. Their `AsX` projections and scalar/array convenience conversions remain, while the redundant JavaScript `From(...)` factories are removed.
- `VColorPicker` mode, color, swatch, and swatch-collection values now use native C# unions. Collection expressions and existing scalar, numeric, and nested-array conversions remain available without inline `From(...)` factories.
- `VIconBtn` size-map and text values now use native C# unions, retaining collection expressions and boolean/numeric/string assignment forms without inline `From(...)` factories.
- `VSnackbarQueue` message lists and individual `string | options` messages now use native C# unions, preserving message-array authoring without inline `From(...)` factories.
- VCarousel vertical delimiters and VChip selected-class slot values now use native C# unions, retaining their boolean, enum, and string-array forms without inline `From(...)` factories.
- `VTimePicker` model values and allowed-unit array/resolver values now use native C# unions, retaining date, numeric-array, and callback assignment forms without inline `From(...)` factories.
- `VConfirmEdit` action collections and disabled values now use native C# unions, retaining collection expressions and `bool | actions` authoring forms without inline `From(...)` factories.
- `VDateInput` display-format values now use a native C# union, retaining both string and formatter-callback authoring forms without inline `From(...)` factories.
- `VDatePicker` weekday, multiple-selection, model, allowed-date, and active values now use native C# unions. Collection expressions and scalar, numeric, array, and resolver assignment forms remain available without inline `From(...)` factories.
- `ECMAScript.Style` now models `box-shadow` as typed C# data: compose one or more `CssShadow` records with `shadows(...)`, including optional blur, spread, color, inset, variables, `none`, and CSS-wide values. JazorAdmin themes and components now use the same typed shadow surface instead of raw shadow strings.
- JazorAdmin now validates the production application route in one ASP.NET Core host: RazorVue UI, Web API, Identity, OpenIddict SSO, organization and membership management, role-based resource-operation grants, platform accounts, and OpenID client/scope configuration. Its TDesign-inspired icon rail and scoped secondary navigation are authored with Razor and `ECMAScript.Style`, with no application-owned JavaScript, CSS, static `index.html`, or Blazor registration.
- CSS-in-JS keyframes now preserve `params` frames as one JavaScript array, and global selector validation accepts all legal CSS whitespace, including line breaks in readable selector lists.
- Jazor 0.1.48 build targets now exclude native runtime DLL assets before invoking the managed emit tool, so RazorVue builds work with dependencies such as SQLite that ship native `.dll` files.
- Jazor 0.1.47 allows external ECMAScript host proxies to consume a module's `default` export while keeping Jazor-authored module declarations on deterministic named exports.
- Generated WebIDL bindings now represent `ByteString` browser text as `string`, including Fetch, Headers, navigation preload, and XMLHttpRequest contracts.
- WebIDL bindings now distinguish WebCrypto's `BigInteger` byte-array typedef from the JavaScript `bigint` primitive, which maps to `System.Numerics.BigInteger` and retains the concise `AsBigInteger` union projection.
- Jazor 0.1.46 packages now ship the Acornima analyzer assemblies that match the compiler's 1.7.0 ABI, preventing runtime `MethodNotFoundException` failures during Razor compilation.
- Bound extension method groups now retain their receiver when used as delegates, including identifier receivers; generated callbacks preserve the original call target instead of losing instance context.
- Compound assignment, unsigned right shift, implicit derived constructors, property initialization, interpolation format intrinsics, and host-bound member dispatch now have focused Roslyn-operation regressions for their evaluation and runtime-shape contracts.
- Whitelist generation now rejects incomplete alias declarations at generation time, preventing a catalog entry with no usable runtime name.
- Compiler packages now use Acornima 1.7.0 while preserving the existing ESTree emission and parsing contracts.
- Imports whose public name collides with a declared or reserved module binding now receive a stable generated alias, and inherited generic static members retain their concrete runtime host.
- Interpolating `dynamic` values now reports the stable text-contract diagnostic instead of exposing an internal compiler exception.
- The compiler quality gate now verifies 10,297 genuine Roslyn `IOperation` scenarios at 98.94% line coverage and 96.01% branch coverage, satisfying its 10,000 / 98% / 96% release gate.

## 2026-08-04

- Standard interpolated strings now preserve C# null-to-empty conversion, `Boolean` text casing, numeric formatting, constant alignment, source-defined `ToString` dispatch, and single evaluation through compiler-owned ESTree lowering. Values without a stable runtime text contract now fail explicitly instead of inheriting JavaScript stringification.
- Source maps now keep an absolute source path when that source exactly equals the configured source root, avoiding a relative path that escapes the root directory.
- Compiler whitelist generation now publishes refreshed type and member mappings as one complete process-local catalog snapshot before CLR runtime modules are generated.
- The compiler quality gate now verifies 10,101 genuine Roslyn `IOperation` scenarios at 98.42% line coverage and 94.00% branch coverage. The RazorVue gate verifies 4,484 official Razor SG scenarios at 93.44% line coverage and 83.66% branch coverage.
- `DateTime` and `DateTimeOffset` now support their Gregorian-calendar constructor families, preserving calendar-null argument precedence, `DateTimeKind`, microseconds, and offset validation through the shared date carrier.
- `StringBuilder` now supports capacity-aware construction, `Capacity`, `MaxCapacity`, `EnsureCapacity`, string append and append-line paths, and content-based builder equality. Capacity growth preserves the .NET behavior where an allocation may briefly exceed `MaxCapacity` while already allocated space remains usable.
- `string.Intern` now runs through the string carrier contract, including null argument behavior; intern-table inspection remains an explicit boundary.
- Expression-tree and `IQueryable` lambda conversions now fail explicitly instead of being lowered as executable delegates, preserving the distinction from supported `Enumerable` callbacks.
- Generated runtime catalog assertions now track the shared char code-unit, comparer NaN ordering, and BigInt rotation helper contracts.
- Native `ECMAScript.Array`, `Set`, and `Map` now accept standard C# collection initializers; `Map` indexer and two-argument entries retain its typed `set` runtime behavior.
- Read-only collection, dictionary, and set construction now preserve their live-view and write-guard contracts instead of falling back to writable or snapshot carriers.
- Closures created inside a C# `for` loop now retain the loop control variable's single C# lifetime instead of inheriting JavaScript's per-iteration `let` binding behavior.
- `Nullable<T>.GetValueOrDefault(defaultValue)` now evaluates its receiver and explicit default argument eagerly from left to right before selecting the result, preserving fallback side effects even when the nullable contains a value.
- `Enumerable.Zip` now supports its three-source tuple overload alongside the existing two-source and result-selector forms, preserving source-order iterator creation and advancement, shortest-source termination, and reverse iterator closure.
- `Enumerable.CountBy` and both `AggregateBy` seed overloads now preserve comparer-aware grouping, first key representatives, insertion order, Int32 count bounds, and two-slot `KeyValuePair<TKey, TValue>` entries.
- Field-like instance events on generated non-record runtime member classes now preserve C# multicast subscription and removal semantics, invocation-list snapshots, method-group receiver identity, and conditional `Invoke` argument short-circuiting. Static, custom-accessor, virtual/override, by-reference, delegate-equality, and delegate-combination event forms remain explicit boundaries.
- Module methods, runtime member methods, and local functions using `yield` now generate JavaScript iterators; `async IAsyncEnumerable<T>` methods generate `async function*` while nested callback bodies remain isolated from the outer iterator shape.
- UTF-8 string literals now emit exact decoded UTF-8 byte sequences through the existing read-only span carrier, including escaped, raw, BMP, and supplementary-plane text.
- Lambda parameters with C# optional defaults now preserve omitted-call behavior at the generated JavaScript function boundary. By-reference lambda returns remain an explicit runtime boundary.
- Named arguments now retain C# source evaluation order while invoking Roslyn-bound parameter slots. `ref` and `out` array or member locations evaluate once and use the shared write-back protocol without reading an `out` location's prior value.

## 2026-08-03

- LINQ mappings now cover `Cast`, `OfType`, `TryGetNonEnumeratedCount`, comparer-aware `ToDictionary` and `ToHashSet`, and a broader set of selector, grouping, ordering, aggregation, and set operations through shared runtime helpers.
- CLR support now includes fixed-width integer and floating conversions, checked arithmetic, UTF-8 numeric parsing, Unicode character classification, deterministic scalar hash codes, and comparer-backed dictionary and set behavior.
- String span trimming and concatenation, line-ending replacement, joins and padding, one-dimensional `Array` parameter-index access, `ConditionalWeakTable` factory and clear operations, and `Exception` cause, `HelpLink`, and `Source` metadata now execute through generated runtime modules.
- `StringBuilder` fixed `float` and `double` append/insert overloads now reuse their corresponding numeric `ToString()` carrier semantics. Object/generic formatting, capacity, live views, CLR enumerators, and type/reflection protocols remain deliberate support boundaries.
- Read-only collection constructors and factories that require live views remain explicit support boundaries instead of returning writable or snapshot carriers.
- The compiler quality gate now verifies 8,265 scenarios at 96.26% line coverage and 90.02% branch coverage. The RazorVue quality gate verifies 4,482 official Razor SG scenarios at 93.44% line coverage and 83.68% branch coverage.

## 2026-08-02

- Nullable values and nested list patterns now preserve their C# null and single-evaluation semantics in generated JavaScript, including a stable failure for `Nullable<T>.Value` on an empty carrier.
- Official Razor components now retain static source-map paths, support optional `EventCallback` parameters with or without a listener, asynchronous `@bind:after` updates, and synchronous or asynchronous `@bind:set` method groups; their final render catalog generation remains stable across concurrent generator-driver use.
- Razor authoring errors reported by the official source generator now remain the sole diagnostic: RazorVue skips render-catalog generation for that invalid compilation instead of adding a secondary conversion failure.
- JazorAdmin now provides an expanded native RazorVue reference application with dashboard, release, audit, workspace, and settings flows, including controlled release-table selection and bulk actions.
- The compiler quality gate now verifies 8,158 scenarios at 96.43% line coverage and 90.71% branch coverage. The RazorVue quality gate verifies 4,472 official Razor SG scenarios at 93.44% line coverage and 83.67% branch coverage.

## 2026-08-01

- Razor-to-Vue now keeps ASP.NET Components catalog declarations and Razor-specific lowering inside the `Jazor.Vue` product boundary while retaining explicit, typed compiler extension contracts for product integrations.
- Official Razor source-generator output continues to produce direct Vue render-function `.mjs` artifacts; SFC, render-context marker protocols, and generated-builder fallbacks are not part of the supported output path.
- Dynamic `@attributes` on Razor components now maps descriptor-owned C# parameter names for plain objects, `Map` values, and KeyValuePair-shaped sequences before Vue VNode props are created, while explicit `@bind` values retain precedence.
- The JazorAdmin reference application now verifies local package consumption, native and `VueInject` builds, generated artifacts, and browser mounting through the packaged Deno host.
- The compiler quality gate now verifies 8,113 focused regression scenarios with 96.42% line coverage and 90.78% branch coverage, above its 8,000 / 95% / 90% release thresholds.

## 2026-07-31

- Nested structural record deconstruction now reads configured and inherited property keys directly, preserves nested `var` declarations, and no longer depends on record `Deconstruct` methods that are not emitted at runtime.
- Runtime member classes now preserve expression-bodied and block-bodied `init` accessors as JavaScript setters, including C# `field`-backed properties, while bodyless automatic `init` accessors retain their getter-only runtime shape.
- Private runtime member-class fields now use the same JavaScript private name in declarations and instance or static references, including compiler-generated property backing fields.
- Object literals keyed by compile-time negative ECMAScript numbers now emit valid computed-property syntax while preserving the numeric value.

## 2026-07-30

- CLR mappings now support `Half` through the Number carrier and `Int128` / `UInt128` through fixed-width BigInt semantics, including parsing, comparison, numeric helpers, bit counting, rotation, 128-bit arithmetic wraparound, and runtime-checked division and remainder overflow behavior.
- Generic whitelist compatibility lookup now reuses indexed key shapes, preventing ordinary generic method calls from repeatedly scanning the full CLR member catalog during compilation.
- Inline-backed CLR and host calls now preserve C# receiver and argument evaluation order, eager timing, and single-evaluation semantics when templates repeat, omit, reorder, conditionally consume, or capture placeholders in deferred functions.
- Composite property, tuple, and nested list patterns now evaluate each member input once, preventing repeated C# or JavaScript getter side effects while preserving pattern order and results.
- Nested object initializers now complete their values before assigning a property or indexer, preserve mapped setter dispatch, evaluate computed targets once, and prevent setters from observing partially initialized objects.
- Unsupported standalone `System.Index` and `System.Range` values now produce explicit, source-located diagnostics that direct authors to contextual `^` and `..` indexer or slice usage.
- Source-map source content now resolves through exact normalized syntax-tree paths, so files with the same name in different directories retain their own `sourcesContent` instead of relying on ambiguous filename fallback.
- Mapped compound assignment and increment/decrement now evaluate direct member receivers and index keys once before the right-hand side, including side-effecting fields, properties, and ECMAScript indexers.

## 2026-07-29

- `ECMAScript.Style` is the independent ECMAScript ecosystem package for framework-neutral CSS-in-JS. Its sole public facade is the lowercase static class `css`; consumers may use qualified calls such as `css.style(...)` and `css.px(...)`, or direct `style(...)` and `px(...)` calls through a static using.
- The 705 generated CSS properties now use native C# union domains and nominal values for lengths, percentages, colors, times, display values, tracks, transforms, and related syntax. Cross-domain and implicit string assignments fail at compile time, while `raw(...)` remains the explicit path for future or unmodeled CSS.
- Typed units, variables, colors, grid functions, transforms, keywords, and `calc(...)` operators compose as ordinary C# expressions. Mixed length-percentage arithmetic remains distinct from pure lengths.
- Debug materialization now publishes the single root entry `style.mjs` and its source map. The stable `jazor-css:v1` naming, class/keyframe hashes, DOM framing, isolated contexts, Shadow DOM ownership, snapshots, hydration, and release Bundle behavior remain unchanged.
- `ECMAScript.Style` remains an independent opt-in package and adds no Style-specific build configuration; it uses only `JazorMode`, `JazorDir`, and `JazorTool`.
- Dynamic Razor event modifiers now preserve their boolean conditions, including repeated `preventDefault` and `stopPropagation` modifiers, instead of being treated as unconditionally enabled.
- RenderTreeBuilder helpers can compose output after root-level local declarations while declarations inside an open element or component frame remain explicitly rejected.
- CLR runtime modules now annotate imported hashed JavaScript helper declarations with their authored CLR member names, making packaged runtime output easier to inspect without changing runtime behavior.
- Nullable `GetValueOrDefault()` calls now emit the correct default for the underlying value type, including booleans, characters, 64-bit integers, and enums.
- Compiler-generated temporary names are stable across repository relocations and parallel Git worktrees instead of depending on absolute source paths.
- BigInt-mapped increment and decrement operations now preserve BigInt operands for locals and mapped indexers, including `Int128` and `UInt128` values.
- Generated modules now publish and import the `System.Guid` runtime implementation for parsing, formatting, equality, and hash-code operations.
- Character-to-number and number-to-character conversions preserve UTF-16 code units, and nested conditional-access initializers emit valid ECMAScript expressions.
- Custom interpolated-string handler additions now report a source-located compiler diagnostic instead of leaking an internal range exception; handler creation, addition, and append protocols remain explicitly unsupported.

## 2026-07-28

- RazorVue now consumes the final Roslyn compilation produced by the Razor Source Generator. It no longer requires Razor host outputs or reparsing generated C#.
- Jazor output is configured through `JazorMode`: `none` produces no files, `debug` produces modules and a manifest, and `release` produces the production bundle.
- The default output root is `wwwroot/jazor`; release builds write only `bundle.js` and `bundle.js.map` to that directory.
- Public Vue binding packages are compatible with .NET 11 Preview 6.
- Razor-to-Vue generation is now supplied by the explicit `Jazor.Vue` package, while `Jazor` owns the shared analyzer and compiler dependencies so generators are loaded once.
- `Jazor.Admin` provides UI-library-neutral admin-shell contracts and native RazorVue shell components for layout, navigation, breadcrumbs, page actions, controlled collapse, routing targets, and application-wide display state. Forms, tables, authentication fields, and concrete pages remain application-owned.
- `ECMAScript.Style` adds an independent opt-in, framework-neutral CSS-in-JS runtime with 705 generated Webref properties, deterministic class and keyframe names, nested selectors, media/supports rules, global styles, nonce-aware DOM injection, HMR-safe adoption, and non-destructive extraction. It uses the existing `JazorMode` debug/release pipeline and introduces no style-specific build properties.
- RazorVue component lowering now keeps compiler semantics on the Acornima AST path. Import rebasing, string literals, and slot sequence normalization no longer serialize and reparse JavaScript text, and forwarded, named, scoped, typed, and conditional slots preserve zero, one, or many child nodes.
- RazorVue component events support both synchronous delegates and asynchronous `Func<Task>` / `Func<TValue, Task>` handlers.
- Switch expressions now preserve guarded discard-arm semantics: `_ when condition` falls through to later arms when its guard is false.
- The JazorAdmin sample uses `Jazor.Admin` for application framing, routing, controlled sidebar collapse, live sidebar/top navigation modes, breadcrumbs, and page containment. Sample-owned pages cover login, lock screen, localized 404/500 recovery, global theme/language/grayscale controls, asynchronous tables, typed forms, action feedback, and a responsive TDesign implementation through packaged real-browser smoke verification on desktop and mobile viewports. A separately built companion application verifies assembly-level `VueInject` replacement, implementation prop/slot names, default imports, slot rendering, and event-driven state updates on the current `.mjs` pipeline.

## 2026-07-27

- RazorVue render-context now covers the core generated component semantics for render surface, component props, DOM and component events, slots, bind, lifecycle, references, metadata, and browser DOM behavior.
- RazorVue now has a direct VNode emitter for linear element/content/attribute output, static component props/listeners, regions, static markup, non-generic and typed scoped slots, bulk attrs, element key/value updates, DOM bind modifiers, named event metadata, and ref captures, with render-context retained as oracle/transition coverage.
- Production bundling now supports explicit Deno and Netpack lanes over the same manifest contract.
- Import-backed `.vue` SFC assets now flow from explicit component references into the manifest and production bundles without source-root scanning or a separate frontend asset API.
- External package consumers can build RazorVue output and Netpack bundles from the local `Jazor` NuGet package path without relying on repository-local tool binaries.
- RazorVue now has a G2 performance benchmark entrypoint that records runtime throughput, browser heap, generated artifact size, build timing, and release performance reports.

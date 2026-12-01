# Jazor.Compiler 实现路线与决策原则

> Status: Active
> Positioning: 从现有实现反推编译器路线、价值排序、硬边界与扩展判据。

## 1. 为什么写这份文档

`Jazor.Compiler` 现有文档已经覆盖了较多模块、能力和转换细节，但仍然缺一份专门回答下面这些问题的文档：

- 这个 compiler 真正把什么当成第一等公民？
- 当“完整语义等价”不可能时，优先保什么，允许丢什么？
- 为什么有些特性被擦除、有些特性走协议模拟、有些场景直接失败？
- 新增一个语法或宿主能力时，应该落到哪一层，以及按什么判据设计？

本文件不试图替代功能规格，也不试图成为测试清单。它的目标是记录 `Jazor.Compiler` 反复出现、且已经由实现与测试共同证明的设计立场。

## 2. 总体定位

普通 NuGet/ProjectReference 的实现恢复是输入前端的扩展：MSBuild 提供当前 TFM/RID 已解析的本地实现资产，ILSpy 在进程内恢复，独立 Roslyn compilation 绑定并结构匹配原始成员，随后继续使用本编译器的 `IOperation` lowering。按实际使用点自动进入闭包，无需类型标注或额外导入项；宿主映射及生产者 catalog 优先使用既有协议，未实现 CLR 行为不能因反编译成功而放行。共享模块、恢复源码映射和精确边界见[普通类库导入](../../docs/03-guides/dotnet-library-import.md)。

`Jazor.Compiler` 不是“把任意 .NET 程序完整编译成 JavaScript”的通用 CLR-to-JS 编译器。

它更接近下面这个定义：

- 在受控输入域内工作；
- 以 Roslyn `IOperation` 语义为主输入；
- 以 ESTree 为核心输出；
- 在声明支持的边界内追求使用点可观察行为等价；
- 允许引入大量 synthetic lowering；
- 但要求宿主语义边界、命名、作用域、导入和调试锚点都保持确定且可解释。

换句话说，`Jazor.Compiler` 的目标既不是“尽量像 C#”，也不是“尽量像手写 JS”，而是三件事：

1. 使用点可观察行为
2. 宿主语义边界
3. 发射结果确定性

## 3. 三个第一等公民

### 3.1 使用点可观察行为

编译器首先要保证的是用户在使用点上能观察到的行为，而不是底层 runtime 结构。

这里的“可观察行为”主要包括：

- 求值顺序
- 副作用次数
- 最终结果值
- 分支路径
- 抛错/异常行为
- 调用前后可见的状态变化

### 3.2 宿主语义边界

普通源码类型的编译参与不以 `[ECMAScript]` 为许可条件。编译根、源码依赖闭包和已有模块产物决定实现归属；具体操作仍由 `SemanticWalker` 做最终语义验证。`[ECMAScript]` 专用于环境宿主、外部 ESM 或明确的宿主值协议，`[ECMAScriptModule]` 专用于模块产物身份。不得通过要求作者添加宿主标注来代替缺失的源码实现。

编译器必须明确区分：

- 哪些用户代码允许进入编译域；
- 哪些外部类型和成员是已支持的宿主能力；
- 哪些语义必须通过 `WhiteList` / `Compile` 显式声明；
- 哪些能力不支持，必须直接失败。

边界的清晰度比“多支持一点点”更重要。没有边界，所有 lowering 最终都会被 fallback 污染。

### 3.3 发射结果确定性

同一份输入应尽量得到稳定、可复现、可比对的输出。

这里的确定性包括：

- lowering 临时名稳定
- import 绑定和 alias 稳定
- 作用域内名字不抖动
- 模块级导入顺序稳定
- sourcemap 锚点可预测

这不是测试附属品，而是 compiler 的产品属性。

### 3.4 产品扩展必须组合，不得回流为核心特例

核心只提供可组合、强类型的扩展契约：

- `AstConverterModulePolicy` 决定模块层级、声明名、runtime class placement 和可见性投影；
- `SemanticWalkerHost` 处理产品明确拥有的 operation rewrite，`SemanticInvocationLoweringContext` 仅暴露 import、类型映射、层级和诊断等 compiler-owned 服务；
- `CompositeSemanticWalkerHost` 固定 rewrite 的 first-handler-wins、observation fan-out 与 skip/claim OR 语义；
- source-map node position 与 source origin 以公开值类型提供给 artifact framing，不通过 friend assembly 泄露 walker 内部状态。

产品不得继承 `SemanticWalker`、使用 `object` 传递宿主协议、手拼 JavaScript 文本，或把产品模式加入 `AstConverterProfile`。Jolt 负责组件绑定与 Vue 渲染模块外壳。核心负责 C# 语义、ESTree、导入和 source origin。任何未被 host 明确声明的行为仍走标准 compiler 路径或显式失败，不得通过 fallback 把产品语义重新塞回核心。

## 4. 等价模型

“语义等价”在跨语言编译里不是单层概念。对 `Jazor.Compiler` 来说，应明确区分三层。

### 4.1 可观察行为等价

这是第一目标，也是必须优先保护的一层。

只要某个 lowering 可能破坏：

- 求值顺序
- 副作用次数
- 最终返回值
- 调用前后可见状态

就必须优先修正，即便代价是多引入若干 temp、`SequenceExpression` 或 IIFE。

### 4.2 使用点语义等价

当某个语言特性在当前支持边界内只需要保“可用行为”时，compiler 可以不保其完整 runtime 身份。

例如 tuple：

- 保投影
- 保解构
- 保比较
- 保视图 remap

但不保 `System.ValueTuple` 的 CLR runtime 身份。

### 4.3 运行时结构等价

这一层不是 `Jazor.Compiler` 的默认承诺。

只有当某个 runtime 结构对于目标平台语义同样重要，且保留成本合理时，才值得保留。否则优先考虑擦除或协议模拟。

## 5. 行为保真优先级

当“完整复刻”做不到时，保真优先级应按下面排序理解：

1. 求值顺序
2. 副作用次数
3. 最终结果
4. 使用点语义
5. 运行时结构身份

这条优先级解释了许多现有实现取舍：

- tuple 可以擦除
- `ref/out` 可以协议化
- conditional access 可以先缓存再 guard
- object initializer 可以包进 IIFE

## 6. 支持边界与失败策略

### 6.1 Compiler 是 fail-fast 的

`Jazor.Compiler` 不是 best-effort transpiler。

当外部类型、外部成员或某类运行时语义不在支持边界内时，编译器的默认行为应是：

- 明确拒绝
- 给出清晰错误
- 禁止静默退化成“看起来像 JS”的近似实现

特别是下面这类情况，不能回退成 raw JavaScript fallback：

- unsupported external member access
- unsupported runtime host invocation
- unsupported property/indexer mutation path
- unsupported pattern/runtime property probing

### 6.2 边界按使用点裁决，而不是按“类型出现”裁决

支持与否不由一个类型是否“出现过”决定，而由它是否在当前 lowering 点需要真实运行时语义决定。

因此：

- `List<Unsupported>` 可以允许
- `Task<Unsupported>` 可以允许
- `Dictionary<TKey, Unsupported>` 可以允许
- `Unsupported[]` 可以允许

但以下使用点应严格失败：

- `new Unsupported()`
- 需要 concrete lowering 的 `default(Unsupported)`
- 对 `Unsupported` 的静态/实例成员访问
- 需要 runtime-sensitive materialization 的场景

### 6.3 `Analyzer` 是前置收口，`SemanticWalker` 是最终裁决

职责不应描述为“Analyzer 负责所有合法性，SemanticWalker 只负责 lowering”。

更准确的说法是：

- `Analyzer` 负责尽早收紧输入域；
- `SemanticWalker` 负责在具体使用点做最终可落地裁决。

原因很直接：很多“能不能支持”只有在 lowering 现场才知道，因为它依赖：

- 当前语义位置
- 当前目标 AST 形状
- 当前宿主映射是否存在
- 当前是否要进入 runtime-sensitive lowering

### 6.4 不得将缺失的运行时协议冒充为已有 JS 行为

内建整数的位宽、checked 溢出、unchecked 回绕、向零截断除法和显式窄化由编译器统一 lowering，不能直接以 JS Number 算术代替。定宽整数、float 和 double 转为 char 或 char? 时遵循当前溢出上下文，源可空值仅求值一次；空值传给 char? 时传播，传给 char 时抛出 InvalidOperationException。长度分配数组必须初始化元素；多维数组的维度必须单次求值，结构化默认值不得共享。

模式 switch 的 return、await、yield、continue 和带标签的转移不能被额外函数截断；保留原函数控制流，并在执行 case 测试前声明测试需要的变量。额外临时变量是保真手段。

普通 goto label 支持当前代码块中的标签，包括前跳、回跳、离开嵌套块和经过 finally。跳转前的普通局部变量可以保留在分派块外。分派区内需要跨段保留的局部变量、块级 using 声明和局部函数，均在 goto 处报告不支持。

`goto case` / `goto default` 支持常量 switch 内的跳转。首次进入时只求值一次 switch 输入，后续根据 Roslyn 绑定的目标节继续执行，保留嵌套块和 `finally` 的清理顺序。跨分派循环的 break / continue 仍指向 Roslyn 绑定的源循环或 switch。模式 switch 和跨节局部变量在原 goto 处报告不支持。

自定义插值字符串 handler 支持同模块、按值传递的普通类，以及纳入模块源码闭包的无状态普通结构体。结构体仅支持一个显式构造器，可带末尾的 `out bool`；普通方法按值接收参数和返回结果。编译器使用 Roslyn 绑定的构造器和 Append 方法，按顺序传递原参数、格式和对齐，并遵循构造器 `out bool` 与 bool Append 的短路语义。构造器对调用接收者和先前值实参的依赖支持普通方法调用。带依赖的构造器调用、索引器、base 调用或条件访问，以及有状态、按引用传递或 ref struct handler 保留源码诊断。普通字符串插值继续走字符串 lowering。

当前不实现 C# 动态绑定器、表达式树对象模型、固定内存/指针、持久 ref 位置、共享位置 ref/out、每个闭合泛型的静态存储、通用接口默认体/静态抽象分派、可变 record struct 隐式复制、可执行 record 构造器以及自定义 awaiter 协议。上述缺少运行时协议的形式在源码位置报告诊断。同步与异步枚举支持同模块源码类提供的无参游标工厂、受支持的推进方法和按值返回的 Current，具体释放条件见[枚举与资源释放](../../docs/04-roadmap/compiler-issues.md#枚举与资源释放)。安全的现有 ref/out、JS iterable/Promise 宿主协议继续使用原有 lowering。

模块内私有静态泛型方法直接约束 `T : IAdditionOperators<T, T, T>` 时，编译器只为方法直接使用或转发的普通或 checked 加法追加内部可调用参数。闭合的直接调用按 Roslyn 绑定选择已支持的数值实现或模块源码运算符，同一约束的方法可转发这些参数。需要这些参数的方法组和其他静态抽象接口分派继续报告诊断。标记为 ECMAScript 模块的源码在分析期沿用相同的约束检查。

普通源码 `struct` 支持由 readonly 标量字段或 get-only 自动属性组成的模块内不可变值，可省略结构上的 `readonly` 修饰符。赋值、按值传参与返回可共享表示，因为 CLR 源码无法观察共享；模块内构造与零初始化共用类字段存储，`default` 和隐式无参构造绕过显式构造器。绑定的实例 `Deconstruct` 复用现有 out 协议。非标量存储、泛型结构等仍在声明处诊断，替换整体 `this` 在使用点诊断，装箱需要独立身份并在使用点诊断。具有同样标量不可变状态、没有 byref 字段的 `readonly ref struct` 复用该值表示，Roslyn 继续验证逃逸规则。需要 byref 字段或位置语义的 `ref struct` 声明报告诊断。已从宿主或现有 CLR 映射取得语义的值类型仍按相应协议处理。

同模块的普通 `struct` 和 `ref struct` 也支持仅由公开或内部标量字段和构造器组成的布局。可变字段只允许在自身构造器内直接赋值，构造器不能把尚在初始化的 `this` 作为值传出。构造后只读取字段，包括从默认值、数组元素和按值传递结果中读取；在这一范围内共享载体不会产生可观察的字段别名。构造后字段写入、byref 字段以及需要通用值复制或位置语义的用法保留源码诊断。JavaScript 调用者直接操作载体字段不属于该模块内 C# 值语义。

数值类型共用 Number/BigInt 不能证明 CLR 装箱类型相同。只有源码和值的静态来源能证明具体 CLR 类型时才折叠 is/as/类型模式；无法证明时拒绝精确判定，不添加隐藏装箱标记或按数值形状猜测类型。

## 7. 四类 lowering 路线

### 7.1 值擦除型 lowering

适用场景：

- 某个特性本质上可以被更简单的值组合替代；
- 用户真正依赖的是使用点行为，而不是 runtime 类型身份。

典型代表是 tuple。

tuple 在 Jazor 中应视为“可擦除的复合值”：

- 保位置语义
- 保目标视图 remap
- 保解构和比较结果
- 不保 CLR runtime 身份

### 7.2 协议模拟型 lowering

适用场景：

- 目标平台没有原生等价 runtime 机制；
- 但使用点行为仍然值得保留；
- 可以通过 caller/callee 双端一致协议保持行为闭环。

典型代表：

- `ref/out`
- 自定义 `Deconstruct`

这类 lowering 的重点不是“复刻底层模型”，而是定义一个清晰且内部一致的协议。

### 7.3 表达式闭包型 lowering

适用场景：

- 语义必须保留在表达式位置；
- 但正确实现它需要 statement 级能力；
- 或者需要先缓存再继续组合。

典型手法：

- `SequenceExpression`
- `ConditionalExpression`
- IIFE
- 局部 temp cache

典型场景：

- conditional access
- switch expression
- pattern matching 分支
- object initializer
- 带回写的调用表达式

### 7.4 宿主缝型 lowering

适用场景：

- 某个行为本质上不是纯 C# 语法问题，而是“外部 API 如何落到 JS”。

这类问题应优先落到：

- `Alias`
- `Inline`
- `Import`
- `Compile`

而不是散落在普通语义分支里。

## 8. 声明级对象模型路线

除了方法体内的表达式与语句 lowering，`Jazor.Compiler` 还必须对声明级对象模型做明确裁决。当前最关键的三类是：

- enum
- interface
- class inheritance
- record

### 8.1 record 的路线：结构化值对象，不保 nominal runtime identity

`record` 在当前编译器里应视为“结构化值对象声明”，而不是“语法更短的 class”。

这条路线的约束是：

- `record` 创建默认 lower 成对象字面量，而不是 `new Record(...)`
- `with` 表达式默认 lower 成对象 spread
- record 位置模式/属性模式默认按结构属性键匹配
- record 解构赋值默认按结构属性键展开，而不是依赖实例 `Deconstruct()` runtime protocol
- 模块层与成员层都不为 `record` 发射 runtime class 声明
- 模块根直接声明的非泛型结构化 record 可以使用模块内的静态方法、方法组和零初始化字段。方法与字段按 Roslyn 绑定符号分配独立的模块作用域名称，跨模块调用通过所属模块的导出方法访问。静态构造函数、字段初始化器和静态属性仍需要独立契约。
- 模块根直接声明的非泛型 record class（直接基类为 `object`）可以通过模块辅助函数执行非虚实例方法、方法组和无合成 backing field 的非虚计算 getter 和直接赋值的自定义 setter（可定义在同一属性上）。调用复用对象字面量接收者并保留求值顺序。接口分派、事件订阅、record struct、属性模式和初始化器、合成 backing field 仍需要各自的协议。
- `Description` / `ECMAScriptName` 之类命名配置只影响结构属性键或编译期名称，不会把 `record` 抬升回 nominal class 语义
- 普通 class 保留构造与初始化行为。仅描述 options、dictionary 或 callback 对象形状的声明应使用 record。`[Boundary]` 仅控制嵌套宿主的名称拼接
- 对象初始化器 `[key] = value` 和集合初始化器 `{ key, value }` 使用 Roslyn 选中的单参数索引器或双参数实例 `Add`。当键参数声明为 `string`、支持的数值类型或 `ECMAScript.Symbol` 时，动态键生成 JS 计算属性。普通成员、计算属性和 `[Spread]` 按源码顺序执行，每项先求键再求值，各执行一次；同名键由后写入的值覆盖。数值 `7` 和字符串 `"7"` 指向同一属性，Symbol 保留自身标识，`"__proto__"` 作为自有数据属性写入。

换句话说，`record` 保的是：

- 属性 shape
- 位置/属性匹配行为
- `with` 的非破坏性更新语义

而不保：

- `instanceof Record`
- 模块级/成员级 runtime class 声明
- 默认的 nominal runtime type identity

如果用户需要普通 class 的运行时语义，应显式写 `class`，而不是依赖“带名字的 record”“带配置特性的 record”或其他隐式升级路径。

这条 record 路线还需要明确三条操作性规则：

1. structural-lowered record 支持 `[Spread]` 语法糖：
   - 标记在 record 实例属性上时，含义是“把该成员 lower 后的对象形状 flatten 到当前外层对象”；
   - 若该成员可直接 lower 为 object literal，则内联展开；
   - 若不能直接 lower 为 object literal，则生成标准 JS spread `...expr`；
   - 这是一层通用 record structural sugar，不是 Vue 特例。

2. structural-lowered record 支持静态 `null` 省略优化：
   - 对主构造参数和 object initializer 成员，只要 Roslyn 能静态证明赋值值为 `null`，该成员就不生成；
   - 这条规则的目标是消除结构对象里的无意义字面量垃圾，而不是引入通用运行时 omit-null 协议；
   - 因此非静态、非字面量的 `null` 流值仍按普通成员保留。
   - `VueDictionary` 省略静态 `null` 的索引器或 `Add` 条目时，仍在原位置求值动态键，保留副作用和异常。

3. `ECMAScript.Vue.VueObject` / `VueObject<TProps>` 只是建立在 record structural lowering 之上的 authoring surface：
   - 编译器不应为它们再开一条 Vue-only lowering 分支；
   - `Props` / `Attrs` / `Dataset` / `Raw` 的 flatten 行为都应通过通用 `[Spread]` 路线获得；
   - `VueObject` 允许直接写字符串索引键，但这仍然应落到同一套 object-literal lowering；
   - 如果 `VueObject` 所需能力在一般 record 上不成立，应优先增强通用 structural lowering，而不是追加 Vue 特路。

它们不能再被视为“以后再看”的零散实现点，因为三者直接决定模块级输出模型是否自洽。

### 8.2 enum：编译期值域类型，运行时擦除为底层常量

enum 的路线应定义为：

- 默认不发射独立的 JS runtime declaration；
- 定义只作为编译期值域类型存在；
- 使用点统一降级为底层标量常量或标量表达式；
- enum typed local/field/parameter/return 在运行时都只是标量；
- 不提供 CLR enum runtime 身份；
- 不提供 reverse-map 风格的 JS 枚举对象。

也就是说，推荐模型不是“保一个模块级枚举对象再在运行时引用它”，而是：

- enum declaration -> compile-time only domain declaration
- enum member usage -> scalar literal / scalar expression
- enum typed runtime value -> scalar runtime value

这条路线的好处是：

- 与 tuple 一样，把重点放在使用点行为，而不是 runtime 身份；
- 与比较、赋值、`switch`、`default(enum)`、`Flags` 位运算等高频语义天然一致；
- 避免为了少量名字语义去伪造一个其实并不稳定的 runtime enum object；
- 让模块级对象模型更清晰，避免把声明级 artifact 和使用点语义混在一起。

需要额外写清楚的边界：

- `Flags` 只是 bitmask 值域，不是特殊 runtime 对象；
- `E.A`、显式/隐式到底层数值类型的转换、`default(E)`、nullable enum 的值语义，都应按底层标量处理；
- `typeof(E)`、反射、装箱身份、`System.Enum` 家族 API、按名字取值/格式化等能力，不应被默认视为仍然成立；
- 当前 `typeof(E)` 仅允许一个窄例外：当目标类型能稳定对应到 JavaScript 构造器或运行时宿主时，可以把它 lower 成“runtime type token”；这不是完整 CLR `System.Type` 反射对象，也不自动为 shaped carrier / structural lowering 类型建立 nominal type identity；
- 字符串插值在使用点读取枚举成员的名称和常量。普通枚举的默认格式与 `G` 优先显示名称；`[Flags]` 的 `G` 和所有枚举的 `F` 可以组合名称。无法完整表示时显示底层十进制值。同值别名可能返回其中任一声明名；
- `D` 按底层符号位输出十进制，`X` 按底层位宽补零并使用大写十六进制。四个格式符都接受小写，可空枚举的空值按空文本对齐。`[String]` 宿主枚举使用无格式插值输出 wire value；显式格式会在插值处报告诊断；
- 对于超出 JS `Number` 安全整数范围的底层枚举值，编译器不能继续假装“普通 number 就够了”；
- 这类场景必须二选一：
  - 升级到精确的 `BigInt` 枚举路线；
  - 或显式拒绝，直到存在稳定实现。

如果当前实现里仍然存在 `Object.freeze({...})` 式的枚举声明输出，它只能被视为过渡态，而不是长期路线本身。

### 8.3 CLR 内部 carrier：由静态适配签名隐式推导

Jazor.CLR 中的 `RuntimeModule.JDateTime`、`JTimeSpan`、`JQueue<T>` 等类型只是内部值 carrier。它们与对应 CLR 类型的关系已经由静态适配方法的强类型签名表达，不应再通过显式特性、平行注册表、名称猜测、隐藏 marker 或对象结构判别重复声明。

Generator 应使用 Roslyn 符号对齐 `[Jazor(...)]` 指向的 CLR member 与适配方法：实例 receiver、普通参数、构造结果和返回值中对应的类型位置共同给出 CLR 类型到内部 carrier 的映射。例如 `DateTime DateTime.Add(TimeSpan)` 对应 `JDateTime Add(JDateTime instance, JTimeSpan value)`，自然得到 `DateTime -> JDateTime` 与 `TimeSpan -> JTimeSpan`。

该映射只描述值的运行时承载方式：

- `is`、声明模式与 `as` 可以据此进行 nominal carrier 判别；
- CLR 成员仍按 Roslyn 已绑定 symbol 进入对应 Module 的 Alias / Inline / Import / Compile 路线；
- carrier constructor 不是映射 CLR 类型的 `typeof(T)` / `System.Type` token；
- 多个 CLR 类型可以在当前受支持语义范围内共享同一个 carrier，这不是映射冲突；
- 缺少可推导 carrier 时必须保留现有 native lowering 或显式失败，不能回退到同形对象检查。

### 8.4 interface：只作为契约，不发射 runtime artifact

interface 的路线应定义为：

- 一律不发射 JS runtime declaration；
- 一律不生成 JS interface object；
- 默认只作为编译期契约存在。

它在 compiler 中仍然可以参与两类事情：

1. 约束与合法性判断
2. 宿主语义投影与白名单/实现面查找

因此，interface 的正确理解不是“尚未支持输出”，而是：

- 它本来就不是主要输出 artifact；
- 它是 contract / projection seam。

这条路线同时解释了为什么：

- 某些 `IEnumerable<T>` / `IList<T>` / runtime host 接口能参与 lowering；
- 但 nested interface declaration 本身仍然不应被输出成 JS 声明。

默认模块投影会把嵌套的静态帮助类和更深层的运行时类展开成模块局部声明。类型引用、
构造调用和继承使用同一个 Roslyn 原始定义名计划，因此同名嵌套类型保持独立；现有宿主
仍可通过投影策略管理自己单独发射的类声明。类的泛型参数继续采用编译期擦除。

显式静态构造函数采用单线程的惰性初始化协议。普通运行时类在读取或写入静态字段、调用
静态属性或方法及创建实例时初始化。模块类在函数或属性访问器入口初始化；模块级字段储存
保持内部可见，以免直接读取 JS named export 绕过初始化。字段先统一取得默认值，首次使用时
按源码顺序运行字段初始化器，再运行显式构造函数。循环依赖可读取正在初始化的类型已有的
状态；失败缓存并重抛现有 JS 异常值。泛型存储、导出可变模块字段、异步或迭代器入口、
宿主管理的运行时类和普通 DLL 恢复投影中的显式静态构造函数仍在源码位置诊断。

### 8.5 继承：支持受控的 JS-compatible 子集，超出子集显式失败

普通派生构造器先求值实例初始化器，再求值 `super()` 参数，并在 `super()` 返回后写入
JavaScript 派生存储。源码基类构造链直接或经当前实例的私有源码方法分派到 override 时，
若 override 访问带初始化器的实例字段或属性，编译器在初始化器处报告诊断。可静态确认无引用的局部委托不会触发该诊断。
接收者别名、override 经其他方法访问存储，以及宿主或预编译基类的内部调用仍超出这一检测范围。派生主构造器的参数捕获及初始化继续走独立路径。

JavaScript 原生支持 `class extends`、`super(...)` 和 prototype dispatch。  
因此对于与 JS 语义足够接近的 C# class inheritance，compiler 的目标不应是永久拒绝，而应是支持一个清晰、受控的子集。

当前已经落地、并应视为正式路线一部分的子集是：

- 同一模块成员类之间的单继承，以及从已生成模块目录中直接导出的成员类继承；
- 显式标有 `[ECMAScript]` 的宿主类可作为基类。 `extends` 复用普通构造调用的全局或 ESM 构造器绑定。
  `super(...)` 直接传递绑定后的参数，基类的普通方法和属性沿用宿主名称，重写成员使用同一个原型槽。
- declaration emission 必须先基类、后派生类，即使源码书写顺序相反；
- `extends`；
- `: base(args)` -> `super(...)`。具名实参和主构造函数的基类实参复用普通构造调用的 Roslyn 绑定。实参按书写顺序求值，按形参位置传递，主构造函数的参数在 `super` 前从参数槽读取。
- 派生类未显式声明构造函数时，合成 `super(...)` 保留基类链。选中带 `params` 数组的基类构造函数时，合成调用传递前置参数的默认值和空数组；
- `base.Method(...)` -> `super.Method(...)`；
- `base.Property` / `base.Property = value` -> `super.Property` / `super.Property = value`；
- `base.Method` 方法组引用可通过局部 forwarder 保留“调用基类实现”的语义；
- override 后的普通实例方法沿 JS prototype dispatch 运行。
- 抽象实例方法和属性只声明调用契约。方法调用、方法组和属性访问沿用引入该成员的基类名称或重载标识。抽象声明不生成方法体、访问器或存储字段。只重写一个访问器时，派生属性通过 `super` 转发另一侧已有的实现；普通索引器的两个访问器分别沿各自的重写链分派。

当前必须继续显式拒绝的路径是：

- 有实例字段或属性初始化器的派生类 `this(...)` 构造函数链，诊断定位到源码中的初始化器。CLR 在求值终点构造器的 `base(...)` 实参前就执行派生字段和属性初始化。基类构造函数调用虚方法时，覆盖方法也能读取这些已初始化的值。JavaScript 直到 `super(...)` 返回后才安装派生类字段，基类调用覆盖方法时甚至可能缺少派生类的私有字段。仅提前计算初始化值无法保留该行为；
- 缺少生成模块目录绑定或 ECMAScript 宿主构造器绑定的外部基类；
- 需要独立导入工厂或 CLR 引用参数协议的宿主基类构造器；
- 任何仍依赖 CLR 运行时身份或 metadata shape 的继承相关语义。

这里要特别记录一个实现约束：

- 只要 `base` receiver 还没有独立 lowering，绝不能把它复用成 `this`。

原因是当前实例引用 lowering 默认天然偏向 `this` 语义。  
如果在 `base` 路径上偷用同一路径，会把“调用基类实现”静默降级成“调用当前覆盖后的实现”，这是错误语义。

同时也要区分成员种类：

- base method / accessor 与 JS prototype 语义相近，可以走 `super`；
- 同模块 `base.Field` 按 Roslyn 绑定使用实例上的字段槽。隐藏字段用按声明符号生成的名称隔离，
  protected 字段用派生类可访问的同类槽；private 字段继续走现有私有存储。
- 派生字段的 C# 名称与基类的公开或内部 JavaScript 成员键冲突时，派生字段使用按声明生成的独立槽。
  普通库恢复编译使用同一规则解析字段引用。若基类的实例字段会遮蔽派生属性或普通方法，
  则在派生成员处报告冲突，保留基类已有的字段键。
- 编译器无法确认字段的声明归属时显式失败并定位到整个字段引用。

需要明确排除或单独设计的内容：

- 多继承
- interface runtime emission
- 元数据声明的事件及未接入运行时协议的宿主事件
- 依赖 CLR 元数据身份的 abstract/runtime 检查
- 与 JS 无直接对位的可见性或运行时约束

最重要的一条工程规则是：

- 在继承模型没有真正接通前，不能静默擦除继承。

也就是说，如果某个成员类声明了非 `object` 基类，但当前场景不在上述已支持子集内，就必须直接失败，而不是生成 `superClass: null`、省略 `super(...)`、或者把 `base` 悄悄变成 `this` 的错误 class shape。

静态字段式事件由声明方持有独立订阅列表。模块事件使用模块局部列表和稳定命名的 add/remove 导出，运行时类事件使用声明类拥有的私有静态列表。跨模块订阅通过现有模块目录导入声明方的访问器。触发事件时捕获当前订阅列表，以保持重复订阅、最后一次匹配移除和回调修改订阅时的 CLR 行为。事件声明初始值、事件存储直接赋值、泛型类的静态事件和按引用的委托签名会报告源码诊断。

自定义事件下降为普通的 accessor body，并保持 handler 的接收者和调用列表身份。虚事件与 override 共享基声明的 add/remove 槽，`base` 则显式调用父类访问器。字段式事件的私有列表和读取快照仍归各自声明所有。抽象事件只保留分派槽，由具体类的字段式或自定义访问器实现。当前模块的源接口使用稳定命名的转发槽，显式实现可直接占用接口槽。

委托的 `+` / `-` 以及相应的复合赋值使用同一调用列表协议。组合保留顺序，移除选取最后一个连续匹配子序列，空列表返回 `null`。事件快照、组合结果和自定义访问器转发保留 callback/receiver 对。相同具体委托类型的相等运算逐项比较 callback/receiver，保留左右求值顺序。擦除具体类型的委托只支持与编译期空值比较。

### 8.6 成员类构造函数重载：单 `constructor` + 稳定 helper + selector 分派

成员类构造函数重载不能照搬普通方法重载路线。  
原因不是“签名 hash 不够”，而是 JavaScript class runtime shape 只允许一个真实 `constructor`。

因此当前正式路线应定义为：

- 运行时始终只发射一个真实 `constructor`；
- 每个 C# 实例构造函数 body 下降为一个稳定命名的 helper method，例如 `$ctor_<hash>`；
- 真实 `constructor` 负责分派，不直接承载多套 body；
- Jazor 编译出来的 `new C(...)` / `super(...)` 在需要重载分派时把已绑定构造函数的 `$ctor_<hash>` 作为第一个内部 selector 参数传入；
- 真实 `constructor` 只按 selector 分派，不保留 `arguments.length` fallback；
- optional parameter 的省略值在命中分支后按该 overload 自身的默认值补齐；
- `this(...)` 按 Roslyn 选定的构造函数和源码实参顺序逐段求值，到达链末端后只执行一次基类调用或字段初始化，再逆序运行各构造函数体；
- `in` 重载参数允许传递临时值或受支持的实时位置；
- `ref/out/in` 重载通过实时访问器保留局部变量、参数、字段和数组元素的存储身份，写入立即可见，包括泄露到异常路径的写入。字段 receiver 和数组索引各求值一次。持久引用仍需独立的位置协议；
- 数组 `params` 使用 Roslyn 已绑定的单个参数槽，保留显式数组、展开和空数组形式；
- 对派生类，每个分支各自先执行对应的 `super(...)`，再进入 helper body；
- helper / dispatcher 的插入位置保持稳定，跟随源码中第一处显式构造函数的位置，不额外把构造函数重排到 class 顶部。

这条路线支持的子集必须收紧为：

- overload 集合按 Roslyn 已绑定的构造函数符号确定目标 helper；
- 同 arity 重载和 optional parameter 区间重叠允许存在，因为选择发生在 C# 绑定阶段；
- 没有 selector 的外部直接 `new C(...)` 不属于成员类构造函数重载协议，运行时应命中“No matching constructor overload”失败路径。

当前必须继续显式拒绝的路径是：

- `ref readonly` 或非数组 `params` 参与的构造函数重载分派，诊断定位到具体形参。不支持的 `ref/out/in` 存储位置诊断定位到调用实参；
- 依赖 CLR 引用参数、独立工厂或缺少绑定的外部基类构造函数。

这条设计的重点不是“尽量像手写 JS”，而是：

- 单一 JS class runtime shape 保持合法；
- 调用点 observable 的 overload 选择结果保持确定；
- 默认值补齐、`super(...)` 调用、body 执行顺序保持稳定；
- helper 名称和 class element 顺序保持确定性，不受遍历偶然性影响。

单一显式成员类构造函数的 `ref/out` 不属于上述 overload-dispatch 边界。JavaScript
constructor 不能返回普通方法使用的 `[return, ref/out...]` 协议数组，否则对象会替换
`this`；因此这一个可组合子集在 constructor 末尾接收 compiler-owned sink array，并在每个
`return` 与正常落点将 writable 参数写入 sink。调用点先保存实例、再把 sink 槽位写回原始
目标，最后产生实例值。编译器生成的 `base(...)` 初始化器直接传递实时位置，单一构造函数在该调用路径不接收 sink。外部或 mapped 构造函数没有该双端协议，仍必须明确失败。

### 8.7 源码运算符

普通运行时 class 的静态二元、一元以及隐式和显式转换运算符复用静态方法体生成。调用遵循 Roslyn 选定的符号，完整签名决定稳定的内部方法名。映射的宿主运算符继续沿用白名单路径。引用类型的可空注解擦除，传入的 null 仍由作者的方法体处理。已映射值类型的一元和二元 lifted 运算先单次求值全部操作数，再根据 nullable 分支调用映射。白名单允许的 BigInteger 运算也走该分支，避免 JavaScript 将 null 转成数值或抛出类型错误。源码值类型的 lifted 运算符仍需要值类型运行时语义。
静态更新与复合赋值复用现有左值读写路径，缓存有副作用的 receiver 与 index。复合赋值按绑定结果执行支持的前置及回写转换。已映射的 lifted 更新和恒等转换的 lifted 复合赋值仍按左值协议写回 null。实例更新与实例复合赋值声明保留源码位置诊断。
条件测试直接调用绑定的 true 运算符。源码布尔短路运算符先保存左值，&& 调用 false，|| 调用 true，只在相应测试未命中时求值右侧并调用绑定的 & 或 |。
普通类库恢复复用相同的绑定运算符槽，扫描使用点时把实际选定的运算符及回写转换纳入依赖闭包。

私有静态单类型参数模块方法可在直接调用时获得 `default(T)` 工厂。调用端复用具体类型的默认值规则，方法体只在实际求值时创建默认值。私有帮助方法可在转发同一个类型参数时传递工厂。公开方法、方法组和无法确定具体类型的调用仍报告源码诊断。引用类型约束和 `default(T?)` 已能确定为 null，无需工厂。 `new T()` 继续要求作者传入强类型工厂。

## 9. `ref/out` 的路线定义

`ref/out` 在 `Jazor.Compiler` 中不应被定义为“地址语义复刻”，而应被定义为“调用协议模拟”。

核心原则：

- callee 端负责把返回值和回写值打包；
- caller 端负责按稳定槽位解包并回写；
- 整个调用仍然可以参与外层表达式组合；
- 内部协议可以 synthetic，但必须全链路一致。

这里要保的是：

- 实参求值顺序
- `ref` 初值传入
- `out` 结果回写
- 回写发生在调用之后、后续消费之前

不保的是：

- CLR 地址语义本体
- 引用存储模型本体

具名实参不是 JavaScript 的直接语法对位。Roslyn 已在每个 `IArgumentOperation.Parameter`
上给出目标形参；当源码顺序与参数序不一致时，lowering 必须先按源码顺序缓存所有实参，
再按参数序把缓存传给调用或构造。缓存必须嵌在首个 JavaScript 实参位置，以保持 instance
receiver 先求值；省略的尾部默认参数不应被物化，位于已提供后续实参之前的默认值则必须占位。

## 10. tuple 的路线定义

tuple 在 `Jazor.Compiler` 中不应被定义为“runtime tuple 模拟”，而应被定义为“值擦除型 lowering”。

核心原则：

- tuple 视图按使用点和目标位置映射；
- tuple projection 可以重构对象形状；
- tuple compare 可以递归展开为逐槽位比较；
- tuple deconstruct 可以拆成赋值序列；
- 复杂源值宁可缓存一次，也不能重复求值。

这里要保的是：

- 位置语义
- 目标字段名落地
- 解构结果
- 比较结果

不保的是：

- `System.ValueTuple` runtime 身份
- 反射形态
- CLR 布局与装箱细节

## 11. synthetic node 与 synthetic semantics 的边界

### 10.1 synthetic node 是允许且必要的

为了正确 lowering，编译器可以并且应该引入大量 synthetic 节点，例如：

- temp identifier
- synthetic catch 参数
- IIFE
- sequence 包装
- packed return array
- tuple/cache helper

### 10.2 synthetic user-facing semantics 不允许

虽然 synthetic node 可以很多，但不应引入模糊或偷偷改变用户边界的 synthetic semantics。

允许的事情：

- 为了正确求值而插 temp
- 为了表达式位置而包 IIFE
- 为了 `ref/out` 协议而返回数组

不允许的事情：

- unsupported external member 假装可以普通访问
- unsupported runtime host 假装可以普通调用
- 通过静默 fallback 发明一套看似合理但未经声明的用户可见语义

## 12. `WhiteList` 与 `Compile` 的分工

### 11.1 `WhiteList` 绑定的是宿主语义声明，不是字符串替换

`WhiteList` 的本质不是“映射表文本替换”，而是 compiler 与宿主语义之间的正式缝。

匹配应围绕下面这些东西展开：

- `OriginalDefinition`
- override / reduced extension 链
- structural generic matching
- API 家族，而非单个偶然的绑定实例

### 11.2 `Compile` 是高阶出口，不是兜底补丁

`Compile` 的地位应高于传统 `Alias/Inline/Import`。

推荐理解是：

- `Alias`: 简单名字映射
- `Inline`: 局部、稳定、可模板化的表达式替换
- `Import`: 外部 helper/module 接缝
- `Compile`: 需要 AST 级决策、上下文参与、局部协议或复杂结构构造的宿主语义出口

但这里有一条额外边界：`Compile` 仍然是基础宿主绑定映射的 producer-side 出口，不应被外部库 authoring sugar 滥用。像 Vue `H(component, child)` 这种建立在公开 overload contract 上的 authoring 便利，应优先落到 compiler 内部 intrinsic / lowering 识别，而不是再让外部库用 `[Jazor]` / `Op.Compile` 声明一套语法糖协议。

如果某个宿主能力继续停留在 `Inline` 会导致：

- AST 结构脆弱
- sourcemap 难以维持
- 调试体验变差
- 规则组合性下降

那么它就应该升级到 `Compile`。

## 13. 作用域与命名模型

### 12.1 作用域按 JS 发射规则重建

`Jazor.Compiler` 不是在保留 C# 原树结构，而是在按 JS 发射规则重建作用域。

关键对象：

- `SenseArgument`
- `EmissionScopeContext`
- `UniqueNameSession`
- `ScopeSite`
- `LoweringSite`

这些设施共同表达的不是“当前语法在哪”，而是：

- 当前 lowering 属于哪个作用域；
- 当前 temp 应该落在什么边界内；
- 当前名字是否会与其它 lowering 位点冲突。

### 12.2 稳定命名依赖语义位点，而非访问顺序

lowering 名称不应依赖遍历顺序、递增计数器或偶然上下文。

稳定命名应由三部分共同决定：

- lowering owner 的语义身份
- 当前 emission scope
- 当前 lowering site

因此临时名不是“为了测试方便造出来的字符串”，而是 compiler 确定性的一部分。

### 12.3 import alias 稳定性是模块契约

模块级导入状态应在整个模块转换过程中共享。

这样可以保证：

- 同一外部符号在不同成员中得到同一本地名；
- 名称冲突时 alias 分配稳定；
- import dedupe 和排序稳定；
- 输出不因访问顺序不同而抖动。

## 14. “不向上遍历”的真实含义

`Jazor.Compiler` 的主原则应是：

- 默认通过 `SenseArgument` 显式传递语义上下文；
- 禁止依赖父链做隐式语义控制流；
- 允许少量局部、封闭、纯结构性的父节点查询。

也就是说，这条规则是工程纪律，不是形式洁癖。

允许的例外应满足：

- 只读取局部结构信息；
- 不把父链当作隐式业务规则系统；
- 不把重要语义判定偷偷转移到 `operation.Parent` 链上。

## 15. sourcemap 与 source-origin 的定位

### 14.1 source-origin 是 lowering 产物的一部分

“这个节点来自哪里”不是 emit 末端再猜出来的，而是在 lowering 时显式附着到 AST 节点上。

因此：

- lowering 不只是产出 AST shape；
- lowering 同时产出调试锚点。

### 14.2 sourcemap 服务源观察点，不服务还原 lowered 细节

sourcemap 的目标不是隐藏 lowering，也不是把 synthetic 节点伪装成原生存在。

它服务的是：

- 源级调试体验
- 断点与观察点对齐
- “这个生成位置应该归属于哪个真实源语义”的判断

因此：

- synthetic node 可以存在；
- synthetic origin 不应污染真实源锚点；
- child origin 应优先于 parent origin；
- 降级后的内部细节不要求被完整还原为源结构。

## 16. Optimizer 的边界

`Optimizer` 只能做语义保守的清理，不能承担主语义修复责任。

这意味着：

- 关键行为必须在 lowering 阶段定对；
- optimizer 只能做可证明安全的局部整理；
- 不能指望 optimizer 去补 `SemanticWalker` 的语义债。

换句话说，`Optimizer` 不是第二套编译器。

## 17. 直接构 AST 是主路

主 lowering 路径应坚持直接构造目标 AST。

Parser 可以存在，但只能作为少数受控语法孤岛的工具，例如：

- import declaration/specifier 语法片段
- inline template 的局部实例化

它不应成为主编译策略。否则：

- 语义约束会后移；
- AST 结构控制会减弱；
- deterministic 和 sourcemap 维护成本会上升。

## 18. 新增能力时的决策树

先看具体用法。已经支持的普通写法出现错值、重复求值或副作用顺序变化，应优先修复。扩展语言支持时，从组件、宿主 API 或导入类库中确实受阻的调用出发。如果现有写法能自然表达需求，而支持特殊形式需要另建运行时协议，保留使用点诊断即可。

明确排除一种写法时，在引入该语义的表达式或声明处说明缺少的行为，有可行替代时给出具体写法。回归应检查源码文件、范围和消息，并在设计时验证修改后的代码能清除该诊断。Jolt 编辑器与构建共用同一转换逻辑。

决定扩展后，再判断实现应落在哪一层：

1. 它是在扩展输入域，还是在扩展已有输入域中的 lowering？
2. 它是用户代码合法性问题，还是宿主映射问题？
3. 它是模块/类型 shape 问题，还是方法体内语义问题？
4. 它是否要求真实 runtime 结构，还是可擦除？
5. 它是否需要 caller/callee 协议模拟？
6. 它是否必须保持表达式位置？
7. 它是否可能导致重复求值或副作用次数变化？
8. 它是否应该进入 `Compile`，而不是继续停留在 `Inline`？
9. 它是否会破坏稳定命名、稳定导入或 sourcemap 锚点？
10. 如果不支持，是否应该明确失败，而不是静默 fallback？

根据回答落点应大致是：

- 输入域与前置约束：`Analyzer`
- 宿主语义声明：`WhiteList` / `Compile`
- 模块级结构：`AstConverter`
- 方法体语义：`SemanticWalker`
- 后处理的小幅清理：`Optimizer`

## 19. 未来改动的检查清单

在提交任何 compiler 语义改动前，至少应追问下面这些问题：

- 这个改动保住了求值顺序吗？
- 这个改动会增加或减少副作用次数吗？
- 这个改动是否引入了新的隐式 fallback？
- 这个改动是否把应失败的场景错误地放宽了？
- 这个改动是否把应允许的 erased 场景错误地收紧了？
- 这个改动是否需要稳定 temp，但目前名字依赖遍历顺序？
- 这个改动是否把复杂宿主语义错误地塞进了 `Inline`？
- 这个改动是否破坏了 import alias 的模块级一致性？
- 这个改动是否插入了 synthetic node，但没有处理 source-origin？
- 这个改动是否把应由 lowering 负责的工作推给了 optimizer？
- 这个改动是否又把 enum 推回成 runtime declaration/object，而不是编译期值域类型？
- 这个改动是否把 interface 错误地推成了 runtime artifact？
- 这个改动是否在继承未打通时静默擦除了 `extends` / `super` 语义？

## 20. 非目标

下列目标不应被误认为当前 compiler 的核心追求：

- 完整 CLR runtime 模拟
- 任意 C# 语法的无条件支持
- 最少 AST 节点数
- 看起来最像人手写的 JavaScript
- 通过 parser 驱动主转换流程
- 通过静默 fallback 提升表面兼容率

## 21. 一句话总纲

`Jazor.Compiler` 的核心路线可以压缩成一句话：

在受控输入域内，优先保证使用点可观察行为、宿主语义边界和发射确定性；当完整 runtime 结构不值得保留时，允许擦除或协议模拟，但不允许静默伪造用户可见语义。

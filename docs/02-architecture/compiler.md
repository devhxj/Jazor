# 编译器架构

> 适用范围：`Jazor.Compiler`、`Jazor.CLR`、`Jazor.Analyzer` 及相关生成器的协作边界。

## 定位

`Jazor.Compiler` 在受控输入域内完成 Roslyn `IOperation` 到 Acornima ESTree 的转换，并在已声明的宿主能力范围内保持使用点的可观察行为。通用 CLR 运行时属于浏览器侧范围之外的模型。

完整运行时结构进入高成本或语义受限场景时，编译器按以下顺序维护语义：求值顺序、副作用次数、最终结果、使用点行为、运行时结构身份。稳定临时变量、`SequenceExpression` 和 IIFE 承担保真职责；原始 JavaScript 仅通过已声明的宿主映射进入产物。

宿主 erased union 的 `Value` 保持分支原值；`AsX` 根据 Roslyn 中的投影返回类型与声明分支生成运行时判别，不匹配返回 null，接收者保持单次求值。嵌套 union 递归展开标量域，数组只判别数组身份，元素类型维持擦除契约。有限字符串枚举使用声明的 wire value；唯一对象分支可在闭合值域内与标量/数组/有名 runtime 类区分。无法区分的对象分支或需要精确标签的可赋值分支在使用点明确失败，不通过对象形状猜测。显式 host/whitelist/Inline 映射优先；开放泛型投影仍为编译期注解。作者输入简写与属性提示由绑定维护期生成。

## 分层职责

| 组件 | 职责 |
| --- | --- |
| `Jazor.Analyzer` | 尽早诊断缺少支持映射的外部类型、成员和已知不合法的使用方式 |
| `AstConverter` | 处理模块、类型、成员、导出和模块级 AST |
| `SemanticWalker` | 处理方法体、表达式、控制流、模式匹配、引用与宿主成员调用 |
| `WhiteList` | 消费由宿主映射生成的 `Alias`、`Inline`、`Import` 和 `Compile` 规则 |
| `Jazor.Compiler.Generator` | 从声明的映射生成白名单和复杂 lowering 注册 |
| `Jazor.CLR` | 为可支持的 CLR API 提供 C# 声明与 JavaScript 实现 |

## 宿主映射

外部 API 通过显式 `[Jazor(Op.*)]` 映射进入运行时。`Jazor.CLR` 与 ECMAScript 绑定声明可用能力，生成器据此产出可消费的白名单。

| 映射 | 适用场景 |
| --- | --- |
| `Alias` | 稳定的符号名称映射 |
| `Inline` | 简短、无复杂控制流的表达式模板 |
| `Import` | 可复用 helper 或模块级依赖 |
| `Compile` | 需要上下文、协议或 AST 级构造的复杂语义 |

`Compile` 声明失败表示该宿主能力已认领且当前 lowering 缺少实现，诊断在该调用点结束处理。白名单 key 保留作者声明或 Roslyn 原始定义生成的规范形式，写入时保持原样。

## 支持边界

- 普通源码类型无需 `[ECMAScript]` 许可。编译器沿入口的源码依赖收集普通辅助类型，并生成必要的类实现；其他模块继续通过已有产物与导入契约引用。没有实现或映射的外部 CLR 成员仍在运行时敏感使用点失败。
- 普通 DLL 按实际使用点使用当前 TFM/RID 已解析的实现资产，无需额外配置。`OrdinaryLibraryImportPlan` 用进程内 ILSpy 恢复，在独立 Roslyn compilation 中结构匹配原始符号、计算成员闭包，经现有 Compiler 生成共享模块与恢复源码映射；消费者绑定保持不变。缓存按 compilation 复用，无跨进程持久化恢复缓存。精确范围见[类库导入](../03-guides/dotnet-library-import.md)。
- 普通辅助 class 的实现归属一个模块。多个生成模块共享同一个 class 时，必须经已有模块导出共享实现；编译器明确拒绝重复物化，以免拆分静态状态和运行时类型身份。
- `class` 的默认模型保留构造和实例行为，`record` / `readonly record struct` 使用结构化对象模型。宿主绑定用 `[Boundary]` 明确指定嵌套类型名向外拼接的终点。可变 record struct 的隐式复制和可执行 record 构造协议明确拒绝。宿主 union 等特殊值协议继续按明确声明处理。
- Analyzer 以编译根及其源码依赖确定分析范围，覆盖未标注的前端辅助类型，同时避免将无关后端实现纳入前端规则；擦除位置的具体外部类型仍保留更早、更严格的诊断。
- 泛型参数和数组元素类型通常是擦除的编译期注释；只有其具体运行时语义被直接物化或访问时才要求支持。
- `tuple`、枚举和接口按已定义的擦除或协议规则降低，不生成 CLR 风格运行时对象。
- 继承、构造函数重载、`ref/out`、解构等能力只支持已端到端实现的子集；未实现的协议必须明确报错。
- 同一发射模块内的 C# 扩展块方法和属性访问器按 Roslyn 绑定生成静态辅助函数。实例接收者作为第一个实参，属性复合写入会保存接收者并按 getter、右侧表达式、setter 的顺序执行。扩展方法组在委托创建时捕获接收者。按引用传递的扩展接收者以及跨模块调用需要额外协议。
- 同步 `foreach` 可通过同一模块生成的普通类调用 Roslyn 绑定的无参实例 `GetEnumerator`、`MoveNext` 和按值读取的 `Current`。集合只求值一次，每次迭代都独立绑定变量，最后通过与 `using` 共用的 `IDisposable` 槽清理实际游标类型。普通类的游标纳入此支持范围。接口枚举、结构体游标、扩展获取方法、按引用读取、需要运行时元素转换（如向下转换或装箱）的模式需要各自的协议。异步类游标按绑定的 `GetAsyncEnumerator`、`MoveNextAsync`、`Current` 和异步释放方法执行。编译器只等待受支持的 Task 或 ValueTask，带取消令牌的获取方法和自定义 awaiter 仍受限。
- `foreach (var (a, b) in values)` 支持普通类的实例 `Deconstruct` 和 Roslyn 选中的扩展方法。每轮先解构，再进入循环体。嵌套解构从左到右执行，全弃元仍调用方法，闭包捕获当轮的变量。位置 record、元组和字典条目可以嵌套。受支持的标量源码 struct 也可使用实例 `Deconstruct`。需要数值转换的自定义解构槽位在循环头给出诊断。
- 解构声明和解构赋值按 Roslyn 的重载选择调用静态扩展方法，接收者作为第一个实参，可为 `null`。经典扩展方法的实现可以来自源码辅助类、模块导入和已恢复的普通 DLL。同一发射模块内的扩展块也可提供 `Deconstruct`。赋值时先求值左侧接收者和索引，再求值右侧并解构，最后从左到右写回。把赋值表达式用作值时，结果元组保留所有输出，包括弃元。需要数值或自定义转换时，可先用 `var` 解构，再显式转换。
- 模块级导入、临时名和源映射来源属于编译器契约，输出必须可重复。
- 整数运算和转换按 Roslyn 绑定的位宽与 checked 上下文降低，数组与模块字段保留默认值。模式 switch 中跨函数边界不安全的控制流保留为原函数内的结构化 switch。缺失的动态、内存、引用、接口分派、构造和异步/枚举协议在实际使用点诊断；数值 carrier 不充当 CLR 装箱身份。

## 权威实现资料

实现路线、保真优先级和扩展判据位于 [Jazor.Compiler 实现原则](../../src/Jazor.Compiler/ImplementationPrinciples.md)。项目级 API 与测试入口见 [Jazor.Compiler README](../../src/Jazor.Compiler/README.md) 和 [Jazor.CompilerTest README](../../src/Jazor.CompilerTest/README.md)。

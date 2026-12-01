# 编译器议题与支持边界

本页按语言能力索引当前跟踪的议题。每行记录可用用法和已知限制。后续扩展依据实际使用场景取舍。议题讨论与状态以 GitHub 为准，编译器契约以[实现原则](../../src/Jazor.Compiler/ImplementationPrinciples.md)和[编译器回归说明](../../src/Jazor.CompilerTest/README.md)为准。

标为「暂缓」的议题已有语言复现，但本次复盘尚未发现受阻的组件、宿主 API 或导入库。有具体调用受阻时，再按该调用需要的语义评估。已确认生成结果错误的用法优先修复。

## 控制流与插值

| 议题 | 当前契约 |
| --- | --- |
| [#11](https://github.com/devhxj/Jazor/issues/11) 普通 `goto` | 同一代码块内的标签支持前跳、回跳和从嵌套块跳出，离开 `try` 时执行 `finally`。需要跨段保留的局部声明、块级 `using`、局部函数仍有源码诊断。跨分派区的 `break` 保留外层 switch 目标。 |
| [#12](https://github.com/devhxj/Jazor/issues/12) `goto case/default` | 常量 switch 可在绑定的节之间跳转，保留输入单次求值和清理顺序，跨分派循环的 `break` 和 `continue` 指向原循环。模式 switch 和跨节局部变量保持诊断。 |
| [#14](https://github.com/devhxj/Jazor/issues/14) 自定义插值 handler | 按值类 handler 和源码闭包中的无状态普通结构体 handler 按绑定顺序构造并调用 Append，支持普通方法调用的接收者与前序实参、构造器 `out bool` 和布尔 Append 短路。嵌套无状态 handler、前序实参与格式化表达式的隐式转换保留各自的求值顺序。有状态结构体、引用参数及特殊调用位置的依赖仍受限。 |
| [#91](https://github.com/devhxj/Jazor/issues/91)、[#92](https://github.com/devhxj/Jazor/issues/92) 模式 switch | 嵌套分支中的 `break` 退出绑定的 switch。先测试非默认分支；写在前面的 `default` 仅在其他分支均未命中时执行。 |
| [#101](https://github.com/devhxj/Jazor/issues/101) 枚举插值 | 从成员常量取得名称，支持标志组合、未知值、可空值、对齐及 G/F/D/X 格式。枚举仍使用擦除后的底层值，字符串枚举使用 wire 值。 |

相关回归见[标签与 switch 跳转](../../src/Jazor.CompilerTest/AstConverterSwitchTransferTests.cs)和[插值 handler](../../src/Jazor.CompilerTest/AstConverterInterpolatedHandlerTests.cs)。

## 类、构造器与值类型

| 议题 | 当前契约 |
| --- | --- |
| [#28](https://github.com/devhxj/Jazor/issues/28) 闭合泛型的静态状态 | 暂缓。擦除类型实参后，`G<int>` 和 `G<string>` 会共用同一静态字段。分别存储并初始化这些字段，需要让不同模块能识别同一个闭合类型。 |
| [#43](https://github.com/devhxj/Jazor/issues/43) `this(...)` | 按 Roslyn 绑定的目标依次求值 `this` 链，到达终点后只调用一次基类构造器，再逆序执行各构造器体。派生类型的 `this(...)` 链含实例初始化器时在源码处诊断。普通派生构造器先求值初始化器，再求值基类实参。基类构造器直接或经目标固定的源码方法调用当前实例的重写成员时，若重写成员访问派生初始化存储，在初始化器处诊断。属性读取检查 getter，简单赋值检查 setter，读改写检查两者。即使在 lambda 或局部函数中也会检查可能的调用；未被引用的局部委托可安全声明。检查也会沿未重赋值、未逃逸的局部别名链追溯到 `this`，例如 `var first = this; var second = first; second.Read();`。无法证明指向当前实例的别名、动态分派的中间调用和不透明的外部基类仍可能观察到不同的状态。 |
| [#45](https://github.com/devhxj/Jazor/issues/45) 基类初始化器的 `ref/out` | 单个或重载的已生成基类构造器可直接接收同一 `ref/out` 位置，构造器和调用方能立即看到写入，异常也保留已发生的写入。 |
| [#46](https://github.com/devhxj/Jazor/issues/46) 构造重载的 `ref` | 按绑定符号选择 `ref` 重载，保留局部、参数、字段和数组元素的位置别名。接收者和索引只求值一次，空接收者或越界会在求值后续实参前失败。 |
| [#47](https://github.com/devhxj/Jazor/issues/47) 构造重载的 `out` | `out` 重载通过同一可写位置传参，写入对别名立即可见。可省略的形参保留默认值，跨模块调用按生成方的构造器选择符分派。持久引用与 `ref-return` 位置仍受限。 |
| [#48](https://github.com/devhxj/Jazor/issues/48) 构造重载的 `in` | 支持绑定到只读实时位置的 `in` 参数，以及按值表达式产生的临时值，两种形式均可用于重载 `new` 和受支持的 `base` 调用。 |
| [#49](https://github.com/devhxj/Jazor/issues/49) 构造重载的 `params` | 支持数组型 `params` 的空、展开和显式数组调用，保留显式数组身份。非数组 `params` 在形参处诊断。 |
| [#50](https://github.com/devhxj/Jazor/issues/50) `base` 字段 | 源码与恢复编译的基类字段按声明符号定位实例存储，被派生同名字段隐藏时各自保留值。会遮蔽派生访问器或方法的布局在声明处诊断。 |
| [#51](https://github.com/devhxj/Jazor/issues/51) 跨模块继承 | 可继承生成模块直接导出的类，以及能绑定到全局或 ESM 构造器的 `[ECMAScript]` 宿主类。宿主 `super(...)` 使用实参本身，并按宿主名称分派重写方法。宿主引用参数及独立工厂仍受限。 |
| [#52](https://github.com/devhxj/Jazor/issues/52) 显式静态构造器 | 受支持的模块和类首次使用时初始化，字段先取得默认值，再执行字段初始化器和构造器。初始化失败缓存重抛。泛型、模块可变字段的直接导出和部分宿主投影仍受限。 |
| [#53](https://github.com/devhxj/Jazor/issues/53) 嵌套静态辅助类 | 模块可按符号发射嵌套源码辅助类，保留各类型的绑定和状态。 |
| [#54](https://github.com/devhxj/Jazor/issues/54) 嵌套运行时类 | 支持稳定地发射源码嵌套类并绑定构造调用和基类，宿主可以另行决定投影位置。 |
| [#55](https://github.com/devhxj/Jazor/issues/55) 普通 struct | 支持只含不可变标量状态的普通源码 `struct`，包括显式构造、零初始化、按值使用和实例解构。仅有标量字段的布局也可在构造器中写入、构造后读取。构造后的字段变更、装箱与一般嵌套可变布局仍受限。模块内绑定到单类型参数静态方法的闭合调用和方法组可诊断源码标量结构的装箱，包括公开方法和同参数转发。若方法直接返回 lambda、返回条件表达式中的 lambda，或沿同一块内可直接追溯的局部声明与赋值返回委托，闭合调用也会检查其中的装箱。若返回委托的局部变量来自多个分支，编译器沿可能的局部赋值检查装箱。外部开放调用和无法追溯到局部委托绑定的路径仍可能让两次装箱共享对象身份。 |
| [#56](https://github.com/devhxj/Jazor/issues/56) `ref struct` | 无 byref 字段的标量 `ref struct` 支持构造、`default` 和按值使用。不可变状态及只在构造器内写入的字段布局沿用普通 `struct` 的值语义，逃逸由 Roslyn 校验。byref 字段和持久引用在源码处诊断。 |

#43 和 #55 的已复现路径保留源码诊断。#43 的基类构造器经私有方法调用派生重写，CLR 读到字段值 `7`，原生成代码在派生私有字段就绪前读取它，抛出 `TypeError`。#55 的委托对同一结构体执行两次装箱，CLR 的 `ReferenceEquals` 返回 `false`，原生成代码返回 `true`。后续按可复现的错误路径修复，完整模拟 CLR 构造与装箱协议暂缓。

相关回归见[构造器引用参数](../../src/Jazor.CompilerTest/AstConverterConstructorRefOutScenarioTests.cs)与[源码值类型](../../src/Jazor.CompilerTest/ReadonlySourceStructTests.cs)。

## 接口分派

| 议题 | 当前契约 |
| --- | --- |
| [#76](https://github.com/devhxj/Jazor/issues/76) 显式接口实现 | 暂缓通用分派。派生类可以显式重新实现基类已实现的接口成员。通过接口调用时必须选中派生类的实现，直接按成员名调用可能误选基类的公开成员。`await using` 已支持绑定到显式 `IAsyncDisposable.DisposeAsync`，见[枚举与资源释放](#枚举与资源释放)。 |
| [#77](https://github.com/devhxj/Jazor/issues/77) 默认接口实现 | 暂缓。接口只参与编译期绑定，生成的 JS 中没有接口声明可提供默认方法或访问器。要执行默认体，必须根据接收者的实际类型选择类实现或适用的接口默认体，并在同一接收者上执行。 |

## 运算符

| 议题 | 当前契约 |
| --- | --- |
| [#24](https://github.com/devhxj/Jazor/issues/24) 泛型默认值 | 具有一个类型参数的模块私有静态方法可在闭合调用点取得生成 `default(T)` 的函数；直接传递相同类型参数的私有方法可转发该函数。公开且未约束的入口仍需显式传入默认值或工厂。 |
| [#30](https://github.com/devhxj/Jazor/issues/30) 受约束泛型运算符 | 模块内私有静态 helper 直接约束 `T : IAdditionOperators<T, T, T>` 时，闭合调用可选取数值或源码实现，支持 `checked` 加法和相同约束的转发。暂缓对外公开需要该运算的泛型入口。外部 JS 调用不提供具体的 `T`，无法据此选择数值加法或源码定义的 `operator +`。这类入口、无法确定实现的开放调用和需要传入运算符实现的方法组在使用处诊断。仅声明加法约束的普通方法可照常绑定。 |
| [#31](https://github.com/devhxj/Jazor/issues/31) 数字到字符 | 定宽整数、float 和 double 可转换为 `char` 或 `char?`，遵循 checked/unchecked 上下文。空源转为 `char?` 时传播空值，转为 `char` 时抛出异常。 |
| [#34](https://github.com/devhxj/Jazor/issues/34) 定宽整数 | 整数移位按提升后的 32 或 64 位宽度屏蔽计数，区分算术与逻辑右移，复合赋值再按目标宽度写回。 |
| [#60](https://github.com/devhxj/Jazor/issues/60) 源码二元运算符 | 支持按 Roslyn 绑定调用源码二元运算符主体。 |
| [#61](https://github.com/devhxj/Jazor/issues/61) 源码一元运算符 | 支持按 Roslyn 绑定调用源码一元运算符主体。 |
| [#62](https://github.com/devhxj/Jazor/issues/62) 用户定义转换 | 支持绑定的源码隐式及显式转换主体，并保留已支持的可空提升语义。 |
| [#63](https://github.com/devhxj/Jazor/issues/63) 自增、自减 | 支持绑定的源码运算符进入读改写流程，保留前缀和后缀各自的表达式结果。 |
| [#64](https://github.com/devhxj/Jazor/issues/64) 复合赋值 | 支持绑定的源码运算符及输入、输出转换，目标接收者与索引只求值一次。可空 BigInteger 复合赋值保留右操作数副作用和写回；需要额外提升转换的组合仍会诊断。 |
| [#65](https://github.com/devhxj/Jazor/issues/65) `operator true/false` | 源码布尔运算符参与条件判断及用户定义的短路运算，右操作数按绑定规则决定是否求值。 |

相关回归见[源码运算符与泛型加法](../../src/Jazor.CompilerTest/SyntaxAuditRegressionTests.SourceOperators.cs)和[自定义运算符边界](../../src/Jazor.CompilerTest/SemanticWalkerCustomOperatorBoundaryTests.cs)。

## 事件与委托

| 议题 | 当前契约 |
| --- | --- |
| [#66](https://github.com/devhxj/Jazor/issues/66) 静态字段式事件 | 由声明模块持有订阅列表。支持通过访问器订阅、取消订阅，并在声明内取得调用快照。 |
| [#67](https://github.com/devhxj/Jazor/issues/67) 自定义事件 | 调用绑定的 `add/remove` 主体并保留处理器身份。 |
| [#68](https://github.com/devhxj/Jazor/issues/68) 虚事件和重写 | 重写复用虚事件的访问器槽，`base` 调用显式进入父类访问器。 |
| [#69](https://github.com/devhxj/Jazor/issues/69) 抽象事件 | 抽象声明只提供分派槽，具体类型负责字段式或自定义访问器的实现。 |
| [#72](https://github.com/devhxj/Jazor/issues/72) 处理器组合与移除 | 保留调用列表顺序和接收者身份，移除最后一个匹配的连续子序列，空列表得到 `null`。 |
| [#73](https://github.com/devhxj/Jazor/issues/73) 字段式事件值相等 | 相同具体委托类型的事件快照、方法组和组合结果按调用顺序逐项比较方法和接收者，同样支持空值。擦除为 `Delegate` 的值仅支持与编译期空值比较。 |
| [#75](https://github.com/devhxj/Jazor/issues/75) 映射方法组 | 跨生成模块的方法组和可稳定绑定方法与接收者的外部映射可作为事件处理器；保存的委托可用于取消订阅。其余映射方法组按使用点诊断。 |

相关回归见[事件与委托协议](../../src/Jazor.CompilerTest/AstConverterEventProtocolTests.cs)和[运行时类场景](../../src/Jazor.CompilerTest/AstConverterRuntimeClassScenarioTests.cs)。

## 扩展成员与解构

| 议题 | 当前契约 |
| --- | --- |
| [#80](https://github.com/devhxj/Jazor/issues/80) 扩展 `Deconstruct` | 按 Roslyn 选择的扩展成员调用，使用现有解构输出协议。 |
| [#81](https://github.com/devhxj/Jazor/issues/81) 普通 struct 自定义解构 | 具有受支持标量状态的普通源码 `struct` 可使用实例 `Deconstruct`。输出依次写入绑定位置，支持嵌套目标及 `foreach`。可变字段与 byref 位置遵守值类型边界。 |
| [#82](https://github.com/devhxj/Jazor/issues/82) `foreach` 自定义解构 | 支持每次迭代按绑定的 `Deconstruct` 协议产生局部变量，包括已支持的扩展解构。 |
| [#133](https://github.com/devhxj/Jazor/issues/133) 扩展块实例方法 | 支持同一编译中可达源码扩展块的实例方法。按 Roslyn 绑定将接收者传入生成的辅助函数，支持重载、泛型、捕获接收者的实例方法组和显式静态方法组。普通 DLL 的扩展块容器仍受限。 |
| [#134](https://github.com/devhxj/Jazor/issues/134) 扩展块属性 | 支持可达源码扩展块的属性与绑定的 `get/set` 辅助函数，复合更新只求值一次接收者。需要引用存储或普通 DLL 恢复的扩展块仍受限。 |

相关回归见[解构场景](../../src/Jazor.CompilerTest/SemanticWalkerCustomDeconstructionScenarioTests.cs)、[foreach 解构场景](../../src/Jazor.CompilerTest/SemanticWalkerForEachDeconstructionScenarioTests.cs)与[运行时类场景](../../src/Jazor.CompilerTest/AstConverterRuntimeClassScenarioTests.cs)。

## 枚举与资源释放

| 议题 | 当前契约 |
| --- | --- |
| [#79](https://github.com/devhxj/Jazor/issues/79) 异步释放 | `await using` 调用已绑定的显式 `IAsyncDisposable.DisposeAsync` 并等待清理。非泛型 `ValueTask` 的默认值表示已完成，多个资源按逆序释放。 |
| [#104](https://github.com/devhxj/Jazor/issues/104) 同步枚举 | 同模块普通类的无参 `GetEnumerator`、`MoveNext` 和按值返回的 `Current` 可组成 `foreach`。提前退出和异常均按 `IDisposable` 协议清理。元素支持恒等转换和隐式引用转换。 |
| [#105](https://github.com/devhxj/Jazor/issues/105) 异步枚举 | 同模块普通类可提供无参 `GetAsyncEnumerator`、返回 `Task<bool>` 或 `ValueTask<bool>` 的 `MoveNextAsync` 和按值返回的 `Current`。提前退出或循环体抛错时等待绑定的异步释放方法。需要取消令牌参数或自定义 awaiter 的模式在循环处诊断。 |
| [#106](https://github.com/devhxj/Jazor/issues/106) 自定义 awaiter | 明确排除。现有异步 API 可通过 `Task<T>` 或宿主 Promise 提供结果。通用 C# awaiter 还要求检查同步完成状态、在未完成时注册后续操作，并通过 `GetResult()` 取得结果或传播异常。对议题原例，在 `await` 表达式处报告诊断即符合契约。 |

## 结构化 record

| 议题 | 当前契约 |
| --- | --- |
| [#94](https://github.com/devhxj/Jazor/issues/94) 计算属性与自定义访问器 | 模块内同一非虚属性可同时定义计算 getter 和自定义 setter，读取和直接赋值各自执行作者逻辑并保留接收者与实参的求值顺序。合成 backing field、模式和初始化器中的自定义访问仍受限。 |
| [#95](https://github.com/devhxj/Jazor/issues/95) 实例方法 | 直接绑定的模块内非虚方法和方法组复用当前对象接收者，包括已支持的继承调用。接口和虚分派需独立协议。 |
| [#96](https://github.com/devhxj/Jazor/issues/96) 静态成员 | 模块根直接包含的非泛型 record 可使用静态辅助方法、方法组、常量和零初始化静态字段。跨模块通过拥有者导出的包装方法访问。静态构造器和字段初始化器仍受限。 |
| [#97](https://github.com/devhxj/Jazor/issues/97) 值相等 | 能证明确切类型的位置 record class 支持生成的 `==`、`!=` 和强类型 `Equals`，逐字段比较标量及无环的密封嵌套 record。显式 `Equals` 可直接调用。继承状态、递归比较、哈希和 `Map/Set` 键仍受限。 |
| [#98](https://github.com/devhxj/Jazor/issues/98) 带执行逻辑的 record 构造器 | 暂缓。Pinia 的 `CounterStatePatch` 用对象初始化器赋值，Jero 的图表配置用 `init` 属性和默认值表达。两处均无需执行自定义构造器体。见 [Pinia 示例](../../samples/ECMAScript.Pinia.Counter/Pinia.Counter.Host/CounterAppModule.cs)与 [Jero 图表配置](../../samples/Jero/src/Jero.Web/Infrastructure/Browser/EChartsBindings.cs)。 |
| [#99](https://github.com/devhxj/Jazor/issues/99) 可变 record struct | 暂缓。赋值、按值传参和按值返回需要复制值，直接更新可写字段或数组元素则要写回原位置。例如 `b = a; b.X = 2;` 必须保留 `a.X` 的原值，直接复用 JS 对象会同时改动两者。 |
| [#100](https://github.com/devhxj/Jazor/issues/100) 计算键初始化 | 显式类型声明的字符串、数字和 Symbol 索引器或 Add 支持计算键，保留键和值的求值顺序以及重复键和展开的覆盖顺序。 |

相关回归见[结构化 record](../../src/Jazor.CompilerTest/StructuralRecordBoundaryTests.cs)与[计算对象键](../../src/Jazor.CompilerTest/SemanticWalkerComputedObjectKeyTests.cs)。

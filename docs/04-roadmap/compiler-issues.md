# 编译器议题与支持边界

本页按语言能力索引当前跟踪的议题。每行记录可用用法与仍需单独实现的边界。议题讨论与状态以 GitHub 为准，编译器契约以[实现原则](../../src/Jazor.Compiler/ImplementationPrinciples.md)和[编译器回归说明](../../src/Jazor.CompilerTest/README.md)为准。

## 控制流与插值

| 议题 | 当前契约 |
| --- | --- |
| [#11](https://github.com/devhxj/Jazor/issues/11) 普通 `goto` | 普通标签跳转在跳转语句处诊断。以后扩展需覆盖前跳、回跳、作用域和 `finally` 清理。 |
| [#12](https://github.com/devhxj/Jazor/issues/12) `goto case/default` | 常量 switch 可在绑定的节之间跳转，保留输入单次求值和清理顺序。模式、跨节局部变量和需要跨出 switch 的无标签 `continue` 保持诊断。 |
| [#14](https://github.com/devhxj/Jazor/issues/14) 自定义插值 handler | 同模块按值普通类 handler 支持按绑定顺序构造和执行 Append，包括 `out bool` 与布尔 Append 短路。结构体 handler 及依赖接收者或前序实参的特殊调用位置仍受限。 |
| [#101](https://github.com/devhxj/Jazor/issues/101) 枚举插值 | 从成员常量取得名称，支持标志组合、未知值、可空值、对齐及 G/F/D/X 格式。枚举仍使用擦除后的底层值，字符串枚举使用 wire 值。 |

相关回归见[运行时类场景](../../src/Jazor.CompilerTest/AstConverterRuntimeClassScenarioTests.cs)。

## 类、构造器与值类型

| 议题 | 当前契约 |
| --- | --- |
| [#43](https://github.com/devhxj/Jazor/issues/43) `this(...)` | 对普通成员类按 Roslyn 构造符号绑定链式调用，保留参数求值和链终点的基类初始化。涉及未支持存储协议的构造链仍受限。 |
| [#45](https://github.com/devhxj/Jazor/issues/45) 基类初始化器的 `ref/out` | 按值基类调用已支持。跨基类初始化器的引用传递需要保留同一引用位置与写回时机。 |
| [#46](https://github.com/devhxj/Jazor/issues/46) 构造重载的 `ref` | 构造器选择按绑定符号进行。可写引用参数仍需验证位置别名与写回协议。 |
| [#47](https://github.com/devhxj/Jazor/issues/47) 构造重载的 `out` | 构造器选择按绑定符号进行。待统一结果对象、调用方写回和异常路径。 |
| [#48](https://github.com/devhxj/Jazor/issues/48) 构造重载的 `in` | 支持构造重载中的只读临时值传参。仍需核对需要观察同一引用位置的形式。 |
| [#49](https://github.com/devhxj/Jazor/issues/49) 构造重载的 `params` | 支持数组型 `params`，区分传入已有数组与扩展形式的参数打包。 |
| [#50](https://github.com/devhxj/Jazor/issues/50) `base` 字段 | 源码基类字段用声明符号定位实例存储，包括被派生类型同名成员隐藏的情形。 |
| [#51](https://github.com/devhxj/Jazor/issues/51) 跨模块继承 | 可继承可解析的生成模块类导出。外部宿主基类还须具备受支持的构造器和实例协议。 |
| [#52](https://github.com/devhxj/Jazor/issues/52) 显式静态构造器 | 受支持的模块和类首次使用时初始化，字段先取得默认值，再执行字段初始化器和构造器。初始化失败缓存重抛。泛型、模块可变字段的直接导出和部分宿主投影仍受限。 |
| [#53](https://github.com/devhxj/Jazor/issues/53) 嵌套静态辅助类 | 模块可按符号发射嵌套源码辅助类，保留各类型的绑定和状态。 |
| [#54](https://github.com/devhxj/Jazor/issues/54) 嵌套运行时类 | 支持稳定地发射源码嵌套类并绑定构造调用和基类，宿主可以另行决定投影位置。 |
| [#55](https://github.com/devhxj/Jazor/issues/55) 普通 struct | 普通源码值类型仍需统一零初始化、嵌套存储、数组元素、位置写入与赋值、传参、返回复制。未实现的声明在源码位置诊断。 |
| [#56](https://github.com/devhxj/Jazor/issues/56) `ref struct` | Roslyn 继续校验逃逸。编译器在声明处报告缺失的 byref 存储协议，涵盖引用字段与方法边界。 |

相关回归见[构造器引用参数](../../src/Jazor.CompilerTest/AstConverterConstructorRefOutScenarioTests.cs)与[源码类型](../../src/Jazor.CompilerTest/SourceTypeCompilationTests.cs)。

## 运算符

| 议题 | 当前契约 |
| --- | --- |
| [#30](https://github.com/devhxj/Jazor/issues/30) 受约束泛型运算符 | 编译器在使用点区分已有明确实现的运算与仍需运行时类型信息的泛型调用。擦除后无法解析的静态接口运算符在表达式处诊断。 |
| [#60](https://github.com/devhxj/Jazor/issues/60) 源码二元运算符 | 支持按 Roslyn 绑定调用源码二元运算符主体。 |
| [#61](https://github.com/devhxj/Jazor/issues/61) 源码一元运算符 | 支持按 Roslyn 绑定调用源码一元运算符主体。 |
| [#62](https://github.com/devhxj/Jazor/issues/62) 用户定义转换 | 支持绑定的源码隐式及显式转换主体，并保留已支持的可空提升语义。 |
| [#63](https://github.com/devhxj/Jazor/issues/63) 自增、自减 | 支持绑定的源码运算符进入读改写流程，保留前缀和后缀各自的表达式结果。 |
| [#64](https://github.com/devhxj/Jazor/issues/64) 复合赋值 | 支持绑定的源码运算符及输入、输出转换，目标接收者与索引只求值一次。 |
| [#65](https://github.com/devhxj/Jazor/issues/65) `operator true/false` | 源码布尔运算符参与条件判断及用户定义的短路运算，右操作数按绑定规则决定是否求值。 |

相关回归见[自定义运算符边界](../../src/Jazor.CompilerTest/SemanticWalkerCustomOperatorBoundaryTests.cs)。

## 事件与委托

| 议题 | 当前契约 |
| --- | --- |
| [#66](https://github.com/devhxj/Jazor/issues/66) 静态字段式事件 | 由声明模块持有订阅列表。支持通过访问器订阅、取消订阅，并在声明内取得调用快照。 |
| [#67](https://github.com/devhxj/Jazor/issues/67) 自定义事件 | 调用绑定的 `add/remove` 主体并保留处理器身份。 |
| [#68](https://github.com/devhxj/Jazor/issues/68) 虚事件和重写 | 重写复用虚事件的访问器槽，`base` 调用显式进入父类访问器。 |
| [#69](https://github.com/devhxj/Jazor/issues/69) 抽象事件 | 抽象声明只提供分派槽，具体类型负责字段式或自定义访问器的实现。 |
| [#72](https://github.com/devhxj/Jazor/issues/72) 处理器组合与移除 | 保留调用列表顺序和接收者身份，移除最后一个匹配的连续子序列，空列表得到 `null`。 |
| [#73](https://github.com/devhxj/Jazor/issues/73) 字段式事件值相等 | 事件快照可与编译期空值比较。一般委托相等仍需验证完整的调用列表相等协议。 |
| [#75](https://github.com/devhxj/Jazor/issues/75) 映射方法组 | 具有可稳定绑定的方法与接收者身份的外部映射可作为事件处理器。其余映射方法组按使用点诊断。 |

相关回归见[运行时类场景](../../src/Jazor.CompilerTest/AstConverterRuntimeClassScenarioTests.cs)。

## 扩展成员与解构

| 议题 | 当前契约 |
| --- | --- |
| [#80](https://github.com/devhxj/Jazor/issues/80) 扩展 `Deconstruct` | 按 Roslyn 选择的扩展成员调用，使用现有解构输出协议。 |
| [#81](https://github.com/devhxj/Jazor/issues/81) 普通 struct 自定义解构 | 解构出口可复用已支持的调用协议。普通源码 struct 的接收者复制、位置写入及默认值仍取决于 #55。 |
| [#82](https://github.com/devhxj/Jazor/issues/82) `foreach` 自定义解构 | 支持每次迭代按绑定的 `Deconstruct` 协议产生局部变量，包括已支持的扩展解构。 |
| [#133](https://github.com/devhxj/Jazor/issues/133) 扩展块实例方法 | 支持源扩展块中的实例方法，按 Roslyn 已选成员将接收者传入模块辅助函数。 |
| [#134](https://github.com/devhxj/Jazor/issues/134) 扩展块属性 | 读写绑定到扩展访问器辅助函数，更新路径缓存接收者。需要引用存储或缺少绑定实现的访问仍受限。 |

相关回归见[解构场景](../../src/Jazor.CompilerTest/SemanticWalkerCustomDeconstructionScenarioTests.cs)、[foreach 解构场景](../../src/Jazor.CompilerTest/SemanticWalkerForEachDeconstructionScenarioTests.cs)与[运行时类场景](../../src/Jazor.CompilerTest/AstConverterRuntimeClassScenarioTests.cs)。

## 结构化 record

| 议题 | 当前契约 |
| --- | --- |
| [#94](https://github.com/devhxj/Jazor/issues/94) 计算属性与自定义访问器 | 模块内非虚计算 getter 可从对象字面量取数并执行源码逻辑。合成 backing field、模式和初始化器中的自定义访问仍受限。 |
| [#95](https://github.com/devhxj/Jazor/issues/95) 实例方法 | 直接绑定的模块内非虚方法和方法组复用当前对象接收者，包括已支持的继承调用。接口和虚分派需独立协议。 |
| [#96](https://github.com/devhxj/Jazor/issues/96) 静态成员 | 模块根直接包含的非泛型 record 可使用静态辅助方法、方法组、常量和零初始化静态字段。跨模块通过拥有者导出的包装方法访问。静态构造器和字段初始化器仍受限。 |
| [#97](https://github.com/devhxj/Jazor/issues/97) 值相等 | 显式比较逻辑可比较结构数据。生成相等与哈希、继承和 Map/Set 键仍须遵守记录值语义的具体支持边界。 |
| [#100](https://github.com/devhxj/Jazor/issues/100) 计算键初始化 | 显式类型声明的字符串、数字和 Symbol 索引器或 Add 支持计算键，保留键和值的求值顺序以及重复键和展开的覆盖顺序。 |

相关回归见[结构化 record](../../src/Jazor.CompilerTest/StructuralRecordBoundaryTests.cs)与[计算对象键](../../src/Jazor.CompilerTest/SemanticWalkerComputedObjectKeyTests.cs)。

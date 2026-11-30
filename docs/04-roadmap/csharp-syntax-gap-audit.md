# 哪些 C# 用法在浏览器中受限

Jazor 按代码实际调用的成员生成 JavaScript。能通过普通 C# 编译的代码，仍可能需要浏览器里没有的 CLR 功能。

| 写法 | 编写浏览器代码时要注意什么 |
| --- | --- |
| `dynamic`、指针、`unsafe` | 浏览器里没有 CLR 的动态绑定器或相同的内存布局。调用宿主 API 时，使用声明了参数和返回类型的绑定。 |
| `sizeof` | 编译器直接生成 C# 已确定的字节数，例如 `sizeof(int)` 为 4，底层类型为 `short` 的枚举为 2。`where T : unmanaged`、自定义结构布局和平台指针大小都无法在这里给出常量。处理有固定格式的二进制数据时，显式传入该格式规定的字节数。 |
| 接口、泛型和运行时类型判断 | 很多类型参数只在编译时存在。如果编译器无法判断对象是否实现接口，相应的类型检查会报错。 |
| 类和构造函数 | 支持同模块继承、从生成模块导出的成员类继承，以及按绑定符号解析的 `this(...)` 构造链。带实例字段或属性初始化器的派生类链、缺少构造协议的外部基类仍受限。 |
| 源码 struct | 模块内不可变标量 struct 和无 byref 字段的 `readonly ref struct` 可按值使用。可变字段、布局和装箱限制见[类型语义](../03-guides/type-semantics.md)。 |
| `goto` | 支持当前代码块中的标签和常量 switch 内的 `goto case/default`，保留清理顺序。跨分派段存活的局部变量、块级 `using` 声明和模式 switch 等形式仍受限。 |
| `ref`、`out` 和引用返回 | 构造器重载的 `ref`、`out` 和 `in` 可以绑定受支持的局部变量、参数、字段和数组元素。单一基类构造器也支持部分引用实参。持久引用别名、指针或引用返回仍受限。 |

遇到错误时，先从报错位置确认具体类型或成员，再对照[类型语义](../03-guides/type-semantics.md)或[类库导入指南](../03-guides/dotnet-library-import.md)。如果最小示例仍遇到问题，可以附上 C# 代码、编译诊断和期望结果到 [Jazor Issues](https://github.com/devhxj/Jazor/issues)。编译器实现细节见[实现原则](../../src/Jazor.Compiler/ImplementationPrinciples.md)。

对应回归见[标签与 switch 转移](../../src/Jazor.CompilerTest/AstConverterSwitchTransferTests.cs)与[构造器引用参数](../../src/Jazor.CompilerTest/AstConverterConstructorRefOutScenarioTests.cs)。

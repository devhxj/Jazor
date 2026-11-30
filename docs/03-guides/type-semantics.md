# 类型与宿主标注

普通源码类型通过编译入口和源码依赖闭包参与转换。`[ECMAScript]` 表达 JavaScript 宿主含义；`[ECMAScriptModule]` 表达生成模块的身份和路径。具体操作能否转换，最终由核心编译器在使用点判断。

## 源码与外部依赖

| 输入 | 当前契约 |
| --- | --- |
| 编译入口可达的普通源码 class、helper 和成员 | 生成受支持的实现，无需逐类型添加宿主标注 |
| 已编译的 Jazor 类库 | 通过程序集中的 `Jazor.Generated.ModuleCatalog`、导出与依赖交付实现 |
| 已声明的 JavaScript 资源库 | 通过 binding、npm/JSR identity、标准 ESM specifier 和资源闭包接入 |
| 普通 NuGet / CLR DLL | 按实际使用点自动恢复已解析实现程序集，恢复并编译可达的受支持 class 成员；其余外部运行时操作仍需映射或已有产物，见[类库导入](./dotnet-library-import.md) |

取消标注许可不意味着自动反编译或转换任意 DLL。普通类库按需恢复的支持范围见[类库导入](./dotnet-library-import.md)。跨项目引用和两类产物 carrier 见[类库契约](../02-architecture/library-artifact-contract.md)。

从另一个生成模块读取公开静态字段时，每次读取都能看到声明模块最近写入的值。导入的字段绑定只读。需要更新时，在声明模块提供可写静态属性或方法，例如让消费者调用 `Counter.Add(2)`。直接赋值、复合赋值、递增递减、解构写入，以及把字段作为 `ref` 或 `out` 实参传递，都会在字段引用处收到诊断。

## class、struct 与 record

| 声明 | 运行时表示与边界 |
| --- | --- |
| 普通源码 class | 保留受支持的构造、字段初始化、实例成员和原型分派 |
| 数据 record | 创建为结构化对象，`with` 使用对象复制；使用位置参数或受支持的属性初始化 |
| 普通源码 struct | 模块内不可变标量状态支持按值使用、零初始化和实例解构。仅有标量字段的布局也可在构造器内赋值、在构造后读取 |
| ref struct | 不可变标量状态和仅在构造器中写入的标量字段可按值使用；Roslyn 检查逃逸，byref 字段和持久引用位置仍受限 |
| readonly record struct | 使用已支持的结构化表示；不保留完整 CLR runtime identity |
| 可变 record struct | 缺少隐式值复制协议，明确拒绝 |
| 带可执行自定义构造函数的 record | 明确拒绝丢弃构造行为；改用位置参数数据初始化，或使用 class 承载行为 |
| 宿主 class | 使用已声明的外部 JavaScript 类型、构造器和映射；缺失运行时身份时明确诊断 |

配置对象可以直接使用普通 record：

```csharp
public sealed record JsOptions(string Title)
{
    public bool Enabled { get; init; } = true;
}

var options = new JsOptions("release");
```

需要 Vue 深层响应式跟踪的数据仍可保留可写属性。这不扩展为任意 CLR 结构体复制或 record 构造协议。

结构化 record 的位置属性和自动属性可以读写。模块根直接包含的非泛型 record class 可使用非虚实例方法、绑定方法组、无合成 backing field 的只读计算 getter，以及直接赋值用的自定义 setter。实例仍是对象字面量。接口或虚分派、事件订阅、合成 backing field 和通过模式、对象初始化器或 `with` 执行自定义访问器仍受限。

上述模块内非泛型 record 也可以使用静态辅助方法、方法组和零初始化字段。需要从另一模块调用时，由拥有状态的模块导出包装方法。record 上的静态构造器、字段初始化器和静态属性仍受限。record class 和 record struct 的 `const` 读用编译期值，包括引用程序集中的 record class 常量。

源码 positional record class 的 `==`、`!=` 和强类型 `Equals` 在比较双方静态可知为同一确切类型时按位置属性比较。支持 sealed record 的值与空值，以及同一类型的直接 `new`。位置属性可为布尔、字符、字符串、整数、浮点、枚举或符合相同规则的非循环 sealed positional record class，且没有可选默认值、自定义相等性、额外实例字段或 record 基类。其他比较形式和 `GetHashCode` 在使用处报错。这也适用于接收 record 的比较器方法组，以及可空 record struct 的默认比较。判断空值用 `row is null`，判断两个 record class 是否为同一实例用 `object.ReferenceEquals(a, b)`。比较内容时显式比较所需字段。对于字典和集合，选用能标识该数据的标量键，例如 `row.Id`。单独的哈希值可能碰撞，不能充当唯一键。

结构化 record 没有用于类型判别的 JavaScript 构造器。`value is JsOptions`、`value is JsOptions options` 和需要运行时判别的 `value as JsOptions` 会收到诊断。给变量或参数声明 record 类型后，可用 `value is { Title: "release" }` 或 `value is JsOptions("release")` 匹配数据。对于装在 `object` 中的值，写上 `JsOptions` 类型前缀仍然需要运行时类型判别，即使对象恰好有同名属性。

类型已知时，可以直接赋值，或用已知成员构造新的 record。需要在运行时区分不同类型的值时，使用普通源码 class。

在同一生成模块内，源码抽象类可以声明实例方法和属性。通过基类变量调用方法、绑定方法组或读写属性时，执行具体派生类的重写。重写沿用基类成员的 JavaScript 名称。如果基类使用了 `[ECMAScriptName]`，派生类可以省略该标注。直接在 C# 中构造抽象类会收到 Roslyn 的 `CS0144` 诊断。

构造链、引用参数和跨模块继承见[受限的 C# 写法](../04-roadmap/csharp-syntax-gap-audit.md)。相关回归见[源码 struct](../../src/Jazor.CompilerTest/ReadonlySourceStructTests.cs)与[结构化 record](../../src/Jazor.CompilerTest/StructuralRecordBoundaryTests.cs)。

## 事件处理程序的参数和返回值

普通源码类的字段式实例事件支持传值参数和返回值。一次触发会按订阅顺序调用当时的处理程序，并返回最后一个处理程序的值。处理程序在调用中取消订阅，从下一次触发起生效。

直接映射为 JavaScript 函数的 `[ECMAScript]` 宿主 `extern` 方法可写成 `Changed += host.Record` 和 `Changed -= host.Record`。退订时按函数和接收者匹配，共享同一原型方法的两个对象可以分别退订。此写法也支持静态宿主方法和 ESM 具名导出。需要内联模板、固定实参或展开 `params` 的方法，请保存转发委托，例如 `Action<int> handler = value => Host.Adapt(value);`，订阅和退订时使用同一个 `handler`。

可用 `Changed == null`、`default(Action) != Changed` 或值为 `null` 的常量检查订阅状态，事件接收者只求值一次。`other?.Changed` 在接收者为空时也得到 `null`。事件快照存入局部变量或传给带委托约束的泛型方法后，仍可判空。同一具体委托类型的 `==` 和 `!=` 按调用顺序比较每一项的方法和接收者。具体类型被擦除时，仍可与编译期空值比较。

如果委托有 `ref`、`out`、`in` 或 `ref readonly` 参数，多播调用需要让每个处理程序看到同一存储位置。用 `ref` 或 `ref readonly` 返回时，调用方拿到的是最后一个处理程序返回的位置。Jazor 会在事件声明处指出这两类签名的限制。需要在处理程序之间共享更新时，可以传入同一个可变对象；只需读取最后一个结果时，可使用传值返回。

## 元组与位置模式

如果参数声明为 `(int Left, int Right)`，`value is (1, 2)` 会按位置比较两个元素。可空元组 `(int Left, int Right)?` 也支持这种写法，空值匹配失败。对于声明了 `Deconstruct(out int x, out int y)` 的普通源码类，同一个模式会调用一次该方法，再匹配两个输出。如果输入声明为 `object`，可以显式写出具体类名，例如 `value is Point(1, 2)`。

在 `object` 或仅受 `ITuple` 约束的输入上，`value is (1, 2)` 需要在运行时查询元组长度并按索引读取元素。Jazor 的元组使用编译期已知的字段，编译器会在该位置模式上报告缺少 `ITuple` 协议。需要匹配元组时，请在匹配处保留元组参数类型。

## Range 索引器与列表模式

源码类声明 `this[Range range]` 后，`items[1..^2]`、`items[..]` 和保存在变量中的 `Range` 都会传给 C# 选中的 getter 或 setter。访问器可以通过 `range.End.IsFromEnd` 区分 `^2` 和 `2`。在 `items[Start()..^End()] = Value()` 中，先求接收者，再依次调用 `Start()`、`End()` 和 `Value()`，最后执行 setter。赋值表达式的结果是传入 setter 的值。

在 `items is [1, .. var rest, 9]` 中，先检查长度和首元素。两者匹配后，切片 getter 收到 `1..^1`，随后才检查末元素。若末元素不匹配，切片 getter 已经执行。写成 `[1, .., 9]` 时会跳过切片 getter。对于由 Roslyn 绑定到 `Slice(int start, int length)` 的集合，调用该方法时传入的是起点和元素数。

## 宿主标注

| 标注 | 职责 |
| --- | --- |
| `[ECMAScript]` | 环境 JavaScript 宿主或明确的特殊值语义 |
| `[ECMAScript("specifier")]` | 外部 ESM 导入来源；成员声明优先于类型声明 |
| `[ECMAScriptModule("path")]` | 编译根与模块输出身份；普通辅助类型沿源码闭包参与转换 |
| `[ECMAScriptName("name")]`、`[Description("@#name")]` | 指定 JavaScript 名称或属性键。空别名报 `JAZOR009`。`[String]` 枚举成员可用 `[ECMAScriptName("")]` 表示实际的空字符串值 |
| `[Boundary]` | 指定嵌套宿主名沿 C# 包含链向外拼接时的终点 |
| `[Style]`、`[ECMAScriptInline]` | 样式依赖和已声明表达式模板 |

宿主 union 的擦除与普通源码准入是独立规则。优先使用分支互不赋值的原生 `union`；分支可赋值重叠、需要精确投影时使用已声明的 tagged fallback。保留 `Value`、`AsX` 和接收者单次求值契约，不能把任意 union 当作原始 JavaScript 值。

`ECMAScript.Number` / `BigInt` 的模式检查描述 JavaScript 值域。CLR 数值装箱后的类型检查只有在类型身份可证明时折叠；共享标量 carrier 上的模糊 CLR 身份明确拒绝。

## `typeof` 与 JavaScript 类型令牌

受支持的具体类型可以用 `typeof` 取得 JavaScript 构造器，例如普通源码 class 的构造器、`typeof(string)` 的 `String` 或 `typeof(int)` 的 `Number`。令牌可作为普通值传递，包括经泛型方法转发。用 `object.ReferenceEquals` 比较的是实际 JavaScript 构造器身份。多个 CLR 类型可共享同一构造器，例如 `int` 和 `double` 共用 `Number`。映射的 `Type.Name` 读取 JavaScript 构造器名，例如 `Number`。如果业务需要区分 CLR 类型、读取成员或执行反射，传入显式标识或直接传递所需元数据。

泛型方法体内的 `typeof(T)` 会在该表达式上报错，即使调用已指定具体类型或经过另一个泛型方法转发。可在调用端对受支持的具体类型求取令牌，再把它作为参数传入。结构化 record、元组、接口、枚举、可空值类型、已擦除的宿主 union 及静态模块声明没有独立构造器令牌。`DateTime` 等 CLR 类型的内部值 carrier 也没有公共令牌。处理结构化数据时使用属性或位置契约，需要区分具体值类别时传入显式标识或使用普通源码 class。

## 擦除位置与诊断

### 对源码接口使用 `is` 和 `as`

假设 `Reader` 实现了源码接口 `IReader`。`new Reader() is IReader` 的结果为 `true`。如果 `Read()` 返回 `Reader?`，`Read() is IReader` 只调用一次 `Read()`，并检查结果是否为 `null`。`as IReader` 在匹配时返回原对象；当编译器能证明源值为 `null` 或其具体类型没有实现该接口时，结果为 `null`。

泛型约束 `where T : IReader` 也能证明兼容性。如果参数只声明为 `object`，或者结果取决于已擦除的泛型实参，编译器会在判断或转换的位置报告源类型和目标接口。需要接收任意对象时，可以改用具体源码类做类型模式匹配，例如 `value is Reader reader`。

### 动态调用和指针怎么改

Jazor 在编译时确定要调用的 C# 成员。遇到下面这些写法，可以按用途选择替代方案。

| 写法 | 改法 |
| --- | --- |
| 构造函数或方法的实参是 `dynamic`，例如 `new Box(value)`、`box.Read(value)` | 给实参声明具体类型，让 C# 选定重载。 |
| 通过 `dynamic` 读写成员或调用方法，例如 `item.Name`、`item.Save()` | 给接收者声明 class、record、接口或对应的 ECMAScript 绑定。传递回调时可用 `Func` 或 `Action`。 |
| 通过 `dynamic` 读写索引，例如 `items[key]` 或 `items[row, column]` | 使用数组、字典或声明了相应索引器的类型。 |
| 对局部变量或字段取地址（`&value`），或计算、转换指针（如 `p + offset`） | 浏览器模块没有 CLR 内存地址。需要回写参数时用受支持的 `ref` 或 `out`；处理二进制数据时用 `Uint8Array` 和字节偏移量。 |
| 使用 `stackalloc` 分配缓冲区 | 指针目标需要栈地址，`Span<T>` 和 `ReadOnlySpan<T>` 目标需要栈生命周期和按引用访问。编译器在分配表达式上指出对应的限制。仅需索引读写时，用 `new T[length]` 或数组初始化器；处理字节时也可以用 `Uint8Array`。 |
| 使用 `[InlineArray(n)]` 结构体 | 内联数组需要 CLR 固定长度值存储。编译器会在索引、值使用、默认初始化或转换处报告不支持。仅需索引读写时，可以使用普通数组或宿主提供的类型化缓冲区。 |
| 取方法地址（`&Method`）或调用托管、非托管 `delegate*` | 将方法赋给签名匹配的 `Func` 或 `Action`，通过委托调用。 |

### 泛型和数组

泛型实参和数组元素类型通常是擦除的编译期信息。Compiler 不会仅因 `List<Unsupported>` 或 `Unsupported[]` 的类型形状而拒绝转换；具体构造、默认值、成员访问和运行时类型检查仍须有可用实现。

Analyzer 可以在封闭的具体外部类型出现在签名、局部推断或集合目标类型时更早诊断。泛型参数 `T` 本身允许使用，不追踪其来源或数据流。这种更早的诊断不改变 Compiler 在实际运行时使用点验证的职责。

当输入已知可赋给 `T` 时，例如输入本身是 `T`，或是受 `where U : T` 约束的 `U`，可以使用 `value is T` 和 `value is T matched`。已知为空的输入匹配失败，其他可证明兼容的输入在非空时匹配成功。

对于 C# 允许的 `value as T`，已知兼容时保留原值，已知为空时得到 `null`。即使有 `where T : class`，仍无法判断任意 `object` 是否匹配擦除后的 `T`。请传入静态可赋给 `T` 的值，或检查受支持的具体类型。

旧标注与 class/record 行为的升级步骤见 [1.2.0 发布说明](../../CHANGELOG.md#jazor-120)。

底层扩展决策以 [Compiler 实现原则](../../src/Jazor.Compiler/ImplementationPrinciples.md)为准。

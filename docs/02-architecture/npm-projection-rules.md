# Jazor npm 类型投影与值传递规范

Jazor 按项目锁定的 TypeScript 声明生成 C# 调用面。普通 C# 的 `using` 与 `.jazor` 的 `@using` 使用同一套值契约。

首次构建与编辑器配置见 [Jazor 与 Jolt 的职责](./jazor-jolt-boundaries.md)。

## 输入、产物与职责

普通 C# 优先使用消费项目目录或其祖先中最近的 `package.json`，链接进项目的源码也沿用该清单。项目路径上没有清单时，根据实际 npm 引用所在的项目内源码向上查找。例如 `Web.csproj` 编译 `frontend/Profile.cs` 时可以使用 `frontend/package.json` 和该工作区的锁文件。若不同源文件选出多个工作区，构建会在相应源码处报告冲突并列出清单路径。

普通 C# 项目的首次设计时投影从关联的 `package.json` 提供可绑定的包根。例如 `date-fns` 对应 `Npm.DateFns.Exports`。即使首份 C# 文件没有导入 npm，随后输入的别名也能绑定到这个类型。入口按 npm 包名判断导出资格，按 C# 命名空间检测重名和既有类型。已安装且只公开子路径的包不会得到根类型。尚未安装的已声明依赖先提供根名，使用成员时再还原并检查实际导出。成员签名按需展开，公开子路径继续由导出索引解析。[编辑器生成器](../../src/Jazor.Npm.Editor/NpmEditorGenerator.cs) · [冷启动验证](../../scripts/csharp/verify-jazor-npm-editor.cs)

| 阶段 | 输入与决定 | 产物及使用者 |
| --- | --- | --- |
| 解析公开入口 | 按项目锁文件和包的 `exports` 解析公开入口与子路径。缺少 `exports` 的包根可通过传统打包器的 `module` 字段提供 ESM。元数据读取和缓存复核使用同一个入口解析器。 | 生成的导入保留公开包名或子路径。TypeScript checker 解析声明、别名和重载顺序。 |
| 读取类型与关系 | 对每个公开调用签名建立泛型参数作用域，记录约束、默认值、各处引用，以及属性、索引、数组、回调、联合与宿主类型之间的关系。递归引用回到同一声明。 | 在现有 `NpmValueExport / NpmValueSignature / NpmValueType` 契约上传递已确定的 C# 形状。checker 的临时类型编号只在本次计算中使用。 |
| 决定作者可用的签名 | 根据值的方向选宿主类型，求出参数、回调和返回类型的共同约束，再决定是否需要额外重载。对同一导出的所有候选一起处理重载冲突。 | 组件和公开 DLL 使用同一套成员名、可用操作和类型关系。编辑器用同一份声明位置索引提供定义跳转。 |
| 编译具体调用 | Roslyn 绑定 C# 重载、类型实参、属性与实际参数。Jazor 根据已绑定的符号执行已有 Alias、Inline、Import 或 Compile 规则。 | 调用原 ESM 导出，保留接收者、对象身份、求值顺序和求值次数。Jolt CLI 写出组件模块，普通 C# 模块由 Jazor.Emit 物化，Vite 负责应用资源。 |

一个签名可以提供若干可用的调用形式。凡是 C# 允许构造的输入，所选 TS 重载必须接受。凡是公开可读取的结果，必须覆盖该调用可能返回的值。允许缩小输入域、只公开结果的一部分。遗漏必填输入会使这条调用形式不可用。发生在嵌套节点的问题要记录到相应路径，例如 `options.select → return`，便于定位声明或补充有类型的适配器。[现有元数据](../../src/Jazor.Npm/NpmValueExport.cs) · [Jazor 编译边界](../../src/Jazor.Compiler/ImplementationPrinciples.md)

### 声明文档

投影从选中的 TypeScript 声明读取 JSDoc。同名重载各自保留说明。普通正文或 `@summary` 生成 C# XML 摘要，`@description` 可提供摘要或补充说明。`@param`、`@typeParam` 或 `@template` 按生成签名中的参数名对应，隐藏的参数不出现在文档里。`@returns`、`@remarks`、`@example` 和 `@deprecated` 保留作者原文；弃用说明只影响文档。类型、属性和方法可以从各自的声明取得文档。原包没有提供说明时，编辑器仍可展示类型签名。

例如 `date-fns` 的 `addDays` 在声明中解释了 `amount`。C# 作者写 `Dates.AddDays(today, 1)` 时，悬停可以看到包作者的摘要，参数帮助可以显示 `amount` 的含义。共享源码保存文档正文。普通 C# 编辑器在消费项目中为导出补上本机声明链接，Jolt 通过声明索引定位。[提取](../../src/Jazor.Npm/declaration-documentation.mjs) · [编辑器验收](../../scripts/csharp/verify-jazor-npm-editor.cs)

## 值传递方向

一个 JS 值可以同时提供函数调用、方法和数据属性。直接调用使用 `Exports.Fn(...)`，附属成员使用 `Exports.FnMembers`。两者引用同一个 JS 导出，`Exports.FnMembers.Save(x)` 发出 `fn.save(x)`，保留原来的接收者。若包已导出 `FnMembers`，生成的附属成员入口使用 `FnMembers_2`。命名空间通过 `const alias: typeof fn` 重导出的函数也按其调用签名投影。[生成规则](../../src/Jazor.Npm/NpmValueProjection.cs) · [运行用例](../../scripts/csharp/fixtures/jazor-npm-library/CellConsumer.cs)

`union` 表示同一个参数或属性能接受的值。调用参数的数量与位置由重载和可选参数表达。JS 能观察到 `f(x)`、`f(x, undefined, y)` 与 `f(x, null, y)` 的区别。尾部省略要保持实参数量；后续位置仍有实参时，生成的投影负责保留中间空位；声明允许显式传入的 `null` 仍传为 `null`。跨 DLL 调用和方法组也遵循这套规则。

只通过传统 `module` 字段提供 ESM 的包，需要使用支持该字段的打包器。直接在 Node 中执行未经打包的裸导入时，入口仍由 Node 和包自身的 `exports` 或 `main` 决定。

例如 Element Plus 的 `ElMessage` 支持以下三种写法。选项中 `message` 的声明同时允许字符串、VNode 和返回 VNode 的函数；投影可保留能直接构造的字符串分支。对于同时接受字符串和数值的输入成员，两种可表达的标量可组成 C# 联合类型。必填成员仍须赋值。[输入类型规则](../../src/Jazor.Npm/metadata.mjs)

```csharp
using Element = Npm.ElementPlus.Exports;

Element.ElMessage("提示");
Element.ElMessageMembers.Success("已保存");
Element.ElMessage(new Element.ElMessageOptionsInput { Message = "请检查", Type = Element.MessageType.Warning });
```

Vue 组件也按传值方向检查。表格的 `selection: [ids: string[]]` 事件将原数组交给 C# 的 `Action<string[]>`。只读数组和 `...ids: string[]` 分别约束写入和实参数量，不能按同一委托发射。运行时选项只有在 checker 确认来自 Vue 自身的 `ExtractPropTypes` 或 `ExtractPublicPropTypes` 且类型声明引用了 Vue 的 `PropType<T>` 时，才从选项恢复公开的 `T`。具名无参数槽可直接放入子元素，单个元素前后的换行缩进不会增加子节点。上游仅声明 `any` 的行槽或开放索引槽，可以在应用的本地 SFC 中给出行类型与具体槽名。[组件声明回归](../../src/Jolt.Npm/verify.cs) · [插槽渲染回归](../../src/Jolt.Compiler.Test/ProjectCompilerTests.cs)

以应用为观察点，**输入**表示应用给 npm 的值，**输出**表示 npm 给应用的值。沿类型结构递归，以下规则可组合任意层数。

| 所在位置 | 如何传递 | 对 C# 的影响 |
| --- | --- | --- |
| 模块函数、实例方法 | 参数为输入，返回为输出 | 输入对象要可构造，输出对象可只读，方法调用保留 JS 的 `this`。 |
| 函数值或回调 | 形参翻转外层方向，返回值沿用外层方向 | 应用传入回调时，回调形参是应用读到的值，回调结果必须是 npm 能接收的值。返回给应用的函数再翻转一次。 |
| 只读属性、只读数组、只读 ref、Promise | 元素沿用外层方向 | 直接读出相应类型，标准 Promise 映射 `IPromise<T>`，Vue ref 保持响应式身份。 |
| 可写属性、索引器、可变数组、可写 ref | 同时检查读和写，分别确定可读域及可写域 | 两者都满足才公开读写。若仅可证明读取，返回对象可公开只读视图。允许写入的集合必须能承受 npm 的合法回写。 |
| 初始化属性 | 创建时赋值按输入检查 | TS 的 `readonly` 仍允许构造时赋值。C# 可用 `required`、`init` 及可选属性表达构造契约。省略属性在 JS 对象中保持缺席。 |

例如 `transform<S, R>(value: S, select: (value: S) => R): R` 只需要两个类型参数。第一个实参和回调形参共享声明中的 `S`，回调结果与调用结果共享 `R`。若返回声明改为 `S`，公开返回类型也改为 `S`。下面两行消费的是同一个导出，C# 从回调推断出不同的返回类型。[独立消费者用例](../../scripts/csharp/verify-jolt-public-projection.cs)

```csharp
var input = new TransformInput("typed", 3);
string label = Fixture.Transform(input, value => value.Label);
double count = Fixture.Transform(input, value => value.Count);
```

## 类型表示与发射

| TypeScript 声明 | C# 作者表示与 JS 行为 |
| --- | --- |
| `boolean`、`number`、`string`、`void` | 分别为 `bool`、`double`、`string`、无返回值。C# 调用方可以使用已有的宿主数值转换。 |
| `bigint`、`symbol`、`unique symbol` | 目标载体分别是 `ECMAScript.BigInt` 和 `ECMAScript.Symbol`。要求特定 `unique symbol` 的输入还需携带该声明的身份。如果包导出这个值，可生成固定传入该导出的调用形式。 |
| 标准 Date、DOM/WebIDL 实例、Vue Ref、Computed、Promise | 解析源声明及实例化参数，复用宿主程序集的现有类型和继承关系。实例进入下一个函数或 ref 时保留 JS 身份。包内同名类型按自己的声明处理。 |
| 标准 Map、Set、RegExp 和类型化数组 | 优先复用 ECMAScript 的 `Map<TKey, TValue>`、`Set<T>`、`RegExp` 和相应类型化数组。只读视图仅开放原声明可用的操作。带索引签名的 JS 对象沿用字典规则，`Map.get` 和普通属性读取各自保留原协议。 |
| 对象、接口、交叉类型 | 描述数据的输入生成结构记录，按需区分只读结果与可构造输入。合并交叉成员时同时满足各组成声明。带行为、递归身份或需要回传的对象可生成宿主句柄。接口和类型参数在 JS 中擦除。 |
| 数组、元组、字典 | `ReadonlyArray<T>` 公开只读元素，允许写入的数组保留元素不变性。元组保留位置、长度及可选项。一个元组参数发射一个 JS 实参，展开参数依据 rest 声明处理。字典按键域和值域生成索引访问，缺键按声明及已知宿主读取协议处理。 |
| 有限字面量、枚举、联合 | 封闭字符串域保留每个 wire 值。普通选项字段中的有限数字联合保留所有声明值，以静态成员向 JavaScript 传入原数值；具名 TypeScript 数值枚举保留枚举成员。互不可赋值的分支优先用 C# 原生 union。分支可相互赋值且需要精确选择时使用带标签的宿主契约。允许多种输入调用方式时可用重载。输出联合只允许读取各分支共有的成员，或依据已证明的判别值收窄。 |
| `null`、`undefined`、可省略 | 参数缺席、对象键缺席、值为 `null` 和读取时的 `undefined` 分开记录。末尾省略减少 JS 实参数量，具名后参前的空位发射 `undefined`，显式 `null` 保留。只读可缺省值可在 C# 观察为 `null`，用空值判断保留 `0`、`false` 与空字符串。若调用需区分两种空值，须有能表达该区别的输入契约。 |
| 泛型、索引访问、映射、条件及模板字面量类型 | 先按下一节解析其类型关系。封闭后回到本表，可保留的开放关系生成受约束泛型。仅凭 `any`、`unknown` 或任意字符串不能产生具体的结果元素、属性或插值键。 |
| `unknown`、`any`、`never` 与类型谓词 | 输入域允许任意值时，可公开能由现有宿主表示的输入。输出域未知时可只保留同一值的传递能力，具体成员操作需有声明。联合中的 `never` 分支可消去。类型谓词可公开布尔结果，进一步的 C# 类型收窄须有对应的宿主判别协议。 |
| 函数、重载、命名空间、构造签名 | 独立函数从 ESM 入口导入。对象方法、可调用对象和构造器分别保留绑定接收者、调用和 `new` 的协议。对照 Jazor 已有 lowering，只有可端到端发射的操作才进入公开契约。 |

同一命名类型跨调用传递时，比较解析后的包与声明身份、泛型实参、可读写成员和用途。例如 date-fns 的 `IntervalToDuration` 返回值可以直接交给接受同一时长结构的 `FormatDuration`。若接收方能写入比结果视图更宽的值，则不能据此共享可写类型。Monaco 的模型、DOM 元素及 Vue ref 通过同一宿主句柄传递。强类型转发通常只需要生成 C# 签名，JavaScript 无需复制对象。[共享类型与宿主发射](../../src/Jazor.Npm/NpmValueProjection.cs)

Jazor.CLR 的内部值载体由静态适配签名推导，继续由核心编译器管理。npm 投影采用公开的 JavaScript 宿主契约，例如 TypeScript 的 Date 对应 ECMAScript.Date。跨语言调用使用 Number 或 BigInt 时，整数位宽、溢出与窄化仍遵循 Jazor 的使用点规则。[宿主类型清单](../../src/Jazor.Npm/WebIdlCarriers.cs) · [CLR 类型映射原则](../../src/Jazor.Compiler/ImplementationPrinciples.md)

对于 `T | undefined`，先确定 `T` 的声明域。引用类型可映射为可空引用，值类型需要 `Nullable<T>` 及相应的值类型约束。无约束的 C# `T?` 在 `T = double` 时无法表示缺值。优先保留单一泛型入口，只对实际影响缺省读取的独立槽位划分类别。若读写须使用不同视图，可由可区分的选项类型或签名承载。单靠 `where` 和返回类型不能区分 C# 重载。独立槽位分别求解，公开签名按可观察差异合并，不预生成所有标量的笛卡儿积。

### 对象上的可选泛型字段

对于 `interface Draft<T> { seed: T; value?: T }`，生成的 `Value` 属性保持类型 `T`，`HasValue` 查询对象自身是否有 `value` 键。构造时只指定 `Seed` 会省略该键。写入 `0`、`false` 或 DTO 会创建该键，回传记录时保留原对象。读取缺席的字段会抛出带字段名的错误。作者可以用 `draft.HasValue ? draft.Value : draft.Seed` 提供默认值。若上游已有 `hasValue`，原成员保留 `HasValue`，存在性检查生成 `HasValue_2`。

当声明为 `value?: T | null` 时，字段有三种状态。先用 `HasValue` 判断是否提供，再读 `Value`。提供了显式 `null` 时读取结果为 `null`，有值时读 `Value.Value` 得到 `T`。其 C# 表示为 `ECMAScript.NullableValue<T>?`，初始化可直接赋 `T` 或 `null`，运行时仍传原始 JS 值。对于普通 `value?: T`，只要类型实参本身允许 `null`（例如 `Draft<double?>`），显式赋 `null` 同样会保留该键。

这条规则适用于命名泛型数据记录与有限键的 `Pick`、`Partial<Pick<…>>`。已定型的记录作为必填实参时可以提供泛型推断依据，即使它的所有字段都缺席。仅写 `new()` 仍需由其他实参或显式类型实参确定 `T`。上游把可选字段改为必填字段后，重新生成的契约会要求调用方初始化它。[声明及组件用例](../../src/Jolt.Npm/verify.cs) · [独立 DLL 与运行用例](../../scripts/csharp/verify-jolt-public-projection.cs) · [缓存验收](../../scripts/csharp/verify-jolt-projection-cache.cs)

## 泛型、依赖关系与重载选择

1. **绑定开放参数。** 以声明及其作用域内的位置识别类型参数。别名解引用，同名的内层参数遮蔽外层。把参数引用递归穿过回调、Promise、ref、数组、命名类型实参和记录成员。已支持的直接传递形式归入这一条规则。带有具体类型、约束、默认值或条件运算的位置保留各自含义。
2. **代入与默认。** 先使用显式实参，再使用调用可推断的实参，最后使用适用的声明默认值。回调 `(input: S) => R` 可以独立决定 `R`。`Promise<R>`、`Ref<R>` 与 `R` 对应不同的作者操作。原生 Promise 会采用另一个 Promise 的最终结果，因此声明中直接嵌套的两层 Promise 不能承诺两次可观察的兑现。
3. **键与字段关联。** `K extends keyof T` 确定合法单键，`T[K]` 绑定同一记录的字段类型。有限具体键可生成字面量或类型化重载。对于应用自定义记录，可使用属性选择器表示 key 与值的关联。递归路径还须由声明或有类型的适配器给出分段和编码协议，数组索引、点分字段和整串字面键分别处理。
4. **条件与映射。** 对已知的有限判别值分别代入原声明，按 TS 的条件、映射修饰符和重载顺序求返回类型。动态判别值公开所有可能分支都允许的操作。开放条件仅在保留其相关关系或可证明各分支给出同一操作时开放。符号关系由 checker 提供，具体示例调用只验证所选封闭分支。
5. **决定 C# 入口。** 先保留所有可表达原重载的原始顺序及调用域，再按 C# 可区分的签名合并。参数类型、泛型元数和合法传参方式参与重载选择，返回类型与可空引用标注不能单独区分。C# 擦除后冲突时，结果相同可合并，返回依赖字面量时可生成带固定输入的命名入口。较早 TS 重载可能命中时，只公开已确定的共同结果。真实导出名优先。

**递归记录。** 处理 `Tree<T> { value: T; children: readonly Tree<T>[] }` 时先登记 `Tree` 的声明和形参。再次遇到同一声明，成员类型只携带声明身份和本次类型实参。由此 `root.Children[0].Value` 与 `root.Value` 都是 `T`，两个包导入同一声明时也使用同一个节点类型。相互引用的记录沿用这一规则。整条环路中若只传递、重排已有类型槽位或代入原始标量，可能访问到的实例化是有限的。`Tree<T>` 回到 `Tree<readonly T[]>` 会在每次遍历后继续增加一层类型，需要另行处理。能否从调用实参推断 `T`，依据可达的数据字段和回调返回决定。

**可省略的布尔判别。** 对 `select<B extends boolean = false>(enabled?: B): B extends true ? Detail : number`，分别解析 `select(true)`、`select(false)` 和 `select()`。前两种调用将字面量写回原位置。第三种调用让 checker 在省略实参的条件下推断返回类型，发射时保持原有的 JS 实参数量。若包把类型默认值改成 `true`，省略入口的返回类型和对应的源码缓存键随之改变。没有声明默认值时，省略调用可能产生联合结果，只有可忠实表示的结果才进入 C#。单签名的特化还需检查每个保留的参数，重载存在竞争时须按原声明顺序独立判定。

**具名后参与中间空位。** 以 `useStorage(key, initial, storage?, options?)` 为例，手写参考允许作者选择默认存储并自定义选项。对应的 C# 写法是 `UseStorage("count", 5d, options: new() { WriteDefaults = false })`，发射四个实参，第三位为 `undefined`。只写 key 和初值时发射两个实参。投影器要把每种允许省略的调用与上游声明的顺序、参数域和结果一起核对。较短重载与较长重载的结果不同时，应保留它们各自的调用范围，尤其要检查“第一个可选参数缺席、下一个参数存在”能命中哪条声明。该判断适用于具有相同可选参数结构的包。
6. **确定失败范围。** 未知的输出成员可留在 JS 对象上，其他有类型的成员继续可读。无法提供的必填参数、没有明确调用协议的签名或无法证明的读写关系，限制相应调用。缺少上游声明时可由项目提供窄 `.d.ts` 或有类型的 ESM 适配器，复用同一投影路径。

有限映射以 checker 实例化后的成员为准。例如 `Partial<Pick<T, K>>` 保留选中的键和值类型，并给每个结果成员加上可缺席标记。`Readonly` 作用于声明指定的层级。`A & B` 的同名可写属性必须同时满足两侧契约。若输入联合的不同分支分别要求 `{ x: number }` 与 `{ y: string }`，公开的构造方式应能保证至少满足其中一支。将二者合成所有属性都可省略的记录会错误接受 `{}`。

每次代入后按完整的可观察签名去重，包括泛型绑定、参数域、必填与可省略的位置、读写权限、返回契约以及 JS 参数排列。对于输入只是多种表示而结果相同的情况，先尝试一个闭合 union。只有委托推断、目标类型初始化或结果差异需要多个入口时再生成重载。这样两个互相独立的联合参数通常只需一个签名，单次 TS 选择得到的相关分支仍作为一个整体保存。

### 声明如何决定生成结果

对一个导出，先在每个原始重载的作用域内沿参数和返回类型收集约束，再决定生成哪种 C# 表示。下表用同一个泛型连接多个位置，说明每步需要保留下来的信息。

| 决策顺序 | 可用于决定结果的信息 | 举例 |
| --- | --- | --- |
| 1. 识别身份 | 解引用后的声明符号、泛型所属声明及槽位、标准库或宿主符号 | 两处都引用同一个 `S` 才共享类型参数。包内声明的 `Promise` 按该包自己的成员和调用协议解析。 |
| 2. 确定谁提供类型 | 显式类型实参、应用提供的实参、回调返回、TS 默认值 | `select: (s: S) => R` 可以从 lambda 推断 `R`。只出现在返回值且无默认值的 `R`，需要另有依据给出作者可用的返回类型。 |
| 3. 确定对值的操作 | 对同一槽位汇总输入、输出、可写位置、缺值及宿主身份 | `(v: V) => Promise<D>` 与两个可缺省的 `Ref` 分别要求保持 `V` 和 `D`。在可读可写 ref 上分别核对读取类型和 setter 接受的类型。 |
| 4. 选择调用形式 | 由 TS 重载顺序、默认值和有限判别决定的合法组合 | 分页选项不含 `select` 时保留默认数据形状。加入必填 `Select` 的选项记录，可将回调结果与返回对象的 `Data.Value` 绑定。 |
| 5. 生成并复用契约 | 规范化后的签名、命名类型和 Jazor 已支持的使用点操作 | 记录、委托、宿主句柄和参数属性进入生成源码。构建公开 DLL 后，另一项目可从成员元数据恢复原 ESM 导入及参数传递方式。 |

开放签名的依据必须能随其允许的所有 C# 类型实参一起成立。原声明保留了类型参数身份时直接使用该关系。需要查询 TypeScript 的条件结果时，对所公开的封闭分支分别求值。若只有具体样本的结果一致，仅能作为这些样本的回归证据。后续将分页、表单等读取器中重复的槽位传递、数组元素和可缺省 ref 识别迁入公共规则时，以此决定能移除哪些专项分支。


## 调用链中的类型契约

Jazor 按实际包、导出名和声明身份共享命名类型。例如，由 date-fns 返回的时长可原样传给接受该时长类型的导出，生成的 JS 传递同一个对象。对 Vue ref 也是如此。如果上游声明把读写类型分开，C# 的 `Value` 读取结果，`WriteValue` 使用上游 setter 接受的类型。

属性选择器可以表达 npm 声明中的键和值关联。例如 `K extends keyof T` 和 `T[K]` 指向同一记录。若字段的实际 JS 名称为 `pricing.total`，`Fixture.Assign(entry, x => x.FlatTotal, 0)` 将整个 `"pricing.total"` 作为一个键发给 npm。需要解析数组索引或递归路径的 API 使用各自声明的路径协议。[属性选择器](../../src/Jazor.Compiler/PropertyPathSelector.cs) · [独立消费者示例](../../scripts/csharp/verify-jolt-public-projection.cs)

## 结构稳定的代码缓存

缓存共享可生成的 C# 声明，键包括所选包身份、声明关系和投影规则。某个工作区的声明变化只使引用该声明的结果失效。原始文件的导航路径按消费项目解析，具体 C# 类型实参和属性选择仍由 Roslyn 在调用处绑定。[缓存验证](../../scripts/csharp/verify-jolt-projection-cache.cs)

## 实施与验收

新增投影时，用真实包声明验证生成的 C# 和运行行为，再用另一个包或本地等价声明核对通用规则。出现无法表示的必填参数、重载竞争或不明确的宿主协议时，应在相应调用报告诊断。使用场景可通过窄的 `.d.ts` 或有类型的 ESM 适配器提供可检查的契约。[包声明回归](../../src/Jolt.Npm/verify.cs) · [真实包运行用例](../../scripts/csharp/fixtures/jolt-npm-runtime/App.jazor)

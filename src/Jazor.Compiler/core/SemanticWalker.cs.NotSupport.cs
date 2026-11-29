// File: SemanticWalker.cs.NotSupport.cs
// Purpose: Centralizes explicit failures for Roslyn operations outside the current compiler contract.
// fail-fast 诊断是产品边界的一部分；本文件防止未知语义悄悄落成看似可运行的原始 JavaScript。
using Acornima.Ast;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System.Collections.Generic;

namespace Jazor.Compiler;

/// <summary>
/// 集中处理当前编译器明确不支持的 Roslyn operation。
/// </summary>
/// <remarks>
/// 这些 visitor 有意快速失败并给出语义边界，而不是返回近似 AST。
/// JavaScript 看起来能表达某个语法，不代表它能表达对应的 C# 求值、类型或运行时协议。
/// </remarks>
public partial class SemanticWalker
{
	/// <summary>
	/// 处理 Stop 操作（编译器内部）
	/// 这是编译器内部使用的操作，不对应具体的 C# 语法
	/// 转换结果：不支持
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitStop(IStopOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "Stop operations are compiler-internal and not supported in JavaScript conversion.");

	/// <summary>
	/// 处理 End 操作（编译器内部）
	/// 这是编译器内部使用的操作，不对应具体的 C# 语法
	/// 转换结果：不支持
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitEnd(IEndOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "End operations are compiler-internal and not supported in JavaScript conversion.");

	/// <summary>
	/// 处理事件触发操作
	/// C# 示例：
	/// MyEvent?.Invoke(args);  // 触发事件
	/// 转换结果：不支持，JavaScript 事件模型与 C# 多播事件模型根本不同
	/// 原因：C# 事件支持多播委托、线程安全访问和弱引用，而 JavaScript 事件是简单的回调函数模式
	/// 替代方案：在 JavaScript 中使用自定义事件发射器模式或观察者模式
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitRaiseEvent(IRaiseEventOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "Raising events is not supported in JavaScript conversion.");

	/// <summary>
	/// 处理 For-To 循环操作（VB.NET 特有）
	/// VB.NET 示例：
	/// For i = 1 To 10
	///     Console.WriteLine(i)
	/// Next
	/// 转换结果：不支持，请使用标准 for 循环
	/// 原因：VB.NET 的 For-To 循环语法是 VB.NET 特有的，JavaScript 没有对应的语法结构
	/// 替代方案：使用 JavaScript 的 for 循环：for (let i = 1; i <= 10; i++) { console.log(i); }
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitForToLoop(IForToLoopOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "For-To loops are not supported in JavaScript conversion.");

	/// <summary>
	/// 处理动态对象创建操作
	/// C# 示例：
	/// dynamic arg = GetArgument();
	/// var obj = new Box(arg);            // 运行时选择构造函数
	/// 转换结果：不支持，JavaScript 的动态性与 C# dynamic 语义不同
	/// 原因：C# 动态绑定语义（运行时解析、重载决策、动态分派）与 JavaScript 静态分派模型根本不可通约
	/// 替代方案：使用静态类型实参，让 C# 在编译时选择构造函数。
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitDynamicObjectCreation(IDynamicObjectCreationOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "Dynamic object creation is not supported. Use a statically typed argument so C# can select the constructor.");

	/// <summary>
	/// 处理动态成员引用操作
	/// C# 示例：
	/// dynamic obj = GetDynamicObject();
	/// var value = obj.SomeMember;         // 动态成员访问
	/// 转换结果：不支持，需要编译时确定成员信息
	/// 原因：C# 动态绑定语义（运行时解析、重载决策、动态分派）与 JavaScript 静态分派模型根本不可通约
	/// 替代方案：在 C# 类型或宿主绑定上声明成员。
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitDynamicMemberReference(IDynamicMemberReferenceOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "Dynamic member references are not supported. Declare the member on a concrete type, interface or host binding.");

	/// <summary>
	/// 处理动态方法调用操作
	/// C# 示例：
	/// dynamic obj = GetDynamicObject();
	/// obj.SomeMethod(arg1, arg2);         // 动态方法调用
	/// 转换结果：不支持，需要编译时确定方法签名
	/// 原因：C# 动态绑定语义（运行时解析、重载决策、动态分派）与 JavaScript 静态分派模型根本不可通约
	/// 替代方案：使用有具体参数类型的方法或委托。
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitDynamicInvocation(IDynamicInvocationOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "Dynamic method invocations are not supported. Use a typed receiver and arguments, or call a typed delegate.");

	/// <summary>
	/// 处理动态索引器访问操作
	/// C# 示例：
	/// dynamic obj = GetDynamicObject();
	/// var value = obj["key"];             // 动态索引器访问
	/// obj[0] = newValue;                  // 动态索引器赋值
	/// 转换结果：不支持，需要编译时确定索引器类型
	/// 原因：C# 动态绑定语义（运行时解析、重载决策、动态分派）与 JavaScript 静态分派模型根本不可通约
	/// 替代方案：使用有静态类型的索引器、数组或字典。
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitDynamicIndexerAccess(IDynamicIndexerAccessOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "Dynamic indexer access is not supported. Use a typed indexer, array or dictionary.");

	/// <summary>
	/// 处理取地址运算符操作
	/// C# 示例：
	/// unsafe {
	///     int x = 42;
	///     int* ptr = &x;                   // 获取变量地址
	/// }
	/// JS 模块没有 CLR 存储地址。需要回写时可使用受支持的 ref/out，处理字节可使用类型化数组。
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitAddressOf(IAddressOfOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "Address of operator is not supported. JavaScript modules cannot expose a CLR memory address.");

	/// <summary>
	/// 处理捕获异常操作（编译器内部）
	/// 这是编译器内部使用的操作，表示在 catch 块中捕获的异常
	/// 转换结果：不支持
	/// 原因：编译器内部操作，不对应具体的 C# 语法，无法转换为 JavaScript
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitCaughtException(ICaughtExceptionOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "Caught exception operations are not supported in JavaScript conversion.");

	/// <summary>
	/// 处理静态本地初始化信号量操作（编译器内部）
	/// 这是编译器内部使用的操作，用于线程安全的静态变量初始化
	/// 转换结果：不支持
	/// 原因：编译器内部操作，用于线程安全的静态变量初始化，而 JavaScript 是单线程的
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitStaticLocalInitializationSemaphore(IStaticLocalInitializationSemaphoreOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "Static local initialization semaphore operations are not supported in JavaScript conversion.");

	/// <summary>
	/// 处理流匿名函数操作（编译器内部）
	/// 这是编译器内部使用的操作，用于数据流分析中的匿名函数
	/// 转换结果：不支持
	/// 原因：编译器内部操作，用于数据流分析，不对应具体的 C# 语法，无法转换为 JavaScript
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitFlowAnonymousFunction(IFlowAnonymousFunctionOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "Flow anonymous function operations are not supported in JavaScript conversion.");

	/// <summary>
	/// 处理范围 case 子句操作（VB.NET 特有）
	/// VB.NET 示例：
	/// Select Case value
	///     Case 1 To 10
	///         DoSomething()
	/// End Select
	/// 转换结果：不支持
	/// 原因：VB.NET 特有的范围 case 子句需要复杂的范围检查逻辑，JavaScript 没有对应的语法
	/// 替代方案：在 JavaScript 中使用 if 语句和范围检查：if (value >= 1 && value <= 10) { doSomething(); }
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitRangeCaseClause(IRangeCaseClauseOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "Range case clause operations are not supported in JavaScript conversion.");

	/// <summary>
	/// 处理流捕获操作（编译器内部）
	/// 这是编译器内部使用的操作，用于数据流分析
	/// 转换结果：不支持
	/// 原因：编译器内部操作，用于数据流分析，不对应具体的 C# 语法，无法转换为 JavaScript
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitFlowCapture(IFlowCaptureOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "Flow capture operations are not supported in JavaScript conversion.");

	/// <summary>
	/// 处理流捕获引用操作（编译器内部）
	/// 这是编译器内部使用的操作，用于数据流分析
	/// 转换结果：不支持
	/// 原因：编译器内部操作，用于数据流分析，不对应具体的 C# 语法，无法转换为 JavaScript
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitFlowCaptureReference(IFlowCaptureReferenceOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "Flow capture reference operations are not supported in JavaScript conversion.");

	/// <summary>
	/// 处理关系 case 子句操作（VB.NET 特有）
	/// VB.NET 示例：
	/// Select Case value
	///     Case Is > 10
	///         DoSomething()
	/// End Select
	/// 转换结果：不支持
	/// 原因：VB.NET 特有的关系 case 子句无法直接转换为 JavaScript
	/// 替代方案：在 JavaScript 中使用 if 语句和条件判断：if (value > 10) { doSomething(); }
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitRelationalCaseClause(IRelationalCaseClauseOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "Relational case clause operations are not supported in JavaScript conversion.");

	/// <summary>
	/// 处理 ReDim 操作（VB.NET 特有）
	/// VB.NET 示例：
	/// ReDim array(10)         // 重新设置数组大小
	/// ReDim Preserve array(20) // 保留数据同时重新设置大小
	/// 转换结果：不支持
	/// 原因：这是 VB.NET 特有功能，JavaScript 没有对应的语法
	/// 替代方案：在 JavaScript 中使用数组方法调整大小：array.length = 10 或使用 slice/splice
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitReDim(IReDimOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "ReDim operations are not supported in JavaScript conversion.");

	/// <summary>
	/// 处理 ReDim 子句操作（VB.NET 特有）
	/// VB.NET 示例：
	/// ReDim array1(10), array2(20) 中的每个数组重新定义
	/// 转换结果：不支持
	/// 原因：这是 VB.NET 特有功能，JavaScript 没有对应的语法
	/// 替代方案：在 JavaScript 中使用数组方法调整大小：array1.length = 10; array2.length = 20;
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitReDimClause(IReDimClauseOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "ReDim clause operations are not supported in JavaScript conversion.");

	/// <summary>
	/// 处理插值字符串处理器创建操作
	/// C# 示例：
	/// public void WriteInterpolated([InterpolatedStringHandler] ref CustomHandler handler) { ... }
	/// WriteInterpolated($"Hello {name}!"); // 触发处理器创建
	/// 转换结果：不支持
	/// 原因：插值字符串处理器的自定义 AppendLiteral/AppendFormatted 调用链无法在 JavaScript 端重现
	/// 替代方案：在 JavaScript 中使用模板字符串：`Hello ${name}!`
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitInterpolatedStringHandlerCreation(IInterpolatedStringHandlerCreationOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "Interpolated string handler creation operations are not supported in JavaScript conversion.");

	/// <summary>
	/// 处理多个插值字符串转换到自定义 handler 时产生的拼接操作。
	/// 该 operation 是 handler conversion 协议的一部分，不能按普通字符串拼接处理。
	/// </summary>
	/// <param name="operation">当前访问的 operation</param>
	/// <param name="argument">当前转换上下文</param>
	/// <returns>不返回；始终报告不支持</returns>
	public override Node? VisitInterpolatedStringAddition(IInterpolatedStringAdditionOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "Interpolated string addition operations are not supported in JavaScript conversion because they belong to custom interpolated string handler conversions.");

	/// <summary>
	/// 处理插值字符串追加操作
	/// C# 示例：
	/// 在插值字符串处理器中追加内容的操作
	/// 转换结果：不支持
	/// 原因：插值字符串追加操作属于处理器框架的一部分，其语义依赖于处理器上下文
	/// 替代方案：在 JavaScript 中使用模板字符串或字符串拼接
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitInterpolatedStringAppend(IInterpolatedStringAppendOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "Interpolated string append operations are not supported in JavaScript conversion.");

	/// <summary>
	/// 处理插值字符串处理器参数占位符操作
	/// C# 示例：
	/// 插值字符串处理器中的参数占位符（编译器内部）
	/// 转换结果：不支持
	/// 原因：插值字符串处理器参数占位符是编译器内部操作，无法转换
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitInterpolatedStringHandlerArgumentPlaceholder(IInterpolatedStringHandlerArgumentPlaceholderOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "Interpolated string handler argument placeholder operations are not supported in JavaScript conversion.");

	/// <summary>
	/// 处理集合表达式元素占位符操作
	/// C# 15 集合表达式构造参数会在 CollectionBuilder 的构造参数中使用该 Roslyn 内部占位符。
	/// Jazor 从 ICollectionExpressionOperation.Elements 降低源码元素；该占位符不应作为独立运行时值发射。
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
#pragma warning disable RSEXPERIMENTAL006
	public override Node? VisitCollectionExpressionElementsPlaceholder(ICollectionExpressionElementsPlaceholderOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "Collection expression elements placeholder operations are compiler-internal and not supported in JavaScript conversion.");
#pragma warning restore RSEXPERIMENTAL006

	/// <summary>
	/// 处理函数指针调用操作
	/// C# 示例：
	/// unsafe {
	///     delegate*<int, int> ptr = &MyMethod;
	///     int result = ptr(42);    // 函数指针调用
	/// }
	/// 转换结果：不支持
	/// JS 函数没有 CLR 函数指针的调用约定。需传递回调时使用 Func 或 Action。
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitFunctionPointerInvocation(IFunctionPointerInvocationOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "Function pointer invocations are not supported. Use a typed delegate such as Func or Action for JavaScript callbacks.");

	/// <summary>
	/// 处理内联数组访问操作
	/// C# 示例：
	/// [System.Runtime.CompilerServices.InlineArray(10)]
	/// struct Buffer { private int _element0; }
	/// // buffer[0] 访问 Buffer 的内联元素
	/// 转换结果：不支持
	/// 原因：JavaScript 无法保留 CLR 固定布局和引用语义
	/// 替代方案：在 JavaScript 中使用普通数组或 TypedArray 处理高性能场景
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitInlineArrayAccess(IInlineArrayAccessOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "Inline array access is not supported because it requires CLR fixed-length storage, bounds checks and reference aliasing. Use an ordinary array or a typed host buffer.");

	/// <summary>
	/// 处理 IInvalidOperation，它包装了在当前上下文中无法用单一类型表示其结果的操作。
	/// 此方法会尝试解包结合语法节点和子操作实现语义的精准匹配（不支持dynamic，不用考虑这个）。
	/// 在诊断器没有异常的情况下，理论上不会触发这个方法
	/// </summary>
	/// <param name="operation">当前访问的 IInvalidOperation。</param>
	/// <param name="argument">当前访问的 operation 的根 operation。</param>
	/// <returns>转换后的 Acornima AST Node。</returns>
	public override Node? VisitInvalid(IInvalidOperation operation, SenseArgument argument)
		=> HandleTransformationFailure<Node>(operation, "Invalid operations are not supported in JavaScript conversion.");
}

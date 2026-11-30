namespace Jazor.CLR;

/// <summary>
/// System.IDisposable 模块映射规则
///
/// 目标支持面：
/// - IDisposable.Dispose()
/// </summary>
[ECMAScriptModule("./clr/System/IDisposableModule.js")]
[Jazor(Op.Alias, "System.IDisposable", "Object")]
public static class IDisposableModule
{
	internal static void EnsureDisposableInstance(object instance)
	{
		if (instance is null)
			throw new Error("NullReferenceException: instance is null.");
	}

	/// <summary>
	/// C#: disposable.Dispose()
	/// 源码类的接口槽由编译器命名；宿主资源沿用其 dispose 方法。
	/// </summary>
	[Jazor(Op.Import, "System.IDisposable.Dispose()")]
	public static void _6f97d94b6f2e4bc1(object instance)
	{
		EnsureDisposableInstance(instance);

		var key = Reflect.Has(instance, "$jazor$Dispose") ? "$jazor$Dispose" : "dispose";
		if (Reflect.Has(instance, key))
		{
			var dispose = Reflect.Get(instance, key);
			Reflect.Apply(dispose!, instance, []);
		}
	}
}

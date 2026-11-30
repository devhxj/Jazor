namespace Jazor.CLR;

/// <summary>
/// System.IAsyncDisposable 模块映射规则
///
/// 当前仅开放接口释放调度入口；await using lowering 由 compiler 侧单独决定是否启用。
/// </summary>
[ECMAScriptModule("./clr/System/IAsyncDisposableModule.js")]
[Jazor(Op.Alias, "System.IAsyncDisposable", "Object")]
public static class IAsyncDisposableModule
{
	internal static void EnsureDisposableInstance(object instance)
	{
		if (instance is null)
			throw new Error("NullReferenceException: instance is null.");
	}

	/// <summary>
	/// C#: disposable.DisposeAsync()
	/// 源码类的接口槽由编译器命名；宿主资源沿用其 disposeAsync 方法。
	/// </summary>
	[Jazor(Op.Import, "System.IAsyncDisposable.DisposeAsync()")]
	public static object _d17f7fbf9eb14eef(object instance)
	{
		EnsureDisposableInstance(instance);

		var key = Reflect.Has(instance, "$jazor$DisposeAsync") ? "$jazor$DisposeAsync" : "disposeAsync";
		if (Reflect.Has(instance, key))
		{
			var disposeAsync = Reflect.Get(instance, key);
			var result = Reflect.Apply(disposeAsync!, instance, []);
			return Promise.Resolve(result);
		}

		return Promise.Resolve();
	}
}

namespace Jero.Core.Attribute;

/// <summary>
/// 种子数据特性
/// </summary>
[SuppressSniffer]
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public class SeedDataAttribute(int orderNo) : System.Attribute
{
	/// <summary>
	/// 排序（越大越后执行）
	/// </summary>
	public int Order { get; set; } = orderNo;
}

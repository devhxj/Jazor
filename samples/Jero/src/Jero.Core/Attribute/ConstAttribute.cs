namespace Jero.Core.Attribute;

/// <summary>
/// 常量特性
/// </summary>
[SuppressSniffer]
[AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
public class ConstAttribute(string name) : System.Attribute
{
	public string Name { get; set; } = name;
}

namespace Jero.Core.Attribute;

/// <summary>
/// 自定义规范化结果特性
/// </summary>
[SuppressSniffer]
[AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
public class CustomUnifyResultAttribute(string name) : System.Attribute
{
	public string Name { get; set; } = name;
}

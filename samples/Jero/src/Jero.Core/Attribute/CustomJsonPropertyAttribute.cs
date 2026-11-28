namespace Jero.Core.Attribute;

/// <summary>
/// 自定义Json转换字段名
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public class CustomJsonPropertyAttribute(string name) : System.Attribute
{
	public string Name { get; } = name;
}

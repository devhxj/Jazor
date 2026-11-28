namespace Jero.Core.Attribute;

/// <summary>
/// 枚举拓展主题样式
/// </summary>
[SuppressSniffer]
[AttributeUsage(AttributeTargets.Enum | AttributeTargets.Field)]
public class ThemeAttribute(string theme) : System.Attribute
{
	public string Theme { get; private set; } = theme;
}

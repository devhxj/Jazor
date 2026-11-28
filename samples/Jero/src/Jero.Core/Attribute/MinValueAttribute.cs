namespace Jero.Core.Attribute;

/// <summary>
/// 最小值校验
/// </summary>
/// <remarks>
/// 最小值
/// </remarks>
/// <param name="value"></param>
[SuppressSniffer]
public class MinValueAttribute(double value) : ValidationAttribute
{
	private double MinValue { get; set; } = value;

	/// <summary>
	/// 最小值校验
	/// </summary>
	/// <param name="value"></param>
	/// <returns></returns>
	public override bool IsValid(object? value)
    {
        return value == null || Convert.ToDouble(value) > this.MinValue;
    }

    /// <summary>
    /// 错误信息
    /// </summary>
    /// <param name="name"></param>
    /// <returns></returns>
    public override string FormatErrorMessage(string name) => base.FormatErrorMessage(name);
}

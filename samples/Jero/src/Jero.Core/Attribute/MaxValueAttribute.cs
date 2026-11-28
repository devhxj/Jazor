namespace Jero.Core.Attribute;

/// <summary>
/// 最大值校验
/// </summary>
/// <remarks>
/// 最大值
/// </remarks>
/// <param name="value"></param>
[SuppressSniffer]
public class MaxValueAttribute(double value) : ValidationAttribute
{
	private double MaxValue { get; } = value;

	/// <summary>
	/// 最大值校验
	/// </summary>
	/// <param name="value"></param>
	/// <returns></returns>
	public override bool IsValid(object? value)
    {
        return value == null || Convert.ToDouble(value) <= this.MaxValue;
    }

    /// <summary>
    /// 错误信息
    /// </summary>
    /// <param name="name"></param>
    /// <returns></returns>
    public override string FormatErrorMessage(string name) => base.FormatErrorMessage(name);
}

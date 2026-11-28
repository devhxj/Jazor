namespace Jero.Core.Utils;

/// <summary>
/// 设置状态输入参数
/// </summary>
public class BaseStatusInput : BaseIdInput
{
    /// <summary>
    /// 状态
    /// </summary>
    [Jero.Core.Attribute.Enum]
    public StatusEnum Status { get; set; }
}
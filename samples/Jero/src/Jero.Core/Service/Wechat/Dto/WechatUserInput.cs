using Jero.Core.Utils;

namespace Jero.Core.Service.Wechat.Dto;

public class WechatUserInput : BasePageInput
{
    /// <summary>
    /// 昵称
    /// </summary>
    public string NickName { get; set; } = string.Empty;
    /// <summary>
    /// 手机号码
    /// </summary>
    public string Mobile { get; set; } = string.Empty;
}

public class DeleteWechatUserInput : BaseIdInput
{
}
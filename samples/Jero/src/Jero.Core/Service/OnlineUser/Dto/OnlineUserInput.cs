using Jero.Core.Utils;

namespace Jero.Core.Service.OnlineUser.Dto;

public class PageOnlineUserInput : BasePageInput
{
    /// <summary>
    /// 账号名称
    /// </summary>
    public string UserName { get; set; } = string.Empty;
    /// <summary>
    /// 真实姓名
    /// </summary>
    public string RealName { get; set; } = string.Empty;
    /// <summary>
    /// 租户Id
    /// </summary>
    public long TenantId { get; set; }
}
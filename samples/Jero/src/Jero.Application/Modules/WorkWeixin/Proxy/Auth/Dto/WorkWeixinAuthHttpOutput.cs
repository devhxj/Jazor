using Jero.Application.Modules.WorkWeixin.Utils;
using System.Text.Json.Serialization;

namespace Jero.Application.Modules.WorkWeixin.Proxy.Auth.Dto;

public class AuthAccessTokenHttpOutput : BaseWorkOutput
{
    /// <summary>
    /// 获取到的凭证
    /// </summary>
    [JsonPropertyName("access_token")]
    public string AccessToken { get; set; } = string.Empty;

    /// <summary>
    /// 凭证的有效时间（秒）
    /// </summary>
    [JsonPropertyName("expires_in")]
    public int ExpiresIn { get; set; }
}

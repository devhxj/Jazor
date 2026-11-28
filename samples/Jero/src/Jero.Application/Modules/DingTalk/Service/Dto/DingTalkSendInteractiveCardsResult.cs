namespace Jero.Application.Modules.DingTalk.Service.Dto;

public class DingTalkSendInteractiveCardsResult
{
    /// <summary>
    /// 用于业务方后续查看已读列表的查询key
    /// </summary>
    public string ProcessQueryKey { get; set; } = string.Empty;
}

namespace Jero.Core.Service.User.Dto;

/// <summary>
/// 系统用户菜单快捷导航输入
/// </summary>
public class UserMenuInput
{
    /// <summary>
    /// 收藏菜单Id集合
    /// </summary>
    public List<long> MenuIdList { get; set; } = [];
}
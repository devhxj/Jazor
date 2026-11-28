using Jero.Core.Attribute;

namespace Jero.Application.Modules.DingTalk.Const;

/// <summary>
/// 钉钉相关常量
/// </summary>
[Const("钉钉相关常量")]
public class DingTalkConst
{
    /// <summary>
    /// API分组名称
    /// </summary>
    public const string GroupName = "DingTalk";

    /// <summary>
    /// 姓名
    /// </summary>
    public const string NameField = "sys00-name";

    /// <summary>
    /// 手机号
    /// </summary>
    public const string MobileField = "sys00-mobile";

    /// <summary>
    /// 工号
    /// </summary>
    public const string JobNumberField = "sys00-jobNumber";

    /// <summary>
    /// 主部门Id
    /// </summary>
    public const string DeptId = "sys00-mainDeptId";

    /// <summary>
    /// 主部门
    /// </summary>
    public const string Dept = "sys00-mainDept";

    /// <summary>
    /// 职位
    /// </summary>
    public const string Position = "sys00-position";
}
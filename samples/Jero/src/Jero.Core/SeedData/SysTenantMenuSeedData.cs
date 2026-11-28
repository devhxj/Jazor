using Jero.Core.Const;
using Jero.Core.Service.Tenant;
using Jero.Core.SqlSugar;
using Jero.Core.Utils;

namespace Jero.Core.SeedData;

/// <summary>
/// 系统租户菜单表种子数据
/// </summary>
[IgnoreUpdateSeed]
public class SysTenantMenuSeedData : ISqlSugarEntitySeedData<SysTenantMenu>
{
    /// <summary>
    /// 种子数据
    /// </summary>
    /// <returns></returns>
    public IEnumerable<SysTenantMenu> HasData()
    {
        return App.GetService<SysTenantService>().GetTenantDefaultMenuList()
            .Select(u => new SysTenantMenu
            {
                Id = CommonUtil.GetFixedHashCode("" + SqlSugarConst.DefaultTenantId + u.MenuId, 1300000000000),
                TenantId = SqlSugarConst.DefaultTenantId,
                MenuId = u.MenuId
            });
    }
}
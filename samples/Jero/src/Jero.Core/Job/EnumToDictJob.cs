using Jero.Core.Service.Enum;
using Jero.Core.Service.Enum.Dto;
using Jero.Core.Utils;

namespace Jero.Core.Job;

/// <summary>
/// 枚举转字典
/// </summary>
[JobDetail("job_EnumToDictJob", Description = "枚举转字典", GroupName = "default", Concurrent = false)]
[PeriodSeconds(1, TriggerId = "trigger_EnumToDictJob", Description = "枚举转字典", MaxNumberOfRuns = 1, RunOnStart = true)]
public class EnumToDictJob : IJob
{
    private readonly IServiceScopeFactory _scopeFactory;
    private const string DefaultTagType = null;
    private const int OrderOffset = 10;

    public EnumToDictJob(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public async Task ExecuteAsync(JobExecutingContext context, CancellationToken stoppingToken)
    {
        var originColor = Console.ForegroundColor;
        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.WriteLine($"【{DateTime.Now}】系统枚举转换字典");

        using var serviceScope = _scopeFactory.CreateScope();
        var db = serviceScope.ServiceProvider.GetRequiredService<ISqlSugarClient>().CopyNew();

        var sysEnumService = serviceScope.ServiceProvider.GetRequiredService<SysEnumService>();
        var sysDictTypeList = GetDictByEnumType(sysEnumService.GetEnumTypeList());

        // 校验枚举类命名规范，字典相关功能中需要通过后缀判断是否为枚举类型
        Console.ForegroundColor = ConsoleColor.Red;
        foreach (var dictType in sysDictTypeList.Where(x => !x.Code.EndsWith("Enum")))
            Console.WriteLine($"【{DateTime.Now}】系统枚举转换字典的枚举类名称必须以Enum结尾: {dictType.Code} ({dictType.Name})");
        sysDictTypeList = sysDictTypeList.Where(x => x.Code.EndsWith("Enum")).ToList();

        Console.ForegroundColor = ConsoleColor.Yellow;
        try
        {
            await SyncAsync(db, sysDictTypeList, stoppingToken);
        }
        catch (Exception error)
        {
            Log.Error($"系统枚举转换字典操作错误：{error.Message}\n堆栈跟踪：{error.StackTrace}", error);
            throw;
        }
        finally
        {
            Console.ForegroundColor = originColor;
        }
    }

    internal static async Task SyncAsync(SqlSugarClient db, List<SysDictType> types, CancellationToken cancellationToken)
    {
        await db.BeginTranAsync();
        try
        {
            await SyncEnumToDictInfoAsync(db, types);
            // Storageable 的 Any(predicate) 搜索整批记录，比较内容前先匹配当前行的键。
            var typeStorage = await db.Storageable(types)
                .SplitUpdate(row => row.Any(existing => existing.Id == row.Item.Id &&
                    (existing.Name != row.Item.Name || existing.Code != row.Item.Code ||
                     existing.Remark != row.Item.Remark || existing.OrderNo != row.Item.OrderNo ||
                     existing.Status != row.Item.Status || existing.SysFlag != row.Item.SysFlag ||
                     existing.IsTenant != row.Item.IsTenant)))
                .SplitInsert(row => !row.Any())
                .ToStorageAsync();
            if (typeStorage.InsertList.Count > 0)
                await typeStorage.AsInsertable.ExecuteCommandAsync(cancellationToken);
            if (typeStorage.UpdateList.Count > 0)
                await typeStorage.AsUpdateable.ExecuteCommandAsync(cancellationToken);
            Console.WriteLine($"【{DateTime.Now}】系统枚举类转字典类型数据: 插入{typeStorage.InsertList.Count}条, 更新{typeStorage.UpdateList.Count}条, 共{types.Count}条。");

            var values = types.SelectMany(type => type.Children).ToList();
            var valueStorage = await db.Storageable(values)
                .WhereColumns(row => new { row.DictTypeId, row.Value })
                .SplitUpdate(row => row.Any(existing => existing.DictTypeId == row.Item.DictTypeId && existing.Value == row.Item.Value &&
                    (existing.Label != row.Item.Label || existing.Code != row.Item.Code)))
                .SplitInsert(row => !row.Any())
                .ToStorageAsync();
            if (valueStorage.InsertList.Count > 0)
                await valueStorage.AsInsertable.ExecuteCommandAsync(cancellationToken);
            if (valueStorage.UpdateList.Count > 0)
                await valueStorage.AsUpdateable.UpdateColumns(row => new { row.Label, row.Code, row.Value }).ExecuteCommandAsync(cancellationToken);
            Console.WriteLine($"【{DateTime.Now}】系统枚举项转字典值数据: 插入{valueStorage.InsertList.Count}条, 更新{valueStorage.UpdateList.Count}条, 共{values.Count}条。");
            await db.CommitTranAsync();
        }
        catch
        {
            await db.RollbackTranAsync();
            throw;
        }
    }

    /// <summary>
    /// 用于同步枚举转字典数据
    /// </summary>
    /// <param name="db"></param>
    /// <param name="list"></param>
    private static async Task SyncEnumToDictInfoAsync(SqlSugarClient db, List<SysDictType> list)
    {
        var codeList = list.Select(x => x.Code).ToList();
        foreach (var dbDictType in await db.Queryable<SysDictType>().ClearFilter().Where(x => codeList.Contains(x.Code)).ToListAsync() ?? new())
        {
            var enumDictType = list.First(x => x.Code == dbDictType.Code);
            if (enumDictType.Id == dbDictType.Id)
            {
                // 字典值表字段改变后每条字典值记录会多出一条，此处用于删除多余的字典值数据
                var dataValueList = enumDictType.Children.Select(e => e.Value).ToList();
                await db.Deleteable<SysDictData>().Where(x => x.DictTypeId == dbDictType.Id && !dataValueList.Contains(x.Value)).ExecuteCommandAsync();
                continue;
            }

            // 数据不一致则删除
            await db.Deleteable<SysDictData>().Where(x => x.DictTypeId == dbDictType.Id).ExecuteCommandAsync();
            await db.Deleteable<SysDictType>().Where(x => x.Id == dbDictType.Id).ExecuteCommandAsync();
            Console.WriteLine($"【{DateTime.Now}】删除字典数据: {dbDictType.Name}-{dbDictType.Code}");
        }
    }

    /// <summary>
    /// 枚举信息转字典
    /// </summary>
    /// <param name="enumTypeList"></param>
    /// <returns></returns>
    private List<SysDictType> GetDictByEnumType(List<EnumTypeOutput> enumTypeList)
    {
        var orderNo = 1;
        var list = new List<SysDictType>();
        foreach (var type in enumTypeList)
        {
            var dictType = new SysDictType
            {
                Id = 900000000000 + CommonUtil.GetFixedHashCode(GetPersistedEnumKey(type.TypeFullName)),
                SysFlag = YesNoEnum.Y,
                Code = type.TypeName,
                Name = type.TypeDescribe,
                Remark = type.TypeFullName
            };
            dictType.Children = type.EnumEntities.Select(x => new SysDictData
            {
                Id = dictType.Id + orderNo++,
                DictTypeId = dictType.Id,
                Code = x.Name,
                Label = x.Describe,
                Value = x.Value.ToString(),
                OrderNo = x.Value + OrderOffset,
                TagType = x.Theme != "" ? x.Theme : DefaultTagType
            }).ToList();
            list.Add(dictType);
        }
        return list;
    }

    // 字典主键按类型名计算。保留首次入库时的键，避免命名空间调整触发删除和重建。
    internal static string GetPersistedEnumKey(string fullName) => fullName switch
    {
        _ when fullName.StartsWith("Jero.Core.Enum.", StringComparison.Ordinal) => "Jero.Core." + fullName["Jero.Core.Enum.".Length..],
        "Jero.Application.Modules.ApprovalFlow.Enum.FlowTypeEnum" => "Jero.Plugin.ApprovalFlow.FlowTypeEnum",
        "Jero.Application.Modules.DingTalk.Enum.DingTalkConversationTypeEnum" => "Jero.Plugin.DingTalk.DingTalkConversationTypeEnum",
        "Jero.Application.Modules.GoView.Enum.GoViewProStateEnum" => "Jero.Plugin.GoView.GoViewProStateEnum",
        "Jero.Application.Modules.K3Cloud.Service.Dto.ErpLoginResultTypeEnum" => "Jero.Application.Modules.K3Cloud.Service.ErpLoginResultTypeEnum",
        _ => fullName
    };
}

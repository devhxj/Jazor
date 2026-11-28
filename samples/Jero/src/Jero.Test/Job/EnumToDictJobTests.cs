using Jero.Application.Modules.ApprovalFlow.Enum;
using Jero.Application.Modules.DingTalk.Enum;
using Jero.Application.Modules.GoView.Enum;
using Jero.Application.Modules.K3Cloud.Service.Dto;
using Jero.Core.Enum;
using Jero.Core.Entity;
using Jero.Core.Job;
using SqlSugar;
using System.Reflection;
using Xunit;

namespace Jero.Test.Job;

public class EnumToDictJobTests
{
    [Theory]
    [InlineData(typeof(AccountTypeEnum), "Jero.Core.AccountTypeEnum")]
    [InlineData(typeof(FlowTypeEnum), "Jero.Plugin.ApprovalFlow.FlowTypeEnum")]
    [InlineData(typeof(DingTalkConversationTypeEnum), "Jero.Plugin.DingTalk.DingTalkConversationTypeEnum")]
    [InlineData(typeof(GoViewProStateEnum), "Jero.Plugin.GoView.GoViewProStateEnum")]
    [InlineData(typeof(ErpLoginResultTypeEnum), "Jero.Application.Modules.K3Cloud.Service.ErpLoginResultTypeEnum")]
    [InlineData(typeof(DayOfWeek), "System.DayOfWeek")]
    public void GetPersistedEnumKey_PreservesDictionaryIdentity(Type enumType, string expectedKey)
    {
        Assert.Equal(expectedKey, EnumToDictJob.GetPersistedEnumKey(enumType.FullName!));
    }

    [Fact]
    public async Task SyncAsync_WritesOnlyChangedEnumRows()
    {
        using var db = new SqlSugarClient(new ConnectionConfig
        {
            ConnectionString = "Data Source=:memory:",
            DbType = DbType.Sqlite,
            InitKeyType = InitKeyType.Attribute,
            ConfigureExternalServices = new ConfigureExternalServices
            {
                EntityService = (member, column) =>
                {
                    if (new NullabilityInfoContext().Create(member).WriteState == NullabilityState.Nullable)
                        column.IsNullable = true;
                }
            }
        });
        db.Ado.Connection.Open();
        db.CodeFirst.InitTables<SysDictType, SysDictData>();
        var updates = new List<string>();
        db.Aop.OnLogExecuting = (sql, _) =>
        {
            if (sql.TrimStart().StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase))
                updates.Add(sql);
        };

        List<SysDictType> Types() =>
        [
            new()
            {
                Id = 100,
                Code = "ExampleEnum",
                Name = "Example",
                Children =
                [
                    new() { Id = 101, DictTypeId = 100, Value = "1", Label = "One", Code = "First" },
                    new() { Id = 102, DictTypeId = 100, Value = "2", Label = "Two", Code = "Second" }
                ]
            }
        ];

        var cancellationToken = TestContext.Current.CancellationToken;
        await EnumToDictJob.SyncAsync(db, Types(), cancellationToken);
        Assert.Equal(2, await db.Queryable<SysDictData>().CountAsync(cancellationToken));
        await EnumToDictJob.SyncAsync(db, Types(), cancellationToken);
        Assert.Empty(updates);

        await db.Updateable<SysDictData>().SetColumns(row => new SysDictData { Label = "Edited", TagType = "warning" })
            .Where(row => row.Id == 101).ExecuteCommandAsync(cancellationToken);
        updates.Clear();
        await EnumToDictJob.SyncAsync(db, Types(), cancellationToken);

        Assert.Single(updates);
        var corrected = await db.Queryable<SysDictData>().InSingleAsync(101);
        Assert.Equal("One", corrected.Label);
        Assert.Equal("warning", corrected.TagType);
        Assert.Equal("Two", (await db.Queryable<SysDictData>().InSingleAsync(102)).Label);

        var changed = Types();
        changed[0].Children.RemoveAt(1);
        await EnumToDictJob.SyncAsync(db, changed, cancellationToken);
        Assert.Equal(new long[] { 101 }, await db.Queryable<SysDictData>().Select(row => row.Id).ToArrayAsync());

        changed[0].Id = 200;
        changed[0].Children[0].Id = 201;
        changed[0].Children[0].DictTypeId = 200;
        await EnumToDictJob.SyncAsync(db, changed, cancellationToken);
        Assert.Equal(new long[] { 200 }, await db.Queryable<SysDictType>().Select(row => row.Id).ToArrayAsync());
        Assert.Equal(new long[] { 201 }, await db.Queryable<SysDictData>().Select(row => row.Id).ToArrayAsync());
    }
}

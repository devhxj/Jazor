# 检查公共 API 的变化

发布前，比较本次构建的程序集与仓库保存的 API 签名。这样可以发现应用正在调用的方法被移除、改名或改变参数的情况。宿主 API 和各绑定包的大致范围见[公共 API 索引](./public-api-baseline.md)。

## 生成并比较签名

在仓库根目录运行：

```sh
dotnet build Jazor.slnx -c Release
dotnet run --file scripts/csharp/inspect-public-api.cs -- --configuration Release --output artifacts/api/public-api.md
dotnet run --file scripts/csharp/compare-public-api.cs -- --current artifacts/api/public-api.md --baseline docs/03-guides/public-api-baseline.snapshot.md --approved-removals docs/03-guides/public-api-reviewed-removals.snapshot.md --output artifacts/api/public-api-compatibility.md
```

打开 `artifacts/api/public-api-compatibility.md`。新增签名会列在报告中。删除或改变现有签名时，如果旧签名尚未获准移除，比较命令会失败。已批准的删除也会出现在报告中。

## 处理差异

- 意外改变了 API 时，修正实现后重新构建并比较。
- 有意移除或重命名时，审阅影响、记录已批准移除的签名，并在 CHANGELOG 写清旧调用应改成什么。按[版本规则](./release-and-versioning.md)选择发布版本。
- 只比较工具从真实程序集生成的签名。两个 `.snapshot.md` 文件分别保存[冻结基线](./public-api-baseline.snapshot.md)和[已审阅移除项](./public-api-reviewed-removals.snapshot.md)。替换基线会使旧调用的差异从报告中消失。

[持续集成检查](../../.github/workflows/quality-gates.yml) · [发布前的完整验证](../04-roadmap/current-status.md#发布前怎么验证)

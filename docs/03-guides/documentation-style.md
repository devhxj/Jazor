# 编写和检查文档

先确定读者要完成什么。用“运行计数器”“发布 ASP.NET Core 应用”这样的标题。第一次出现 Jolt、Emit 或 SSR 时，用一句话说清它在这一步做什么。

## 写一篇 C# 教程

1. 开头用一句话写出完成后能看到的结果。列出实际需要的 SDK、项目和工具。
2. 让读者知道从哪个目录开始，打开哪个文件。如果两种开发方式都适用，分别给出 Visual Studio 启动项目和终端命令。
3. 用一个可以照着做的例子贯穿步骤。写明检查结果的方法，比如“单击 **Increment**，数字从 0 变为 1”。
4. 把可选配置和设计原理链接到参考页。一个事实只维护一处。写作范例见 [Microsoft Learn 的 ASP.NET Core 入门](https://learn.microsoft.com/zh-cn/training/modules/build-your-first-aspnet-core-web-app/)。

## 选择放置位置

| 内容 | 放在哪里 |
| --- | --- |
| 从哪里开始、选哪个样例 | [文档首页](../README.md)和样例目录的 README |
| 如何做、参数怎么填 | [使用指南](./README.md) |
| 为什么这样工作、支持哪些用法 | [架构说明](../02-architecture/README.md)或相应项目的 README |
| 当前限制和接下来的工作 | [当前状态](../04-roadmap/current-status.md)和仓库 issue |
| 某一版改了什么、怎样升级 | [CHANGELOG](../../CHANGELOG.md)；旧版细节可链接到对应 Git tag |

安装命令使用与[样例](../../samples/Directory.Build.props)相同的已发布包版本。SDK 以 [global.json](../../global.json) 为准，第三方依赖保留各自版本。已完成的计划、单次跑分和测试计数可以从 Git 或 CI 查到。

## 验证改动

从仓库根目录运行以下命令。第一条检查仓库内链接、标题锚点和安装版本。第二条从 Markdown 生成 Wiki 目录。

```sh
dotnet run --file scripts/csharp/verify-documentation.cs
dotnet run --file scripts/csharp/wiki-import-docs.cs
```

链接或版本不对时，第一条命令会打印文件和行号，并将结果写入 `artifacts/documentation/report.json`。绑定库的 XML 注释和上游许可证另有[维护说明](./js-resource-binding.md)。

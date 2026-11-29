# 在受支持平台上运行 NodeApi 工具链

当前构建、依赖恢复和 SSR 使用进程内 `Microsoft.JavaScript.NodeApi`、LibNode、固定 pnpm API 与 Vite/Vue API。所选版本集中在 [Directory.Build.props](../../Directory.Build.props)，运行时约束见 [Jazor.NodeHost](../../src/Jazor.NodeHost/README.md)。

## 当前运行条件

- 使用 [global.json](../../global.json) 选择的 .NET 正式 SDK；原生 union 编写仍使用 C# preview 语言模式。
- Windows 必须运行当前输出中 `CETCompat=false` 的 apphost。仓库和 NuGet 消费者的构建配置负责设置，不修改系统设置。
- Jazor 维护的安装、转译、开发服务器和 SSR 路径直接调用 API，不启动 Node、npm、pnpm、tsc 或 Deno CLI，也不在 API 失败时切换到命令行。
- `pnpm-lock.yaml` 是依赖锁；共享 store 由 `JazorPnpmStoreDirectory` 或 Emit `--pnpm-store` 指定。应用配置和锁文件保持作者所有权。
- LibNode 提供 `win-x64`、`win-arm64`、`linux-x64` 和 `linux-arm64` 原生资产。Linux 需要 glibc 2.35 或更新版本和系统 OpenSSL 3。

## 平台与部署

可将静态浏览器产物部署到其他静态文件服务器。服务器端执行 Emit 或 SSR 时需要上述受支持平台。

交叉发布时，Emit 选用构建机的原生库，NuGet 选用部署目标的原生库。跨 CPU 架构发布时，使用 `PlatformTarget=AnyCPU` 干净重建，确保 Emit 可以加载应用的托管程序集。

pnpm 安装 API 不提供即时终止：进入原生安装后，取消会等待实际操作完成再传播。依赖恢复不执行 lifecycle shell scripts。`package.json` 中的标准 scripts 可描述前端项目用途，但 Jazor 不把任意 shell script 解释为可执行的内嵌 API。

## 验证工具链

在仓库根目录运行以下命令，依次检查 WebIDL 采集、NodeApi 管线与 NuGet Release 消费者：

```bash
dotnet run --file scripts/csharp/verify-webidl-nodeapi.cs
dotnet run --file scripts/csharp/verify-nodeapi-pipeline.cs
dotnet run --file scripts/csharp/test-dotnet.cs -- --project emit-consumer-release
```

仓库工具项目通过 `dotnet run --file scripts/csharp/restore-node-project.cs -- <directory>` 恢复依赖。跨平台验证由 [NodeApi workflow](../../.github/workflows/nodeapi-verify.yml)记录实际组合，Windows 发布消费者由[官方发布工作流](../../.github/workflows/nuget-publish-ref.yml)在上传前执行。

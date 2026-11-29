# 1,000 行带 key 的列表生产基线

两份页面共用数据、事件回调、CSS、入口和 `pnpm-lock.yaml`。Jolt 使用 `@foreach` 和 `@key`，SFC 使用 Vue 的生产 SFC 编译器编译 `v-for` 和 `:key`。两份页面都通过 Vite 8.2.0 生产构建，使用 Vue 3.5.42。

## 复现

```powershell
dotnet build src/Jolt.Cli/Jolt.Cli.csproj -c Release
dotnet run --file samples/Jolt.Counter/benchmark-keyed-rows.cs -- "$PWD/src/Jolt.Cli/bin/Release/net11.0/Jolt.Cli.exe" "<Chrome 或 Chromium 的绝对路径>" "$PWD/.tmp/keyed-rows.json"
```

每批使用一个全新的 Chrome 配置和同一个浏览器标签页。每轮分别打开各版本页面。两份页面交替先测版本，传入第四个参数指定旧版 Jolt apphost 时，同一批按六种排列轮换测量候选版、旧版和 SFC。每份页面预热 6 次，再采样 24 次。JSON 记录全部样本、环境、采样顺序，以及夹具、锁文件、生产 JavaScript 和 CLI 的 SHA-256。p50 和 p95 按最近秩取样。

挂载从 Vue 应用创建起测到 `mount()` 返回。其余操作从程序触发按钮点击起测到 `nextTick()`，包括响应式状态更新、渲染和 DOM 提交。页面模块预先加载，计时区间止于 DOM 提交，绘制和时钟外的断言另计。JavaScript 字节数覆盖页面的全部生产 JavaScript，gzip 逐文件采用 .NET `CompressionLevel.SmallestSize`。源映射和共享 CSS 独立于这些体积指标。

每次采样都断言完整行顺序、文本、已有行的 DOM 对象身份和事件次数。修改第 500 号键对应行的显示值和首部插入分别观察到一行发生 DOM 变化。倒序让 1,000 行发生 DOM 移动，并复用全部 1,001 行。修改和插入时在原有行的输入框核对焦点与草稿。倒序前把焦点移到插入的行，核对 Vue 保留在原处的节点仍承载焦点和草稿。该场景的焦点断言覆盖倒序中留在原处的节点。

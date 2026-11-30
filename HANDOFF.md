# Jazor 编译器 issue 修复交接

交接日期为 2026-11-30，接手基线为 `origin/main` 的 `172691b1636f09b582ac38f4653f55061670b495`。

#83、#84、#135 均已推送并在 GitHub 关闭。编写本文前，本地 `main` 与远端一致，工作区干净。两次提交的用户可见变更见 [CHANGELOG 的 Unreleased 条目](./CHANGELOG.md#2026-11-30)。

## 已交付的行为

| Issue | 提交 | 接手时应保留的行为 |
| --- | --- | --- |
| [#83 自定义 Range 索引器](https://github.com/devhxj/Jazor/issues/83) | `4635dfee` | `items[1..^2]`、开放范围和保存到变量中的 `Range` 都传给 Roslyn 选中的访问器。写入按接收者、起点、终点、右值、setter 的顺序执行。赋值表达式返回传给 setter 的值。 |
| [#84 列表模式中的 Range 切片](https://github.com/devhxj/Jazor/issues/84) | `4635dfee` | `items is [1, .. var rest, 9]` 依次检查长度、首元素、切片和末元素。切片 getter 收到 `1..^1`。首元素失败会跳过切片，末元素失败时切片已经执行。`[1, .., 9]` 跳过切片 getter。 |
| [#135 跨模块静态字段写入](https://github.com/devhxj/Jazor/issues/135) | `172691b1` | 消费模块可以读取声明模块刚写入的值。对导入字段直接赋值、更新、解构写入或通过 `ref` / `out` 回写，编译器都在字段引用处报告只读绑定。需要修改时，调用声明模块提供的方法或属性 setter。 |

## 从哪里看代码

- **索引器读写。** 从 `VisitPropertyReference` 和 `BuildPropertySetterAssignment` 进入。复合赋值要在读之前保存接收者和索引，即使右值重新给这两个局部变量赋值，setter 仍要写回原目标。空条件读取要在求范围边界之前判断接收者。回归用例也覆盖了数组和字符串原有的切片行为。[读取实现](./src/Jazor.Compiler/core/SemanticWalker.cs.Reference.cs) · [写入实现](./src/Jazor.Compiler/core/SemanticWalker.cs.Ordinary.cs) · [运行回归](./src/Jazor.CompilerTest/AstConverterRangeIndexerTests.cs)
- **列表模式。** `BuildListPatternSliceAccess` 构造传给访问器的 `Range`，末端即使为 `^0` 也保留从末尾计数的标志。普通 DLL 的访问器依赖从 Roslyn 模式节点收集。要核对顺序，可运行 `ConvertModule_RangeListPattern_MatchesClrAccessorOrderAndEndpoints`，它会将同一份源码在 CLR 与 NodeApi 上的结果和访问轨迹逐项比较。[模式实现](./src/Jazor.Compiler/core/SemanticWalker.cs.Pattern.cs) · [普通 DLL 依赖收集](./src/Jazor.Compiler/OrdinaryLibraryImportPlan.cs) · [对照测试](./src/Jazor.CompilerTest/AstConverterRuntimeClassScenarioTests.cs)
- **跨模块字段。** 赋值、解构和调用方的 `ref` / `out` 回写共用 `RejectImportedFieldWrite`。双模块测试覆盖声明方更新、消费方读取、只读 `in` 实参以及右值求值次数。[字段写入检查](./src/Jazor.Compiler/core/SemanticWalker.cs.Ordinary.cs) · [实参处理](./src/Jazor.Compiler/core/SemanticWalker.cs.Argument.cs) · [双模块运行回归](./src/Jazor.CompilerTest/AstConverterImportedFieldTests.cs)

## 验证与复跑

最终基线已通过 Release 解决方案构建，0 个警告、0 个错误。下表是本次交接从上一次运行的 TRX 核对的结果。报告保存在原工作区的 `.tmp/issue-completion-review/repair/`，新检出可用下方命令重新生成。

| 检查 | 结果 | 报告文件 |
| --- | ---: | --- |
| Jazor.CompilerTest 全项目 | 11,238 / 11,238 通过 | `field-release-compiler.trx` |
| Jolt.Compiler.Test 全项目 | 255 / 255 通过 | `field-release-jolt.trx` |
| #135 定向回归（已包含在编译器全项目内） | 11 / 11 通过 | `import-field-focused.trx` |

在仓库根目录打开 PowerShell，使用 `global.json` 选定的 .NET SDK。本次使用 11.0.100。NodeApi 运行回归通过进程内 LibNode 执行 JavaScript。Windows 下给 Jolt 验证使用工作区内可写的临时目录。

```powershell
dotnet build Jazor.slnx -c Release --verbosity quiet

$reports = '.tmp/issue-completion-review/repair'
dotnet test src/Jazor.CompilerTest/Jazor.CompilerTest.csproj -c Release --no-build --logger 'trx;LogFileName=field-release-compiler.trx' --results-directory $reports

$testTemp = [System.IO.Directory]::CreateDirectory((Join-Path $PWD '.tmp/jolt-range-temp')).FullName
$env:TEMP = $testTemp
$env:TMP = $testTemp
$env:SystemTemp = $testTemp
dotnet test src/Jolt.Compiler.Test/Jolt.Compiler.Test.csproj -c Release --no-build --logger 'trx;LogFileName=field-release-jolt.trx' --results-directory $reports
```

## #82 自定义 foreach 解构

普通类的 `foreach` 实例解构每轮按 Roslyn 选中的方法取出 `out` 值，嵌套调用从左到右执行。全弃元仍调用方法，异常跳过当轮循环体，闭包保留当轮的变量。普通 DLL 的隐式解构方法也进入依赖收集。[循环实现](./src/Jazor.Compiler/core/SemanticWalker.cs.Loop.cs) · [普通 DLL 运行回归](./src/Jazor.CompilerTest/OrdinaryLibraryImportTests.cs)

`ConvertModule_CustomForEachDeconstruction_MatchesExplicitBodyAndClr` 用同一份源码在 CLR 和进程内 NodeApi 上对照循环头和循环体首句的嵌套解构，检查调用轨迹、异常、闭包、`continue` 和 `break`。解构赋值也修正了嵌套结果缓存和局部变量声明。含无类型 `null` 字面量的元组按 Roslyn 绑定的目标类型获取字段名。[对照测试](./src/Jazor.CompilerTest/AstConverterRuntimeClassScenarioTests.cs)

Release 解决方案构建为 0 警告、0 错误。编译器全项目 11,243 项通过，包含下列过滤器选中的 203 项。Jolt 编译器全项目 255 项通过。两套全量均为 0 跳过。报告保存在 `.tmp/issue82-tests/`。

```powershell
dotnet test src/Jazor.CompilerTest/Jazor.CompilerTest.csproj -c Release --no-build --filter 'FullyQualifiedName~Deconstruct|FullyQualifiedName~SemanticWalkerLoopTest' --logger 'trx;LogFileName=foreach-focused-final.trx' --results-directory .tmp/issue82-tests
```

## #80 扩展方法解构

解构声明、已有目标赋值和 `foreach` 都能调用 Roslyn 选中的静态扩展 `Deconstruct`，包括嵌套调用。接收者作为第一个实参求值一次，可为 `null`。对属性赋值时，先求值左侧接收者和索引，再求值右侧并解构，最后顺序调用 setter。赋值表达式的返回元组保留弃元对应的值。需要数值或自定义转换的输出槽位在目标处报告诊断，可先用 `var` 接收再转换。[解构实现](./src/Jazor.Compiler/core/SemanticWalker.cs.Tuple.cs)

`ConvertModule_SourceExtensionDeconstruction_MatchesClrDispatchAndEvaluationOrder` 对照 CLR 和 NodeApi 的完整调用轨迹，覆盖命名空间、重载、实例方法优先级、`null`、嵌套结果与副作用。`Generator_NestedExtensionDeconstruction_RecoversOrdinaryDllMethods` 分别通过解构赋值和循环头执行普通 DLL 中的两层静态扩展方法。[源码运行回归](./src/Jazor.CompilerTest/AstConverterRuntimeClassScenarioTests.cs) · [普通 DLL 回归](./src/Jazor.CompilerTest/OrdinaryLibraryImportTests.cs)

Release 构建 0 警告、0 错误。编译器全项目 11,247 项通过，包含定向复跑的 285 项。Jolt 全量复跑 255 项通过，0 跳过，最终报告为 `jolt-final.trx`。此前的 `jolt-release.trx` 是中止运行产生的部分报告。Jolt 夹具从用户级 npm 配置指定的淘宝镜像下载 Vue 包，最终全量用时 28 分 56 秒。当前报告目录为 `.tmp/issue80-tests/`。在 Release 构建完成后运行：

```powershell
$reports = '.tmp/issue80-tests'
dotnet test src/Jazor.CompilerTest/Jazor.CompilerTest.csproj -c Release --no-build --filter 'FullyQualifiedName~Deconstruct|FullyQualifiedName~SemanticWalkerTupleTest|FullyQualifiedName~CompilerCoverage98BoundaryTests|FullyQualifiedName~CompilerInternalBoundaryContractTests' --logger 'trx;LogFileName=extension-focused.trx' --results-directory $reports
dotnet test src/Jazor.CompilerTest/Jazor.CompilerTest.csproj -c Release --no-build --logger 'trx;LogFileName=compiler-release.trx' --results-directory $reports
```

## #100 结构化对象初始化器的计算键

#100 的实现基线为 `32684943`。例如，对声明了 `this[string key]` 的 record，`new R { [key] = 1 }` 现在生成 `{ [key]: 1 }`。集合初始化器也支持 Roslyn 选中的双参数实例 `Add`。编译器和分析器共用键类型判断。变量键必须由字符串、数值或 `ECMAScript.Symbol` 参数承接。[初始化器实现](./src/Jazor.Compiler/core/SemanticWalker.cs.Creation.cs) · [键类型判断](./src/Jazor.Compiler/Util.cs)

进程内 NodeApi 用例逐项核对键、值和 spread 的执行轨迹，以及重名覆盖、Symbol 标识和 `"__proto__"` 自有属性。Vue 字典省略静态 `null` 条目时仍执行键表达式。另有用例检查推导出的 props 与同名键变量共存时的覆盖顺序、键的源码位置，以及数值转换诊断。[编译器回归](./src/Jazor.CompilerTest/SemanticWalkerComputedObjectKeyTests.cs) · [分析器回归](./src/Jazor.EmitTest/StructuralInitializerAnalyzerTests.cs)

Release 解决方案构建为 0 警告、0 错误。编译器全量 11,252 项通过，其中 33 项另行定向复跑通过。分析器定向 1 项、Jolt 的 `NpmValueTests` 20 项均通过，所有运行均为 0 跳过。本轮 Jolt 只复跑上述定向用例。报告位于 `.tmp/issue100-tests/`。在仓库根目录复跑：

```powershell
$reports = '.tmp/issue100-tests'
dotnet build Jazor.slnx -c Release --no-restore --verbosity quiet
dotnet test src/Jazor.CompilerTest/Jazor.CompilerTest.csproj -c Release --no-build --filter 'FullyQualifiedName~EmitsComputedProperty|FullyQualifiedName~SemanticWalkerComputedObjectKeyTests|FullyQualifiedName~StructuralRecordDynamicIndexerInitializer|FullyQualifiedName~StaticNullLiteral|FullyQualifiedName~SemanticWalkerNumericObjectKeyProtocolTests' --logger 'trx;LogFileName=focused-final.trx' --results-directory $reports
dotnet test src/Jazor.CompilerTest/Jazor.CompilerTest.csproj -c Release --no-build --logger 'trx;LogFileName=compiler-release.trx' --results-directory $reports
dotnet test src/Jazor.EmitTest/Jazor.EmitTest.csproj -c Release --no-build --filter 'FullyQualifiedName~StructuralInitializerAnalyzerTests' --logger 'trx;LogFileName=analyzer.trx' --results-directory $reports
dotnet test src/Jolt.Compiler.Test/Jolt.Compiler.Test.csproj -c Release --no-build --filter 'FullyQualifiedName~NpmValueTests' --logger 'trx;LogFileName=jolt-values.trx' --results-directory $reports
```

## 下一位接手人

#82 和 #80 已推送至 `32684943`。#100 之后的议题尚未指定。

此前 Git HTTPS 推送曾间歇报 `Recv failure: Connection was aborted`。最终用 `git.exe -c http.sslBackend=schannel push origin main` 成功。遇到同样情况，先比较 `git.exe rev-parse HEAD` 与 `gh api repos/devhxj/Jazor/git/ref/heads/main --jq .object.sha`，确认远端是否已经收到提交，再决定是否重试。

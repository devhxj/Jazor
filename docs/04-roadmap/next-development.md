# 下一阶段

以下工作尚待验证。已发布的功能见[当前支持范围](./current-status.md)。

## Jolt 开发顺序

1. **缩短编辑器诊断延迟。** 修改 Vue 组件的参数类型后，测量引用它的 `.jazor` 文件多久才显示新诊断。分别检查未保存的文件和重新从磁盘打开的文件。[混编编辑示例](../../samples/Jolt.Mixed/EditFeedback-baseline.md)
2. **加快长列表更新。** 比较插入和倒序操作，既看耗时，也检查原有行、焦点和组件状态是否保留。[列表对照示例](../../samples/Jolt.Counter/KeyedRows-baseline.md)
3. **补全 Jero 业务验证。** 验证登录、后端写入和插件流程，并在真实页面上测量从保存到浏览器更新的时间。[Jero](../../samples/Jero/README.md)

## 编译器和类库

从实际调用遇到的限制中选取构造、类型判断或接口调用的用例。把同一段代码分别放在 .NET 和生成的 JavaScript 中运行，比较结果、调用顺序和副作用。[受限的 C# 写法](./csharp-syntax-gap-audit.md)

## npm 和服务器端渲染

新增 npm 类型映射时，用锁定版本的库、真实参数及返回值验证，并检查声明改变后编辑器是否刷新。服务端渲染还需要覆盖首屏状态过期，以及浏览器接管页面时是否重复执行业务操作。[npm 库用例](../02-architecture/npm-projection-coverage.md) · [SSR 示例](../../samples/Jolt.Mixed.Ssr/README.md)

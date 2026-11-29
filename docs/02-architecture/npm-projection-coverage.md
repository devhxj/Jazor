# Vue 应用库投影验收

Vue、Vue Router、Pinia、Pinia Testing 与 Vue Devtools 继续维护手写绑定。以下应用库从锁定版本的公开 TypeScript 声明投影，仓库的旧手写绑定用于对照典型调用。投影算法见 [npm 投影规则](./npm-projection-rules.md)。

| npm 库 | 代表性验收 |
| --- | --- |
| date-fns | 同一 Interval 或 Duration 在多个导出间传递。对照 ISO 格式、locale 以及集合结果。 |
| VueUse | 验证 ref 读写、存储的零值、DOM 事件参数与卸载清理，以及 Promise 拒绝原值。 |
| Floating UI | DOM 与 Vue 入口共享 middleware。校验箭头坐标、锚点更换与滚动监听清理。 |
| VeeValidate | 校验输入和提交记录的类型关系、字段错误、字段选择器和异步规则。验证缺失值与零值、假值可区分。 |
| Vue I18n | 验证组合式及 Legacy 模式、locale 切换、格式化、命名和位置参数及复数。 |
| Vue Query | 验证查询与提交类型、精确和前缀失效、跨页竞态、数字游标及缓存结果。 |
| Monaco | 在浏览器验证模型、编辑器和 worker 同步，核对订阅清理、按 owner 的 marker、主题及资源释放。 |

## 投影边界

对照脚本按导出、重载和成员报告有证据的读取、写入与调用，并用独立 Roslyn 消费者从 DLL 绑定同一批调用。编译覆盖与运行覆盖分别报告。真实 ESM、浏览器、worker 或 SSR 由相应夹具证明。[七库对照](../../scripts/csharp/verify-jolt-binding-projection.cs) · [独立消费者](../../scripts/csharp/verify-jolt-public-projection.cs) · [运行夹具](../../scripts/csharp/verify-jolt-npm-runtime.cs) · [Monaco 浏览器夹具](../../scripts/csharp/fixtures/jolt-monaco-browser/)

后续按实际消费者处理日期子类与上下文、其他 DOM 事件目标与剪贴板授权、表单动态路径及运行时 schema、Composer 泛型键与参数组合。增加规则时以同构改名正例和最小负例验证声明关系，并复验缓存失效和编辑器定位。[缓存验证](../../scripts/csharp/verify-jolt-projection-cache.cs)

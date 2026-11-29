# ECMAScript.FloatingUi

此项目保留 @floating-ui/vue / @floating-ui/dom 的旧版 C# 绑定，供已有消费者维护和仓库回归验证。
新项目在应用的 package.json 和 pnpm-lock.yaml 中声明并锁定 npm 依赖，再按 [Jolt 作者指南](../../docs/03-guides/jolt-authoring.md) 使用类型投影。

维护旧绑定时，以本项目的 manifest.json、inventory.json 和源码为准。生成入口见 [generate-floating-ui.cs](../../scripts/csharp/generate-floating-ui.cs)。
验证应用实际使用的 npm 投影见 [Jolt npm metadata](../Jolt.Npm/README.md)。

<div align="center">

[![Today's Verse](https://v2.jinrishici.com/one.svg?font-size=20&spacing=2&color=Chocolate)](https://v2.jinrishici.com/one.svg?font-size=20&spacing=2&color=Chocolate)

<h1>Jazor</h1>

<p><strong>Compile C# modules to ECMAScript with Jazor and build Vue applications in C# with Jolt.</strong></p>

<p>
  <a href="https://dotnet.microsoft.com/"><img alt=".NET 11" src="https://img.shields.io/badge/.NET-11-512BD4?logo=dotnet&amp;logoColor=white" /></a>
  <a href="https://www.nuget.org/packages/Jazor"><img alt="NuGet" src="https://img.shields.io/nuget/v/Jazor?logo=nuget&amp;label=NuGet" /></a>
  <a href="https://github.com/devhxj/Jazor/releases/tag/v2.7.7"><img alt="GitHub release" src="https://img.shields.io/github/v/tag/devhxj/Jazor?tag=v2.7.7&amp;display_name=tag&amp;label=release" /></a>
  <a href="LICENSE.txt"><img alt="MITNC-1.1 license" src="https://img.shields.io/badge/license-MITNC--1.1-red" /></a>
</p>

<p>
  <a href="docs/04-roadmap/current-status.md"><img alt="At least 10,000 compiler tests pass" src="https://img.shields.io/badge/compiler%20tests-10%2C000%2B%20passing-2ea44f" /></a>
  <a href="docs/04-roadmap/current-status.md"><img alt="At least 98 percent compiler line coverage" src="https://img.shields.io/badge/compiler%20line%20coverage-98%25%2B-2ea44f" /></a>
  <a href="docs/04-roadmap/current-status.md"><img alt="At least 97 percent compiler branch coverage" src="https://img.shields.io/badge/compiler%20branch%20coverage-97%25%2B-2ea44f" /></a>
</p>

<p><a href="docs/03-guides/quick-start.md">Get started with Jazor</a> · <a href="docs/03-guides/jolt-authoring.md">Get started with Jolt</a> · <a href="samples/Jero/README.en.md">C# SPA example</a> · <a href="docs/README.md">Documentation</a> · <a href="CHANGELOG.md">Changelog</a></p>

<p><strong>English</strong> · <a href="README_CN.md">简体中文</a></p>

</div>

## Jazor compiles C# into JavaScript modules

Jazor is a C# compiler packaged as a .NET SDK. Write a method in a `.cs` file and Jazor compiles the supported C# code into a standard ES module at build time. An existing JavaScript app can import the method directly. The browser runs it without loading a .NET runtime.

Jazor builds on Roslyn, so its compiler is limited by the information Roslyn exposes through its semantic model. Our new project, [SharpJs](https://github.com/devhxj/SharpJs), compiles Common Intermediate Language (CIL) from .NET assemblies into JavaScript.

```csharp
using ECMAScript;

[ECMAScriptModule("features/greetings.js")]
public static class Greetings
{
    public static string Create(string name) => $"Hello, {name}";
}
```

After building, a JavaScript file at the root of the generated output can import the method by name.

```js
import { Create } from "./features/greetings.js";

console.log(Create("Ada")); // Hello, Ada
```

You can use Jazor on its own to share C# logic with a frontend. It can also compile methods from referenced .NET libraries when the APIs those methods use have JavaScript implementations. [Compile your first module](docs/03-guides/quick-start.md) · [Use a .NET library](docs/03-guides/dotnet-library-import.md)

```sh
dotnet add package Jazor --version 2.7.7
```

## Jolt builds Vue components from C#

Jolt builds on Jazor. Write the template and its C# event handler in a `.jazor` file. Jazor compiles the C# and Jolt turns the whole file into a Vue component. When you click the button below, `Increment` adds one to `Count` and Vue displays the new value on the button.

```razor
<button @onclick="@Increment">Count: @Count</button>

@code {
    private int Count;
    private void Increment() => Count++;
}
```

Each `.jazor` file becomes one ES module. The Vue component is the default export. Public static methods and fields and public constants become named exports. Instance state belongs to each mounted component. Jolt checks npm components against their public TypeScript declarations and imports their published ESM exports. [Component authoring](docs/03-guides/jolt-authoring.md)

## How does the same button work in Blazor?

You can write this counter in C# with either Jolt or Blazor. The differences are where `Increment` runs, how the page updates, and which components you can reuse.

| Topic | Jolt | Blazor |
| --- | --- | --- |
| Components | A `.jazor` file produces a Vue component you can use alongside `.vue` files. | A `.razor` file compiles into a .NET Razor component. Existing Blazor component libraries work directly. |
| Button clicks | The browser executes JavaScript compiled from C#, and Vue updates the count. | Interactive Server sends the event over SignalR to run on the server. Interactive WebAssembly runs the handler in the browser's .NET runtime. |
| Existing libraries | Jero uses Vue Router and Element Plus directly. Jolt checks component parameters against TypeScript declarations from the npm package. | C# code can call .NET libraries supported on the hosting platform. JS interop lets components call JavaScript libraries. |

Start with Jolt to add a page written in C# to a Vue app. Start with Blazor to reuse a Razor component library or run component event handlers on the server. Blazor Web Apps also offer static SSR and Interactive Auto. Static SSR produces HTML. Auto starts with server interactivity and can run in the browser on subsequent visits after the download completes. [Jero sample](samples/Jero/README.en.md) · [Microsoft Learn: Blazor render modes](https://learn.microsoft.com/en-us/aspnet/core/blazor/components/render-modes) · [JavaScript interop](https://learn.microsoft.com/en-us/aspnet/core/blazor/javascript-interoperability/)

## Run a Jolt app

With the .NET 11 SDK, open `samples/Jolt.AspNetCore/Jolt.AspNetCore.csproj` in Visual Studio, select the **Jolt.AspNetCore** launch profile, and press **F5**. To start the same application in a terminal, run from the repository root.

```sh
cd samples/Jolt.AspNetCore
dotnet watch --launch-profile Jolt.AspNetCore
```

Open `http://localhost:5168/portal/frontend/index.html`, increment the counter, and edit the heading in `Counter.jazor` at the project root. The page updates and keeps the count. The web host starts the Jolt development service built from this repository. Jero, a full administration app, also supports F5 and `dotnet watch`. [Counter project](samples/Jolt.AspNetCore/README.md) · [Jero development guide](samples/Jero/README.en.md)

### Edit and build

| Editor | Extension |
| --- | --- |
| VS Code | Install `jolt-2.7.7.vsix` with **Extensions: Install from VSIX**. [VS Code setup](editors/jolt/README.md) |
| Visual Studio 2026 on Windows x64 | Open `Jolt.VisualStudio.vsix` with the VSIX Installer. [Visual Studio setup](editors/jolt-visual-studio/README.md) |
| JetBrains Rider 2026.3 | Install `jolt-rider-2.7.7.zip` from disk in **Settings → Plugins**. [Rider setup](editors/jolt-rider/README.md) |

The 2.7.7 extensions launch the language server from the matching .NET tool. Follow the setup for your editor above, then open `Counter.jazor` in the sample project to use completion and go to definition. [2.7.7 release](https://github.com/devhxj/Jazor/releases/tag/v2.7.7)

From the web project directory, use `dotnet build` to build the project and `dotnet publish -c Release` to publish the host, frontend entry and production assets together. [Counter project publish target](samples/Jolt.AspNetCore/Jolt.AspNetCore.csproj)

## Related documentation

| Topic | Documentation |
| --- | --- |
| SDK configuration, output modes and ASP.NET Core SSR | [Installation and configuration](docs/03-guides/installation-and-configuration.md) |
| Reusing C# libraries and NuGet packages | [Managed library imports](docs/03-guides/dotnet-library-import.md) |
| Compiler and artifact pipeline | [System architecture](docs/01-overview/system-architecture.md) |
| Supported features and test requirements | [Current status](docs/04-roadmap/current-status.md) |

## Develop Jazor

Run from the repository root with the .NET SDK selected by [global.json](global.json).

```sh
dotnet build Jazor.slnx
dotnet run --file scripts/csharp/test-dotnet.cs -- --project jolt
dotnet run --file scripts/csharp/test-dotnet.cs
```

The Jolt release workflow verifies an isolated CLI install, the language server and browser interaction, and builds both VSIX packages. [Development and testing](docs/03-guides/development-and-testing.md)

## Latest release

Jazor 2.7.7 adds source-defined operators, events and constructor chains. The editor now points to unsupported C# expressions in Jolt components and shared source. [2.7.7 release notes](CHANGELOG.md#jazor-276)

## AI-assisted development

The initial implementations of Jazor's core compiler and CLR support, together with the first 500 tests, were written by hand over nearly two years. This work established the project's technical foundation.

AI assistance has primarily helped advance documentation, test coverage, external library bindings, iterative improvements, CI, and version management. The Zhipu GLM-5 and GPT-5 series have been the main AI collaborators in this subsequent work; maintainers continue to guide the project, review changes, and make release decisions.

## Acknowledgements

Jazor builds on [Roslyn](https://github.com/dotnet/roslyn), [Acornima](https://github.com/adams85/acornima), [node-api-dotnet](https://github.com/microsoft/node-api-dotnet), [pnpm](https://github.com/pnpm/pnpm), [Vite](https://github.com/vitejs/vite), and [WebRef](https://github.com/w3c/webref). Earlier work also benefited from Netpack, DenoHost, and C#-to-JavaScript projects including [WootzJs](https://github.com/kswoll/WootzJs), [h5](https://github.com/curiosity-ai/h5), and [SharpKit](https://github.com/SharpKit/SharpKit).

## License and Feedback

Jazor uses the [MIT + No Capture License 1.1 (MITNC-1.1)](LICENSE.txt), a source-available license with exclusions detailed in Section 2.

Report security issues privately through [GitHub Security Advisories](https://github.com/devhxj/Jazor/security/advisories/new). For other feedback, use [issues](https://github.com/devhxj/Jazor/issues) and [discussions](https://github.com/devhxj/Jazor/discussions).

# Jazor

Write browser code in C#. Jazor compiles C# classes into JavaScript modules. Jolt lets you build Vue pages with `.jazor` components and debug them in an ASP.NET Core project.

[简体中文](README_CN.md) · [Documentation](docs/README.md) · [NuGet package](https://www.nuget.org/packages/Jazor) · [Jazor 2.7.5 release notes and editor downloads](https://github.com/devhxj/Jazor/releases/tag/v2.7.5)

## Run your first page

Install the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) and open this checkout. In Visual Studio, open [Jolt.AspNetCore.csproj](samples/Jolt.AspNetCore/Jolt.AspNetCore.csproj), select the **Jolt.AspNetCore** profile, and press **F5**. From a terminal, run this command at the repository root:

```sh
dotnet watch --project samples/Jolt.AspNetCore/Jolt.AspNetCore.csproj --launch-profile Jolt.AspNetCore
```

Open `http://localhost:5168/portal/frontend/index.html` and click **Increment**. Change the heading in [Counter.jazor](samples/Jolt.AspNetCore/Counter.jazor) to `My counter` and save. The browser updates the heading and keeps the count at `1`.

## Next steps

| Task | Guide |
| --- | --- |
| Pass component parameters, handle events, or call an npm package | [Jolt component guide](docs/03-guides/jolt-authoring.md) |
| Debug the frontend and backend of a full application | [Jero sample](samples/Jero/README.en.md) |
| Call a C# method from an existing JavaScript application | [Compile your first C# module](docs/03-guides/quick-start.md) |
| Use an existing .NET library or deploy your app | [Import a .NET library](docs/03-guides/dotnet-library-import.md) · [Installation and configuration](docs/03-guides/installation-and-configuration.md) |
| Enable completion and go to definition in `.jazor` files | [Visual Studio](editors/jolt-visual-studio/README.md) · [VS Code](editors/jolt/README.md) · [Rider](editors/jolt-rider/README.md) |

## Contribute

Start with [development and testing](docs/03-guides/development-and-testing.md). Jazor is licensed under [MIT](LICENSE.txt). Report bugs in [Jazor Issues](https://github.com/devhxj/Jazor/issues) and security issues [privately](https://github.com/devhxj/Jazor/security/advisories/new). Questions about the older `.razor` and `RenderTreeBuilder` project belong in [RazorVue](https://github.com/devhxj/RazorVue/issues).

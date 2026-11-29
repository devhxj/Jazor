# Jolt npm metadata

Jolt reads the exports and TypeScript declarations of the npm dependencies installed in your project. Keep those dependencies in `package.json` and commit `pnpm-lock.yaml`. Follow the [authoring guide](../../docs/03-guides/jolt-authoring.md) for setup.

In a `.jazor` component, import the npm namespace and use its projected C# members.

```text
@using Dates = Npm.DateFns.Exports
```

In a C# file, use `using Dates = Npm.DateFns.Exports;`. For example, `Dates.AddDays(date, 1)` returns an `ECMAScript.Date`. Jolt also derives props, events, models and slots from Vue components and local `.vue` files. Your installed declarations determine which signatures can be projected.

## Source and verification

- [Vue and local SFC metadata](NpmVueMetadataProvider.cs)
- [Shared npm value metadata](../Jazor.Npm/NpmValueMetadataProvider.cs)
- [Projection cache](../Jazor.Npm/NpmProjectionCache.cs)
- [Binding coverage](../../docs/02-architecture/npm-projection-coverage.md)

Run the metadata smoke check from the repository root.

```bash
dotnet run --file src/Jolt.Npm/verify.cs
```

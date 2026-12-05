# Pixely SDK

Pixely ships as an MSBuild project SDK in the same package as the library. A project adds one line and one version:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <Sdk Name="Pixely" Version="0.0.N" />

  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
  </PropertyGroup>
</Project>
```

The `Version` attribute of `<Sdk>` takes a literal, not a property. To keep the version in one place for several projects, put it in `global.json` and omit the attribute:

```json
{
  "msbuild-sdks": {
    "Pixely": "0.0.N"
  }
}
```

The `<Sdk>` element must follow `Microsoft.NET.Sdk`; in the attribute form that is `Sdk="Microsoft.NET.Sdk;Pixely/0.0.N"`. Pixely's props read the restored packages' props and a `Directory.Packages.props`, which `Microsoft.NET.Sdk` imports first; the other order fails the build with PIXELY0003.

The SDK resolver downloads the package from the sources in the `NuGet.Config` found from the project directory upwards into the global packages folder (`NUGET_PACKAGES`). It does not read `dotnet restore --source`, `--configfile` or `RestorePackagesPath`.

## One version per build

MSBuild resolves a named SDK once per build and keeps the first version it resolves. When projects in one build pin different Pixely versions, the others silently get that first version; the only signal is warning MSB4240, which `TreatWarningsAsErrors` does not promote. Pin one version per build, for example through `global.json`.

## What the SDK adds

- A `PackageReference` to `Pixely` pinned to the SDK's own version, so the library, the source generators and the SDK never drift apart.
- The `SlangDxcBundle.Toolchain` project SDK, pinned to the version the shader targets were built against. It is imported with `Version`, so the project does not name it. It references the toolchain package of the build host, such as `SlangDxcBundle.Toolchain.linux-x64`, with `PrivateAssets="all"`, so restore downloads one platform. The toolchain is a build-host tool of the project being built; a library built on Pixely does not carry it in its nuspec. A consumer of such a library adds the `<Sdk>` line, as every project reaching Pixely must, and gets the toolchain from it. The toolchain SDK's own one-version-per-build rule applies too: the first version resolved in a build wins.
- XDL's runtime, the native libraries of the patched SDL that Pixely calls through the XdlSharp bindings. They come in one package per platform, `XdlSharp.Native.<rid>`, and the SDK references only the one the project is built for: `RuntimeIdentifier` when it is set, such as `dotnet publish -r win-x64` or `-r browser-wasm`, and otherwise the build host's portable RID (`NETCoreSdkPortableRuntimeIdentifier`), so a local run or debugging session downloads one platform. The reference has `PrivateAssets="all"`, so a library built on Pixely does not carry it in its nuspec; the executable that uses the library adds the `<Sdk>` line and gets its own. The reference also has `Publish="true"`, because the .NET SDK otherwise treats a `PrivateAssets="all"` reference as a development-only dependency, and `dotnet publish` would leave the native libraries out. Its version is pinned to the `XdlSharp` bindings that Pixely depends on exactly.
  - XDL has packages for `linux-x64`, `linux-arm64`, `osx-x64`, `osx-arm64`, `win-x64`, `win-arm64` and `browser-wasm`. Any other RID, such as `linux-musl-x64`, fails with PIXELY0014.
  - A restore keeps the package of the RID it saw. A restore with `RuntimeIdentifiers` and no `-r` takes only the build host's package, so a later build or publish for another listed RID with `--no-restore` fails with PIXELY0015 instead of shipping without XDL. Restore with that `-r`, or let the build restore.
- The shader compilation targets (`SdlangShader`, see [Shaders](shaders.md)).
- The generated entry point for projects that set `PixelyHosting` (see [Hosting](hosting.md)).
- The `PIXELY_PUBLISH` compilation symbol in a publish, so code can tell a publish from a Release build, as it tells Debug from Release with `DEBUG`. The generated entry point reads it to leave headless support out of a publish (see [Headless mode](headless.md)). For example, `dotnet build -c Release` compiles `#if PIXELY_PUBLISH` blocks out, and `dotnet publish` compiles them in.
  - The symbol follows the `PixelyPublish` property. It defaults to `_IsPublishing`, which `dotnet publish` sets for the project and the projects it references. Visual Studio's Publish and a build of the `Publish` target do not set it, so they need `-p:PixelyPublish=true`. Only a property on the command line, a global property, reaches the projects a project references. The property in a publish profile or a project file sets it for that project alone, so its libraries compile without the symbol.
  - `dotnet publish --no-build` compiles nothing, so it ships the assembly of the preceding build as it is. That build needs `-p:PixelyPublish=true`.
  - A build after a publish, or a publish after a build, compiles again, because the .NET SDK recompiles when the symbols change.
  - The symbol is added in a target, as the .NET SDK adds `NET11_0` and its other implicit symbols, so a `DefineConstants` given on the command line keeps it.
  - It reaches only code compiled by the build, the project's own and that of the projects it references. Pixely's own assemblies come compiled in the package, so they never see it.
- The browser build: with `RuntimeIdentifier` `browser-wasm` the SDK imports `Microsoft.NET.Sdk.WebAssembly` on top of `Microsoft.NET.Sdk`, switches a single `net11.0` to `net11.0-browser` after the project body so the app takes the browser build of the library from `lib/net11.0-browser1.0/`, forces `PublishAot=false`, `SelfContained=true`, `PublishTrimmed=true`, defaults `RunAOTCompilation` to `true` (Mono AOT, which needs the `wasm-tools` workload), keeps the RID in the output paths, adds the default page, bootstrap and frame loop as static web assets, and puts each `PixelyBrowserVfsFile` into the browser's file system (see [Content distribution](content-distribution.md#browser)). The RID must be a global property (`-r browser-wasm` on the executable project), because the SDK props run before the project body; in the body it fails with PIXELY0004. The framework switch is later than the project body, so a body condition on `TargetFramework` sees `net11.0` on a browser publish; condition on `RuntimeIdentifier` instead. A project with `TargetFrameworks` lists `net11.0-browser` itself and publishes with `dotnet publish -f net11.0-browser -r browser-wasm`; an inner build under the RID whose framework is not a browser one fails with PIXELY0007. A project whose `OutputType` is not `Exe` or `WinExe` gets neither the WebAssembly pack nor its `SelfContained` and `PublishTrimmed` defaults, so a library on the SDK stays a library when the app that references it is restored for the browser or when it is published with the RID itself.
- `InterceptorsNamespaces` for the dependency-injection and ECS generators, and `PixelyDocsDirectory`, the packaged copy of `docs/`.

A library packed on Pixely X depends on exactly `[X]`. A consumer pinned lower fails restore with NU1605; a consumer pinned higher gets its own version with warning NU1608, which `TreatWarningsAsErrors` promotes.

## Central package management

The SDK's references to `Pixely` and to `XdlSharp.Native.<rid>` are implicit and carry their own versions, as the .NET SDK's own implicit references do, so central package management needs no `PackageVersion` for them. The toolchain SDK adds the `PackageVersion` for its platform package itself, replacing any entry for it. The SDK removes any `Pixely` or `SlangDxcBundle.Toolchain` entries a `Directory.Packages.props` lists; the SDK owns those pins. Nothing else in the file changes.

The SDK also removes a `PackageReference` to either package that the project declares itself, with or without a version, and warns PIXELY0001 at build. The SDK's pin always wins.

## Every project needs the line

The `<Sdk>` line belongs in every project that references Pixely, directly or through a project or package reference. A project without it would get the library through the reference graph but not the source generators, so dependency-injection registrations, `AddSystem<T>` and ECS queries would fail at run time instead of at build time. The package therefore fails the build of such a project with error PIXELY0002, which names the `<Sdk>` line and the `global.json` alternative. The check runs at build, not at restore, because a package's `buildTransitive/` folder is not evaluated while the restore graph is built.

## Package layout

```
lib/net11.0/                                   the library, the desktop build
lib/net11.0-browser1.0/                        the library, the browser build of Pixely and copies of the other assemblies (NuGet takes one folder per consumer)
analyzers/dotnet/cs/                           the dependency-injection and ECS generators
Sdk/Sdk.props, Sdk/Sdk.targets                 imported by the SDK resolver
Sdk/Pixely.AfterSdk.targets                    WebAssembly, shader and hosting targets, imported once the base SDK has set its properties
Sdk/Pixely.Hosting.targets                     the entry point generator
Sdk/Pixely.Browser.props                       imports the WebAssembly SDK props on browser-wasm
Sdk/Pixely.Browser.targets                     the framework switch, browser property overrides, XDL's link settings, native URL references, PIXELY0004 to PIXELY0012 and PIXELY0016, the default web assets, the web app manifest, the Brotli boot config extension, the browser file system
Sdk/Pixely.Native.targets                      the XdlSharp.Native.<rid> reference, PIXELY0014 and PIXELY0015
Sdk/Pixely.Version.props                       the package version and the XdlSharp version, generated at pack time
buildTransitive/Pixely.targets                 fails a project that reaches Pixely without the SDK
tools/net11.0/any/                             the shader compilation task and its props and targets
wwwroot/                                       index.html, main.js and pixely-host.js for the browser
docs/                                          this documentation
```

An additive SDK's `Sdk.targets` is imported after `Microsoft.NET.Sdk.targets`, so `Pixely.AfterSdk.targets` sees the base SDK's properties. `Pixely.Browser.targets` is imported on `BeforeMicrosoftNETSdkTargets`, after the project body and before the base targets, the one slot where a body property can be replaced before the base targets read it. Repository tutorials, which reference Pixely as a project, import `Pixely.Browser.props` on `AfterMicrosoftNetSdkProps` from `tutorials/Directory.Build.props` and a wrapper for the WebAssembly and hosting targets on `AfterMicrosoftNETSdkTargets`, which the base SDK imports as its last line, from `tutorials/Directory.Build.targets`. Repository tests and tutorials import `Pixely.Native.targets` from their `Directory.Build.targets` for XDL's runtime.

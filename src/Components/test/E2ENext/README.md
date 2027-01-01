# Blazor E2E tests (Components.Testing)

The Blazor end-to-end tests are moving from the Selenium suite in `src/Components/test/E2ETest` to this one, which uses
`Microsoft.AspNetCore.Components.Testing` (`src/Components/Testing`), the repo's Playwright-based test library
([#70051](https://github.com/dotnet/aspnetcore/issues/70051)). Each test starts the app it tests in a separate process
and drives it in a real browser.

## Layout

- `Microsoft.AspNetCore.Components.E2E.Next.Tests`: the tests. MSTest on Microsoft.Testing.Platform, with the
  library's source generator.
- `testassets`: the apps that the tests start. The test project lists each app as a project reference with
  `<E2EApp>true</E2EApp>`.

## The apps run on this repo's ASP.NET Core

An app that sets `<IsE2EHostApp>true</IsE2EHostApp>` gets a project reference to every project of the shared framework
(`Directory.Build.targets`). The build copies those assemblies next to the app, so it runs on the code in this repo, not
on the shared framework that comes with the SDK.

## Build

From the repository root, after the initial setup in `src/Components/AGENTS.md`:

```powershell
.\eng\build.cmd -noBuildNative -noBuildJava -noBuildInstallers -projects "$PWD\src\Components\test\E2ENext\Microsoft.AspNetCore.Components.E2E.Next.Tests\Microsoft.AspNetCore.Components.E2E.Next.Tests.csproj" /p:UseIisNativeAssets=false
```

Don't pass `-noBuildNodeJS`. It sets `BuildNodeJS=false`, which removes the Blazor JavaScript files from the apps' static
web assets.

## Run

The test project is a Microsoft.Testing.Platform executable:

```powershell
dotnet run --project src/Components/test/E2ENext/Microsoft.AspNetCore.Components.E2E.Next.Tests/Microsoft.AspNetCore.Components.E2E.Next.Tests.csproj --no-build -- --filter "FullyQualifiedName~SmokeTests"
```

Locally, the tests run the apps from their build output (`dotnet run`).

## CI

`aspnetcore-ci` runs the tests on Helix, like the library's other E2E test projects (`TestDependsOnPlaywright`), against
the published apps. They run only on Windows (`IsWindowsOnlyTest`): Blazor is high in the stack, so failures that depend
on the OS are rare.

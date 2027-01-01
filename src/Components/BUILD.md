# Components build and relocation recipes

## Build Tips

### Build and retry discipline

On Windows, serialize builds that share the `artifacts` directory and stop sample or test-server processes before rebuilding. After two consecutive failures at the same E2E boundary, stop rerunning the full command. Isolate the boundary with a focused unit or project check or a manually driven test server, then resume the E2E loop.

### Efficient Build Strategy

To avoid unnecessary full repository builds, follow this optimized approach:

After a build fails, identify whether the cause is a source error in the changed project, a missing or stale prerequisite, or unrelated repository infrastructure before changing commands. Use the smallest supported build that still exercises the change. Do not repeatedly retry broad builds with different exclusions unless each retry addresses an identified failure cause, and report any validation boundary that remains untested.

#### 1. Initial Setup - Check for First Build

Run from the repository root. If the repository-local SDK is not installed, restore it, then activate it before invoking `dotnet` directly. Linux and macOS use the same shell scripts.

Windows (PowerShell):
```powershell
if (-not (Test-Path .dotnet\dotnet.exe)) { .\restore.cmd }
. .\activate.ps1
```

Linux and macOS (bash or zsh):
```bash
if [ ! -x .dotnet/dotnet ]; then ./restore.sh; fi
source activate.sh
```

Then check if a full build has already been completed:
- Look for `artifacts/agent-sentinel.txt` in the repository root
- If this file exists, skip to step 2
- If not present, initialize submodules, run the initial build, and create the sentinel file:

Windows (PowerShell):
```powershell
git submodule update --init --recursive
.\eng\build.cmd
echo "We ran eng\build.cmd successfully" > artifacts\agent-sentinel.txt
```

Linux and macOS (bash or zsh):
```bash
git submodule update --init --recursive
./eng/build.sh
echo "We ran eng/build.sh successfully" > artifacts/agent-sentinel.txt
```

**Always initialize submodules first in a fresh worktree.** Components code depends transitively on `src\submodules\MessagePack-CSharp`; without it the build fails on unresolved MessagePack types. Worktrees do not inherit the submodules of the checkout they were created from, so do this once per worktree.

#### Standard build flags

Unless you are specifically working on IIS, append `-p:UseIisNativeAssets=false` to every `dotnet build` in this repo. Components work never needs the ANCM native assets, and without this flag builds that pull in IIS projects fail because ANCM has not been built. The commands below already include it.

#### 2. Check that JavaScript Assets are Fresh

The .NET Debug build consumes `src\Components\Web.JS\dist\Debug\_framework\blazor.web.js`. A stale bundle produces **no error** - tests and samples simply behave as if your `.ts` change was never made.

Before running tests or samples, verify the bundle is newer than the newest `.ts` source. Run from the repository root.

PowerShell:
```powershell
$newest = Get-ChildItem src\Components\Web.JS\src -Recurse -Filter *.ts | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
$bundle = Get-Item src\Components\Web.JS\dist\Debug\_framework\blazor.web.js -ErrorAction SilentlyContinue
if (-not $bundle -or $bundle.LastWriteTimeUtc -lt $newest.LastWriteTimeUtc) { "STALE" } else { "fresh" }
```

bash:
```bash
bundle=src/Components/Web.JS/dist/Debug/_framework/blazor.web.js
if [ ! -f "$bundle" ] || [ -n "$(find src/Components/Web.JS/src -name '*.ts' -newer "$bundle" -print | head -n 1)" ]; then echo STALE; else echo fresh; fi
```

- If it reports `STALE`, run `npm run build` from `src\Components\Web.JS`, then re-run the check.
- Always use `npm run build`. **Never** use `npm run build:production` on its own: it writes only `dist\Release` and leaves `dist\Debug` stale, so the Debug build keeps using your old code.
- Re-run this check after any `git stash`, `git checkout -- <path>`, or branch switch that touches a `.ts` file - those change the sources without rebuilding the bundle.

#### 3. Iterating on C# Changes

**Most of the time (no dependency changes):**
```bash
dotnet build --no-restore -v:q -p:UseIisNativeAssets=false
```

Or with `eng\build.cmd`:
```bash
.\eng\build.cmd -NoRestore -NoBuildDeps -NoBuildNative -NoBuildNodeJS -NoBuildJava -NoBuildInstallers -verbosity:quiet /p:UseIisNativeAssets=false
```

**When you've added/changed project references or package dependencies:**

First restore:
```bash
.\restore.cmd
```

Then build:
```bash
dotnet build --no-restore -v:q -p:UseIisNativeAssets=false
```

**Note:** The `-v:q` (or `-verbosity:quiet`) flag minimizes build output to only show success/failure and error details. Remove this flag if you need to see detailed build output for debugging.

#### 4. Building Individual Projects (Fixing Build Errors)

When fixing build errors in a specific project, you can build just that project without its dependencies for even faster iteration:

```bash
dotnet build <path-to-project.csproj> --no-restore --no-dependencies -v:q -p:UseIisNativeAssets=false
```

**When to use `--no-dependencies`:**
- Fixing compilation errors in a single project (syntax errors, type errors, etc.)
- Making isolated changes that don't affect project references
- Rapid iteration on a specific library

**When NOT to use `--no-dependencies`:**
- You've changed public APIs that other projects depend on
- You need to verify that dependent projects still compile correctly
- You're unsure if your changes affect other projects (safer to build without this flag)

**Example:**
```bash
# Fix a compilation error in Components.Endpoints
dotnet build src\Components\Endpoints\src\Microsoft.AspNetCore.Components.Endpoints.csproj --no-restore --no-dependencies -v:q -p:UseIisNativeAssets=false
```

#### Quick Reference

1. **Before invoking `dotnet`**: Install the repository-local SDK if it is absent (`.\restore.cmd` on Windows, `./restore.sh` on Linux/macOS), then activate it (`. .\activate.ps1` on Windows, `source activate.sh` on Linux/macOS)
2. **First build only**: `git submodule update --init --recursive` → `.\eng\build.cmd` (Windows) or `./eng/build.sh` (Linux/macOS) → create `artifacts/agent-sentinel.txt`
3. **Check JS assets are fresh**: Verify `src\Components\Web.JS\dist\Debug\_framework\blazor.web.js` is newer than the newest `.ts` source (see step 2 above for the command); run `npm run build` - never `build:production` alone - if `STALE`
4. **Most C# changes**: `dotnet build --no-restore -v:q -p:UseIisNativeAssets=false`
5. **Fixing build errors in one project**: `dotnet build <project.csproj> --no-restore --no-dependencies -v:q -p:UseIisNativeAssets=false`
6. **Added/changed dependencies**: Run `.\restore.cmd` first, then use step 4
7. **Always pass `-p:UseIisNativeAssets=false`** unless you are working on IIS - Components never needs ANCM native assets

## Structural relocations

A pure source, project, or package relocation with intentionally unchanged runtime behavior does not require a new sample scenario or new E2E coverage. Validate the structure instead:

- Run the existing tests and builds affected by the relocated files.
- Exercise direct source-consumption paths so a successful package build cannot hide a stale source path.
- Validate generated project metadata, NuGet and npm package outputs, and every affected area or repository build entry point.
- Follow the [project relocation checklist](../../docs/AddingNewProjects.md#adding-moving-or-removing-a-project) for added, moved, or removed projects.

If the change alters behavior, or validation reveals a behavioral regression, follow the [normal sample-validation and permanent-test workflow](AGENTS.md#working-on-issues).

When moving a JavaScript workspace:

1. Update its path in the root `package.json` and update all workspace-to-workspace references.
2. Regenerate `package-lock.json`. Review the diff and do not remove unrelated transitive or optional entries merely
   because a newer local npm version accepts the resulting lockfile.
3. Update every path-specific input and output for the workspace in `eng/Npm.Workspace.nodeproj`.
4. Run `npm ci --prefer-online` with the Node/npm toolchain used or supported by
   [the package-lock validation workflow](../../.github/workflows/validate-npm-package-lock-json.yml), not only a
   newer npm version installed on the developer machine.
5. Build the affected workspace through its normal entry point and build each direct source consumer.
6. For every shipping package produced by the workspace, run `npm pack --dry-run --workspace <workspace-name>` and
   inspect the included files. Also run the repository `Pack` target for `eng/Npm.Workspace.nodeproj` when the move
   affects tracked package production.

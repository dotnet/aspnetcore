// Builds the npm workspaces listed in the root package.json, running independent workspaces concurrently.
//
// `npm run build --workspaces` builds every workspace one after the other, even though most of them don't
// depend on each other. This script reads the workspace list and the dependencies between workspaces from the
// package.json files and starts each workspace's `build` script as soon as the workspaces it depends on have
// finished building. Output of each workspace is buffered and printed when it completes so that logs don't
// interleave.
//
// Usage: node build-workspaces.mjs [--parallel <n>] [--script <name>]
//   Set ASPNETCORE_NPM_BUILD_PARALLELISM=1 to build the workspaces one at a time.
import { spawn } from 'child_process';
import fs from 'fs';
import os from 'os';
import path from 'path';
import { fileURLToPath } from 'url';

const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..', '..');
const args = process.argv.slice(2);
const getArg = (name) => {
  const index = args.indexOf(name);
  return index >= 0 ? args[index + 1] : undefined;
};

const scriptName = getArg('--script') ?? 'build';
const cpuCount = typeof os.availableParallelism === 'function' ? os.availableParallelism() : os.cpus().length;
const parallelism = Math.max(1, Number.parseInt(getArg('--parallel') ?? process.env.ASPNETCORE_NPM_BUILD_PARALLELISM ?? '', 10) || Math.min(cpuCount, 8));

const readJson = (file) => JSON.parse(fs.readFileSync(file, 'utf8'));
const rootPackage = readJson(path.join(repoRoot, 'package.json'));

const workspaces = [];
for (const workspacePath of rootPackage.workspaces) {
  const packageJson = readJson(path.join(repoRoot, workspacePath, 'package.json'));
  workspaces.push({ path: workspacePath, name: packageJson.name, packageJson });
}

const workspaceNames = new Set(workspaces.map(w => w.name));
for (const workspace of workspaces) {
  const { dependencies = {}, devDependencies = {}, peerDependencies = {} } = workspace.packageJson;
  workspace.dependsOn = [...new Set([...Object.keys(dependencies), ...Object.keys(devDependencies), ...Object.keys(peerDependencies)])]
    .filter(name => name !== workspace.name && workspaceNames.has(name));
  workspace.hasScript = Boolean(workspace.packageJson.scripts?.[scriptName]);
}

const finished = new Set();
const failed = new Set();
const running = new Set();
const pending = [...workspaces];
const startTime = Date.now();
const elapsed = (since = startTime) => `${((Date.now() - since) / 1000).toFixed(1)}s`;

function runWorkspace(workspace) {
  return new Promise(resolve => {
    const workspaceStart = Date.now();
    const output = [];
    // Run the script inside the workspace directory, which is what `npm run <script> --workspaces` does as well.
    const child = spawn(`npm run ${scriptName}`, {
      cwd: path.join(repoRoot, workspace.path),
      env: process.env,
      shell: true,
      stdio: ['ignore', 'pipe', 'pipe'],
      windowsHide: true,
    });
    child.stdout.on('data', data => output.push(data));
    child.stderr.on('data', data => output.push(data));
    child.on('error', error => {
      output.push(Buffer.from(`${error.stack ?? error}\n`));
      resolve({ code: 1, output, duration: elapsed(workspaceStart) });
    });
    child.on('close', code => resolve({ code: code ?? 1, output, duration: elapsed(workspaceStart) }));
  });
}

function canStart(workspace) {
  return workspace.dependsOn.every(name => finished.has(name));
}

function isBlocked(workspace) {
  return workspace.dependsOn.some(name => failed.has(name));
}

console.log(`Running '${scriptName}' for ${workspaces.length} npm workspaces with up to ${parallelism} in parallel.`);

await new Promise(resolveAll => {
  const schedule = () => {
    for (let i = 0; i < pending.length && running.size < parallelism;) {
      const workspace = pending[i];
      if (isBlocked(workspace)) {
        pending.splice(i, 1);
        failed.add(workspace.name);
        console.error(`Skipping ${workspace.path} because a workspace it depends on failed.`);
        continue;
      }

      if (!canStart(workspace)) {
        i++;
        continue;
      }

      pending.splice(i, 1);
      if (!workspace.hasScript) {
        finished.add(workspace.name);
        // Restart the scan because this may unblock workspaces that come earlier in the list.
        i = 0;
        continue;
      }

      running.add(workspace.name);
      console.log(`[${elapsed()}] Starting ${workspace.path}`);
      runWorkspace(workspace).then(({ code, output, duration }) => {
        running.delete(workspace.name);
        const text = Buffer.concat(output).toString().trimEnd();
        if (code === 0) {
          finished.add(workspace.name);
          console.log(`[${elapsed()}] Finished ${workspace.path} in ${duration}`);
          if (text) {
            console.log(text);
          }
        } else {
          failed.add(workspace.name);
          console.error(`[${elapsed()}] ${workspace.path} failed with exit code ${code} after ${duration}`);
          if (text) {
            console.error(text);
          }
        }
        schedule();
      });
    }

    if (running.size === 0) {
      if (pending.length > 0 && failed.size === 0) {
        // Nothing is running and nothing can start: the remaining workspaces depend on each other in a cycle.
        for (const workspace of pending.splice(0)) {
          failed.add(workspace.name);
          console.error(`Can't build ${workspace.path}: circular dependency between workspaces.`);
        }
      }
      for (const workspace of pending.splice(0)) {
        failed.add(workspace.name);
        console.error(`Skipping ${workspace.path} because a workspace it depends on failed.`);
      }
      resolveAll();
    }
  };

  schedule();
});

if (failed.size > 0) {
  console.error(`'${scriptName}' failed for: ${[...failed].join(', ')} (${elapsed()})`);
  process.exitCode = 1;
} else {
  console.log(`Finished '${scriptName}' for all npm workspaces in ${elapsed()}.`);
}

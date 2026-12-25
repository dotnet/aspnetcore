# Failed test artifacts

When a test fails, Components.Testing keeps what it recorded about the test in one directory per test. Start with `failure.json`, which says how the test failed and lists the other files, and `timeline.txt`, which puts everything that happened on one clock.

## The failure message

The message of a failed check is the test's failure message alone, without the test framework's prefix and the exception's type: a Playwright assertion (`Locator expected to be visible ...`), a wait that timed out (`TimeoutException`), or what the checks after the test reported. In the test method, the test framework's own assertions, such as `Assert.AreEqual`, report their message alone too. The stack still points to the test's line. Other exceptions, such as a `NullReferenceException` in the test's code, keep the test framework's message, with their type. The `[TestClass]` that the source generator adds to a `[UITest]` class reports the failures this way, so test classes don't declare `[TestClass]` themselves.

A test suite's checks after the test report what they find with `UITest.ReportFailure`, such as errors that an app logged. A test whose method passed then fails with what they reported, alone. A test that already failed keeps its failure, which ends with their summaries, because they often explain it; the test's output has them in full.

## Where they are

The artifact root is, in order:

1. The `E2E_ARTIFACTS_DIR` environment variable.
2. The `E2EArtifactsPath` MSBuild property, which defaults to `test-artifacts` in the test output directory.

Each test has its own directory under the root, named after the test's class (without the test assembly's name when the class's namespace starts with it) and its method: for example, `CounterTests.Increments`. A data row adds a hash of its arguments (`-1a2b3c4d`), and a retry by the test framework adds its attempt (`.attempt-2`).

The test keeps the directory when its method failed, or when its cleanup failed it, for example for a check of the test suite after the test. A test that passes leaves no directory, and the first attempt of a test removes what an earlier run of it left, including the directories of its retries. The files are also attached to the test's result, so a TRX report links them. Some CI systems don't upload empty files, which `failure.json` still lists.

## Layout

```
<root>/<Class>.<Method>/
  failure.json                   The manifest: how the test failed, and the files below
  timeline.txt                   What happened, in order of time
  <App>-<Id>.stdout.log          The app's standard output while the test ran
  <App>-<Id>.stderr.log          The app's standard error while the test ran
  <App>-<Id>.startup.log         Why the app failed to start (only then)
  context-1/                     The test's first browser context
    trace.zip                    Its Playwright trace
    *.webm                       Videos of its pages (with PLAYWRIGHT_RECORD_VIDEO=1)
  context-2/                     ...
<root>/apps/
  <App>-<Id>.stdout.log          The whole standard output of a server that started before a failed test
  <App>-<Id>.stderr.log          Its whole standard error
```

`<App>-<Id>` identifies a server, such as `TestApp-0b11ee38`. Tests that start the same app with the same options share a server. The test's result links the files of its directory, not those of `apps`, which the tests that share the server have in common.

A test suite adds its own files, such as a browser console or a server log, in `UITest.OnTestCompletedAsync`, with `TestCompletion.WriteFileAsync`. The test calls it before it closes its browser contexts and stops its dedicated servers.

## failure.json

| Field | What it says |
|---|---|
| `schemaVersion` | The version of this format. |
| `test` | `class` (full name), `method`, `displayName`, the `arguments` of a data row, and the `attempt`. |
| `outcome` | `Failed` when the test method or its cleanup failed. |
| `testMethodOutcome` | The outcome of the test's initialization and method alone. `Passed` with `cleanupFailed: true` means that only the cleanup failed the test. |
| `cleanupFailed` | Whether the cleanup failed the test. |
| `startedAt`, `endedAt`, `durationSeconds` | When the test ran, in UTC. |
| `error` | The exception of the initialization or the test method: `type`, `message`, and `details` (the whole exception, with its stack). |
| `cleanupError` | The exception of the cleanup, such as for the checks of the test suite after the test. |
| `reportedFailures` | What the checks of the test suite after the test found (see `UITest.ReportFailure`), in full. |
| `apps` | The servers that the test used: `name` (the app), `id`, `url`, and whether the server was `dedicated` to the test. |
| `environment` | Where the test ran, such as the `browser` and its version. |
| `details` | What the test suite adds, such as the configuration that the test ran in, or the command that runs it again (see `TestCompletion.Details`). |
| `artifacts` | The files in the directory: `path` (relative) and `kind` (`manifest`, `timeline`, `playwright-trace`, `video`, `app-stdout`, `app-stderr`, `app-startup-failure`, the kind that the test suite gave a file with `TestCompletion.WriteFileAsync`, or `file`). |

## timeline.txt

After a short header, each line has the time in seconds since the test started, the source, and what happened. For example, the circuit shut down 15 seconds before this assertion failed (the `console-1` lines are from a test suite that records the browser's console):

```
   +1.988  context-1  Frame.click #error-download-link (47 ms)
   +2.042  context-1  Expect "ToHaveAttributeAsync" #error-download-link expected "error" started
   +2.104  console-1  [error] [2026-12-16T13:38:41.115Z] Error: System.IO.IOException: The media source failed on purpose. (more lines in the artifacts)
   +2.106  console-1  [uncaught] Error: Cannot send data if the connection is not in the 'Connected' State. (more lines in the artifacts)
  +17.049  context-1  Expect "ToHaveAttributeAsync" #error-download-link expected "error" FAILED after 15008 ms: Expect failed (last call log: unexpected value "loading")
  +17.065  test       The test method ended: Failed. Cleaning up.
```

| Source | What it lists |
|---|---|
| `test` | The test infrastructure's steps: the test's start, the servers that it started and when they were ready, the browser contexts that it created, a new shared browser when the old one had disconnected, the end of the test method, and a failing cleanup. |
| `context-N` | The Playwright calls in the Nth browser context, from its trace, with their durations. A failed call has a line when it started and one when it failed, with the last line of its call log. A call that was still running when the trace stopped is marked as not finished. |
| Others | What the test suite adds with `TestCompletion.AddTimelineEvent`, such as the messages of a browser console or what an app logged. |

Each line has the first line of its text; the other files have the whole text. Without a trace (`PLAYWRIGHT_TRACE=off`), the timeline has no Playwright calls.

## The other files

- `context-N/trace.zip`: open it with `playwright show-trace`, or at [trace.playwright.dev](https://trace.playwright.dev). It has each call with its call log, screenshots, DOM snapshots, and the network.
- `<App>-<Id>.stdout.log` and `.stderr.log`: what the app wrote from the test's start, including what it wrote for other tests that share the server. Each line starts with the time in UTC when the test process received it. When the server started before the test, the first line points to the server's whole output in `apps`, as of the test's end. Look here when the app crashed, and for what the app writes outside of its logging. The test infrastructure doesn't write the apps' output to the test's output, unless `E2E_SHOW_APP_OUTPUT=1`.

Every browser context that the test creates is traced. `PLAYWRIGHT_TRACE` sets which traces are kept: `retain-on-failure` (the default), `on` (also for tests that pass, without the other files), or `off`.

## Lifecycle events

A test suite records what it adds to these files on the events of the test's lifecycle, which `UITest` and its derived classes raise in this order:

1. `OnServerStarting`: the test is about to start a server, or to get the one that already runs with the same options. The suite can add options, such as its own services in the app.
2. `OnServerStartedAsync`: the test got a running server.
3. `BrowserTest.OnContextCreatedAsync`: the test created a browser context, before any page loads.
4. `CleanupCoreAsync`: the test method ended. The suite's checks call `UITest.ReportFailure`.
5. `OnTestCompletedAsync`: the test ended, and its outcome is final. It runs for every test: `TestCompletion.Failed` says whether the test failed, and the suite adds its files and timeline events to the artifacts of a failed test.

## What to look for where

1. `failure.json`: whether the test method or the cleanup failed (`testMethodOutcome`, `cleanupFailed`), and the error's message. `reportedFailures` has what the test suite's checks found, and `details` may have the command that runs the test again.
2. `timeline.txt`: find the `FAILED` line, or the last Playwright call, and read upward for what happened before it, such as the browser's and the app's errors that the test suite adds.
3. The files that the test suite adds, at the times from the timeline, for the whole entries, exceptions, and stacks.
4. The trace, for what the page showed and what Playwright waited for.
5. The app's standard output and error, when the app crashed or stopped, and the server's whole output in `apps` when it stopped before the test started.

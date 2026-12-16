# Failed test artifacts

When a test fails, Components.Testing keeps what it recorded about the test in one directory per test. Start with `failure.json`, which says how the test failed and lists the other files, and `timeline.txt`, which puts everything that happened on one clock.

## The failure message

The message of a failed check is the test's failure message alone, without the test framework's prefix and the exception's type: a Playwright assertion (`Locator expected to be visible ...`), a wait that timed out (`TimeoutException`), or errors that the test didn't expect, whether the test checked for them or the checks after the test found them. The stack still points to the test's line. Other exceptions, such as a `NullReferenceException` in the test's code, keep the test framework's message, with their type.

When the test failed for another reason, and the browser or an app logged errors that the test didn't expect, the message ends with the first lines of each, because they often explain the failure, such as a component that threw while the test waited for its output. The test's output and `failure.json` have them in full.

## Where they are

The artifact root is, in order:

1. The `E2E_ARTIFACTS_DIR` environment variable.
2. The `E2EArtifactsPath` MSBuild property, which defaults to `test-artifacts` in the test output directory.

Each test has its own directory under the root, named after the test's class (without the test assembly's name when the class's namespace starts with it) and its method: for example, `CounterTests.Increments`. A data row adds a hash of its arguments (`-1a2b3c4d`), and a retry by the test framework adds its attempt (`.attempt-2`).

The test keeps the directory when its method failed, or when its cleanup failed it, for example for an unexpected error in the browser console or the server log. A test that passes leaves no directory, and the first attempt of a test removes what an earlier run of it left. The files are also attached to the test's result, so a TRX report links them. Some CI systems don't upload empty files, which `failure.json` still lists.

## Layout

```
<root>/<Class>.<Method>/
  failure.json                   The manifest: how the test failed, and the files below
  timeline.txt                   What happened, in order of time
  <App>-<Id>.server-log.txt      What the app logged while the test ran
  <App>-<Id>.stdout.log          The app's standard output while the test ran
  <App>-<Id>.stderr.log          The app's standard error while the test ran
  <App>-<Id>.startup.log         Why the app failed to start (only then)
  context-1/                     The test's first browser context
    trace.zip                    Its Playwright trace
    console.txt                  Its browser console
    *.webm                       Videos of its pages (with PLAYWRIGHT_RECORD_VIDEO=1)
  context-2/                     ...
<root>/apps/
  <App>-<Id>.stdout.log          The whole standard output of an app instance that started before a failed test
  <App>-<Id>.stderr.log          Its whole standard error
```

`<App>-<Id>` identifies an app instance, such as `BlazorE2E.WebApp-0b11ee38`. Tests with the same app options share an instance. The test's result links the files of its directory, not those of `apps`, which the tests that share the instance have in common.

## failure.json

| Field | What it says |
|---|---|
| `schemaVersion` | The version of this format. |
| `test` | `class` (full name), `method`, `displayName`, the `arguments` of a data row, and the `attempt`. |
| `outcome` | `Failed` when the test method or its cleanup failed. |
| `testMethodOutcome` | The outcome of the test's initialization and method alone. `Passed` with `cleanupFailed: true` means that only the cleanup's checks failed the test. |
| `cleanupFailed` | Whether the cleanup failed the test. |
| `startedAt`, `endedAt`, `durationSeconds` | When the test ran, in UTC. |
| `error` | The exception of the initialization or the test method: `type`, `message`, and `details` (the whole exception, with its stack). |
| `cleanupError` | The exception of the cleanup, such as for unexpected errors. |
| `unexpectedErrors` | The browser and server errors that the test didn't expect. They fail the cleanup of a test whose method passed. When the method had already failed, they're reported here and in the test's output, and summarized at the end of the failure message, because they often explain the failure. |
| `apps` | The app instances that the test used: `name`, `id`, `url`, and whether the instance was `dedicated` to the test. |
| `environment` | Where the test ran, such as the `browser` and its version. |
| `details` | What the test suite adds, such as the configuration that the test ran in and the command that runs it again (see `UITest.AddFailureDetails`). |
| `artifacts` | The files in the directory: `path` (relative) and `kind` (`manifest`, `timeline`, `playwright-trace`, `browser-console`, `video`, `server-log`, `app-stdout`, `app-stderr`, `app-startup-failure`). |

## timeline.txt

After a short header, each line has the time in seconds since the test started, the source, and what happened. For example, the circuit shut down 15 seconds before this assertion failed:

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
| `test` | The test infrastructure's steps: the test's start, the apps that it started and when they were ready, the browser contexts that it created, the end of the test method, and a failing cleanup. |
| `context-N` | The Playwright calls in the Nth browser context, from its trace, with their durations. A failed call has a line when it started and one when it failed, with the last line of its call log. A call that was still running when the trace stopped is marked as not finished. |
| `console-N` | The messages of that context's browser console. |
| `server:<App>` | What the app logged for the test's requests and circuits, except the details of requests below warnings (which endpoint and which static file served them), which the server log keeps. |

Each line has the first line of its text; the other files have the whole text. The times of the browser console are when the test received the messages, a few milliseconds after the browser logged them. Without a trace (`PLAYWRIGHT_TRACE=off`), the timeline has no Playwright calls.

## The other files

- `<App>-<Id>.server-log.txt`: everything that the app logged from the test's start, including what it logged for other tests that share the instance. Each line starts with the time in UTC. `(test)` marks the test's own entries, and `(unexpected)` the errors that the test didn't expect. `---- cleared ----` marks where the test cleared its log. Entries include their exceptions. Only apps that the test infrastructure starts with its startup hook record the server log.
- `context-N/console.txt`: every message of the context's browser console, with its time in UTC, its page, and `(unexpected)` for the errors that the test didn't expect. Uncaught exceptions include their stacks.
- `context-N/trace.zip`: open it with `playwright show-trace`, or at [trace.playwright.dev](https://trace.playwright.dev). It has each call with its call log, and screenshots. With `PLAYWRIGHT_TRACE_SNAPSHOTS=off`, it has no DOM snapshots and no network.
- `<App>-<Id>.stdout.log` and `.stderr.log`: what the app wrote from the test's start, including what it wrote for other tests that share the instance. Each line starts with the time in UTC when the test process received it. When the instance started before the test, the first line points to the instance's whole output in `apps`, as of the test's end. Look here when the app crashed, and for what the app writes outside of its logging. The test infrastructure doesn't write the apps' output to the test's output, unless `E2E_SHOW_APP_OUTPUT=1`.

`PLAYWRIGHT_TRACE` sets which traces are kept: `retain-on-failure` (the default), `on` (also for tests that pass, without the other files), or `off`.

## What to look for where

1. `failure.json`: whether the test method or the cleanup failed (`testMethodOutcome`, `cleanupFailed`), the error's message, and the unexpected errors. `details` may have the command that runs the test again.
2. `timeline.txt`: find the `FAILED` line, or the last Playwright call, and read upward for the browser's errors and the app's warnings and errors before it. The order of the Playwright calls, the console, and the server log shows what the page and the app did while the test waited.
3. The server log and `console.txt`, at the times from the timeline, for the whole entries, exceptions, and stacks.
4. The trace, for what the page showed and what Playwright waited for.
5. The app's standard output and error, when the app crashed or stopped, and the instance's whole output in `apps` when it stopped before the test started.

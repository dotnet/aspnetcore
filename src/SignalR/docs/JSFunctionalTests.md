# JavaScript Functional Tests

Our JavaScript client functional tests run in Jest for Node.js and [Jasmine](https://jasmine.github.io/) for browsers using [Playwright](https://playwright.dev/).

## Running tests from the command line

### From the repository root

1. Install the repository SDK if you haven't already (`./restore.cmd` on Windows or `./restore.sh` on macOS/Linux), then activate it: `. ./activate.ps1` on Windows or `source activate.sh` on macOS/Linux.
2. Run `npm ci`.
3. Run `npm run build -w @microsoft/signalr` and `npm run build -w @microsoft/signalr-protocol-msgpack`.
4. Run `npm run integration-test`.

By default, the browser runner uses Chrome/Chromium (an installed Google Chrome or Playwright's Chromium). Run `npm run integration-test:all` from `src/SignalR/clients/ts/FunctionalTests` after building to also run in Microsoft Edge, Firefox, and WebKit.

The runner never downloads browsers automatically and skips any browser that isn't installed. To install browsers via Playwright from the repository root:

- `npx playwright-core install chromium`
- `npx playwright-core install firefox`
- `npx playwright-core install webkit`
- `npx playwright-core install msedge` (installs Microsoft Edge system-wide if not already installed)

Browser JUnit results are written to `artifacts/log/<platform>.functionaltest.junit.xml`, with one test suite per browser.

### Iterating

After the initial build, run `npm run integration-test:inner` in `src/SignalR/clients/ts/FunctionalTests` to rebuild the browser assets (including copying rebuilt SignalR client libraries into `wwwroot`) and run the suites. If you change `@microsoft/signalr` or `@microsoft/signalr-protocol-msgpack`, rebuild those workspaces first and then run `npm run integration-test:inner` (or `npm run build` before `npm run integration-test:local` or `npm run integration-test:all`). Run `npm run integration-test:local` there to reuse the existing `wwwroot` assets and .NET server build, and run `dotnet build SignalR.Client.FunctionalTestApp.csproj` first if you changed .NET server code.

## Running tests manually in a browser

After building the client libraries and browser assets as above, run `dotnet run` from `src/SignalR/clients/ts/FunctionalTests`. Open `/default.html` at the URL printed by the server to run the Jasmine suite in your browser.

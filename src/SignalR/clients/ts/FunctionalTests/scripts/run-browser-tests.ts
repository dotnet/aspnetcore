// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import * as fs from "fs";
import * as http from "http";
import * as path from "path";
import { Browser } from "playwright-core";
import { runInBrowsers } from "./browsers";
import { JUnitTestCase, JUnitTestSuite, writeJUnitReport } from "./junit-report";

const navigationTimeout = 60_000;
const suiteTimeout = 8 * 60_000;
const resultScript = "window.signalRTestResults";

interface BrowserResults {
    overallStatus: string;
    totalTime: number;
    failures: string[];
    specs: {
        description: string;
        fullName: string;
        status: string;
        duration?: number;
        failures: string[];
    }[];
}

async function runJasmineSuite(browser: Browser, url: string, log: (message: string) => void): Promise<BrowserResults> {
    const page = await browser.newPage({ ignoreHTTPSErrors: true });
    page.on("console", message => log(`${message.type()}: ${message.text()}`));
    page.on("pageerror", error => log(error.stack || error.message));
    const response = await page.goto(url, { timeout: navigationTimeout });
    if (!response?.ok()) {
        throw new Error(`Could not load the Jasmine runner page: HTTP ${response?.status()}`);
    }

    await page.waitForFunction(resultScript, undefined, { timeout: suiteTimeout });
    return await page.evaluate<BrowserResults>(resultScript);
}

async function startRunnerServer(httpsUrl: string, httpUrl: string): Promise<{ url: string; close: () => Promise<void> }> {
    // Keep the Jasmine page on a different origin from SignalR to exercise cross-origin requests.
    const webRoot = path.resolve(__dirname, "..", "wwwroot");
    const scripts = ["/lib/jasmine/jasmine.js", "/lib/signalr/signalr.js",
        "/lib/signalr/signalr-protocol-msgpack.js", "/dist/signalr-functional-tests.js"];
    const html = fs.readFileSync(path.join(__dirname, "browser-tests.html"));
    const assets = new Map(scripts.map(script => [script, fs.readFileSync(path.join(webRoot, script))]));
    const httpServer = http.createServer((request, response) => {
        const route = request.url.split("?", 1)[0];
        if (route === "/") {
            response.writeHead(200, { "Content-Type": "text/html; charset=utf-8" }).end(html);
        } else if (assets.has(route)) {
            response.writeHead(200, { "Content-Type": "text/javascript; charset=utf-8" }).end(assets.get(route));
        } else {
            response.writeHead(404).end();
        }
    });

    await new Promise<void>((resolve, reject) => {
        httpServer.once("error", reject);
        httpServer.listen(0, "127.0.0.1", resolve);
    });

    const address = httpServer.address();
    if (typeof address !== "object" || !address) {
        await new Promise<void>(resolve => httpServer.close(() => resolve()));
        throw new Error("Could not determine the Jasmine runner address.");
    }

    const url = new URL(`http://localhost:${address.port}`);
    url.searchParams.set("server", `${httpsUrl};${httpUrl}`);
    return {
        url: url.href,
        close: () => new Promise<void>(resolve => httpServer.close(() => resolve())),
    };
}

export async function runBrowserTests(httpsUrl: string, httpUrl: string, logsDir: string, allBrowsers: boolean): Promise<number> {
    const reportPath = path.join(logsDir, `${process.platform}.functionaltest.junit.xml`);
    fs.rmSync(reportPath, { force: true });

    const suites: JUnitTestSuite[] = [];
    const logPath = path.join(logsDir, "browserlogs.console.log");
    let runnerServer: { url: string; close: () => Promise<void> } | undefined;
    let failed = false;

    const ensureRunnerUrl = async (): Promise<string> => {
        if (!runnerServer) {
            runnerServer = await startRunnerServer(httpsUrl, httpUrl);
            fs.writeFileSync(logPath, "");
        }

        return runnerServer.url;
    };

    const recordRunnerError = (suite: JUnitTestSuite, name: string, error: unknown): void => {
        failed = true;
        console.error(`${name}: ${error}`);
        suite.testCases.push({ name: "Jasmine runner", className: name, failure: String(error) });
        writeJUnitReport(reportPath, suites);
    };

    try {
        await runInBrowsers(allBrowsers, navigationTimeout, {
            onLaunchError: (name, error) => {
                const suite: JUnitTestSuite = { name, time: 0, testCases: [] };
                suites.push(suite);
                recordRunnerError(suite, name, error);
            },
            run: async (name, browser) => {
                console.log(`Starting browser tests in ${name}.`);
                const suite: JUnitTestSuite = { name, time: 0, testCases: [] };
                suites.push(suite);
                try {
                    const url = await ensureRunnerUrl();
                    const results = await runJasmineSuite(browser, url, message => fs.appendFileSync(logPath, `[${name}] ${message}\n`));
                    suite.time = results.totalTime / 1000;
                    let passed = 0;
                    let skipped = 0;
                    let failedSpecs = 0;
                    for (const spec of results.specs) {
                        const className = spec.fullName.slice(0, -(spec.description.length + 1));
                        const testCase: JUnitTestCase = { name: spec.fullName, className: className ? `${name}.${className}` : name };
                        suite.testCases.push(testCase);
                        if (spec.duration !== undefined && spec.duration !== null) {
                            testCase.time = spec.duration / 1000;
                        }

                        if (spec.status === "failed") {
                            failed = true;
                            failedSpecs++;
                            const message = spec.failures.join("\n");
                            testCase.failure = message;
                            console.error(`${name}: ${spec.fullName}\n${message}`);
                        } else if (spec.status === "passed") {
                            passed++;
                        } else {
                            skipped++;
                            testCase.skipped = true;
                        }
                    }

                    console.log(`${name}: ${passed} passed, ${failedSpecs} failed, ${skipped} skipped.`);
                    if (results.failures.length > 0) {
                        throw new Error(results.failures.join("\n"));
                    }
                    if (passed + failedSpecs === 0 || (results.overallStatus !== "passed" && failedSpecs === 0)) {
                        throw new Error(`Jasmine did not complete a valid run (${results.overallStatus}).`);
                    }

                    // Rewrite after each browser so completed results survive an abrupt exit.
                    writeJUnitReport(reportPath, suites);
                } catch (error) {
                    recordRunnerError(suite, name, error);
                }
            },
        });

        return failed ? 1 : 0;
    } finally {
        if (runnerServer) {
            await runnerServer.close();
        }
    }
}

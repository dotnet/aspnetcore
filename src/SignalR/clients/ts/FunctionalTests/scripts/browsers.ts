// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import * as _debug from "debug";
import * as fs from "fs";
import { Browser, BrowserType, chromium, errors, firefox, webkit } from "playwright-core";

const debug = _debug("signalr-functional-tests:browser");

export interface BrowserRunCallbacks {
    run: (name: string, browser: Browser) => Promise<void>;
    onLaunchError: (name: string, error: unknown) => void;
}

function isBrowserInstalled(browserType: BrowserType): boolean {
    try {
        return fs.existsSync(browserType.executablePath());
    } catch {
        // BrowserType.executablePath() throws when the browser is not supported on the current platform.
        return false;
    }
}

async function tryLaunch(browserType: BrowserType, timeout: number, channel?: string): Promise<Browser | undefined> {
    try {
        return await browserType.launch({ channel, timeout });
    } catch (error) {
        if (error instanceof errors.TimeoutError) {
            throw error;
        }

        debug(`Skipping ${channel || browserType.name()}: ${error}`);
        return undefined;
    }
}

export async function runInBrowsers(allBrowsers: boolean, launchTimeout: number, callbacks: BrowserRunCallbacks): Promise<void> {
    let browserCount = 0;

    const runCandidate = async (name: string, launch: () => Promise<Browser | undefined>): Promise<boolean> => {
        let browser: Browser | undefined;
        try {
            browser = await launch();
            if (!browser) {
                return false;
            }
        } catch (error) {
            browserCount++;
            callbacks.onLaunchError(name, error);
            return true;
        }

        browserCount++;
        try {
            await callbacks.run(name, browser);
        } finally {
            await browser.close();
        }

        return true;
    };

    // Prefer an installed Chrome, then Playwright's own Chromium builds. None are ever downloaded by this script.
    if (!(await runCandidate("Chrome", () => tryLaunch(chromium, launchTimeout, "chrome"))) &&
        !(await runCandidate("Chromium", () => tryLaunch(chromium, launchTimeout)))) {
        if (isBrowserInstalled(chromium)) {
            await runCandidate("Chromium", () => chromium.launch({ channel: "chromium", timeout: launchTimeout }));
        } else {
            console.log("Chrome is not installed and neither is Playwright's Chromium ('npx playwright-core install chromium'). Skipping Chrome.");
        }
    }

    if (allBrowsers) {
        if (!(await runCandidate("Edge", () => tryLaunch(chromium, launchTimeout, "msedge")))) {
            console.log("Microsoft Edge is not installed. Skipping Edge.");
        }

        if (isBrowserInstalled(firefox)) {
            await runCandidate("Firefox", () => firefox.launch({ timeout: launchTimeout }));
        } else {
            console.log("Playwright Firefox is not installed; run 'npx playwright-core install firefox' to enable it. Skipping Firefox.");
        }

        if (isBrowserInstalled(webkit)) {
            await runCandidate("WebKit", () => webkit.launch({ timeout: launchTimeout }));
        } else {
            console.log("Playwright WebKit is not installed; run 'npx playwright-core install webkit' to enable it. Skipping WebKit.");
        }
    }

    if (browserCount === 0) {
        console.log("Unable to locate any suitable browsers. Skipping browser functional tests.");
    }
}

// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import * as fs from "fs";
import * as path from "path";
import { Browser, BrowserType, chromium, firefox, webkit } from "playwright-core";

export interface BrowserRunCallbacks {
    run: (name: string, browser: Browser) => Promise<void>;
    onLaunchError: (name: string, error: unknown) => void;
}

// Match the standard install locations used by Playwright's branded 'chrome' and 'msedge' channels
// so we can distinguish a missing browser from a launch failure without matching error strings.
const channelPaths: Record<"chrome" | "msedge", { [platform: string]: string | undefined }> = {
    chrome: {
        darwin: "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
        linux: "/opt/google/chrome/chrome",
        win32: "\\Google\\Chrome\\Application\\chrome.exe",
    },
    msedge: {
        darwin: "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge",
        linux: "/opt/microsoft/msedge/msedge",
        win32: "\\Microsoft\\Edge\\Application\\msedge.exe",
    },
};

function isChannelInstalled(channel: "chrome" | "msedge"): boolean {
    const suffix = channelPaths[channel][process.platform];
    if (!suffix) {
        return false;
    }

    const prefixes = process.platform === "win32"
        ? [
            process.env.LOCALAPPDATA,
            process.env.PROGRAMFILES,
            process.env["PROGRAMFILES(X86)"],
            process.env.HOMEDRIVE ? `${process.env.HOMEDRIVE}\\Program Files` : undefined,
            process.env.HOMEDRIVE ? `${process.env.HOMEDRIVE}\\Program Files (x86)` : undefined,
        ].filter((prefix): prefix is string => Boolean(prefix))
        : [""];

    return prefixes.some(prefix => fs.existsSync(path.join(prefix, suffix)));
}

function isBrowserInstalled(browserType: BrowserType): boolean {
    try {
        return fs.existsSync(browserType.executablePath());
    } catch {
        // BrowserType.executablePath() throws when the browser is not supported on the current platform.
        return false;
    }
}

export async function runInBrowsers(allBrowsers: boolean, launchTimeout: number, callbacks: BrowserRunCallbacks): Promise<void> {
    let browserCount = 0;

    const runBrowser = async (name: string, launch: () => Promise<Browser>): Promise<void> => {
        browserCount++;
        let browser: Browser;
        try {
            browser = await launch();
        } catch (error) {
            callbacks.onLaunchError(name, error);
            return;
        }

        try {
            await callbacks.run(name, browser);
        } finally {
            await browser.close();
        }
    };

    // Prefer an installed Chrome, then Playwright's own Chromium build. None are ever downloaded by this script.
    if (isChannelInstalled("chrome")) {
        await runBrowser("Chrome", () => chromium.launch({ channel: "chrome", timeout: launchTimeout }));
    } else if (isBrowserInstalled(chromium)) {
        await runBrowser("Chromium", () => chromium.launch({ channel: "chromium", timeout: launchTimeout }));
    } else {
        console.log("Chrome is not installed and neither is Playwright's Chromium ('npx playwright-core install chromium'). Skipping Chrome.");
    }

    if (allBrowsers) {
        if (isChannelInstalled("msedge")) {
            await runBrowser("Edge", () => chromium.launch({ channel: "msedge", timeout: launchTimeout }));
        } else {
            console.log("Microsoft Edge is not installed. Skipping Edge.");
        }

        if (isBrowserInstalled(firefox)) {
            await runBrowser("Firefox", () => firefox.launch({ timeout: launchTimeout }));
        } else {
            console.log("Playwright Firefox is not installed; run 'npx playwright-core install firefox' to enable it. Skipping Firefox.");
        }

        if (isBrowserInstalled(webkit)) {
            await runBrowser("WebKit", () => webkit.launch({ timeout: launchTimeout }));
        } else {
            console.log("Playwright WebKit is not installed; run 'npx playwright-core install webkit' to enable it. Skipping WebKit.");
        }
    }

    if (browserCount === 0) {
        console.log("Unable to locate any suitable browsers. Skipping browser functional tests.");
    }
}

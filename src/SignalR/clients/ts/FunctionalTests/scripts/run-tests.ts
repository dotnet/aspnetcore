// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { ChildProcess, exec, spawn } from "child_process";
import { EOL } from "os";
import { Readable } from "stream";

import * as fs from "fs";
import * as path from "path";

import { runBrowserTests } from "./run-browser-tests";

import * as _debug from "debug";

const debug = _debug("signalr-functional-tests:run");

const ARTIFACTS_DIR = path.resolve(__dirname, "..", "..", "..", "..", "..", "..", "artifacts");
const LOGS_DIR = path.resolve(ARTIFACTS_DIR, "log");

fs.mkdirSync(LOGS_DIR, { recursive: true });

process.on("unhandledRejection", (reason) => {
    console.error(`Unhandled promise rejection: ${reason}`);
    process.exit(1);
});

// If this process takes more than 20 minutes, we're outta here
setTimeout(() => {
    console.error("Bail out! Tests took more than 20 minutes to run. Aborting.");
    process.exit(1);
}, 1000 * 60 * 20);

function waitForMatches(command: string, process: ChildProcess, regex: RegExp, matchCount: number): Promise<string[]> {
    return new Promise<string[]>((resolve, reject) => {
        const commandDebug = _debug(`${command}`);
        try {
            let lastLine = "";
            let results: string[] = null;

            async function onData(this: Readable, chunk: string | Buffer): Promise<void> {
                try {
                    chunk = chunk.toString();

                    // Process lines
                    let lineEnd = chunk.indexOf(EOL);
                    while (lineEnd >= 0) {
                        const chunkLine = lastLine + chunk.substring(0, lineEnd);
                        lastLine = "";

                        chunk = chunk.substring(lineEnd + EOL.length);
                        const res = regex.exec(chunkLine);
                        if (results == null && res != null) {
                            results = res;
                        } else if (res != null) {
                            results = Array<string>().concat(results, res);
                        }

                        // * 2 because each match will have the original line plus the match
                        if (results && results.length >= matchCount * 2) {
                            resolve(results);
                            return;
                        }

                        commandDebug(chunkLine);
                        lineEnd = chunk.indexOf(EOL);
                    }

                    lastLine = chunk.toString();
                } catch (e) {
                    this.removeAllListeners("data");
                    reject(e);
                }
            }

            process.on("close", async (code, signal) => {
                console.log(`${command} process exited with code: ${code}`);
                global.process.exit(1);
            });

            process.stdout.on("data", onData.bind(process.stdout));
            process.stderr.on("data", (chunk) => {
                onData.bind(process.stderr)(chunk);
                console.error(`${command} | ${chunk.toString()}`);
            });
        } catch (e) {
            reject(e);
        }
    });
}

let configuration = process.env['npm_config_configuration'] || "Debug";
let spec: string;
let allBrowsers = false;
let skipNode = false;

for (let i = 2; i < process.argv.length; i += 1) {
    switch (process.argv[i]) {
        case "--configuration":
            i += 1;
            configuration = process.argv[i];
            break;
        case "-v":
        case "--verbose":
            _debug.enable("signalr-functional-tests:*");
            break;
        case "-vv":
        case "--very-verbose":
            _debug.enable("*");
            break;
        case "--spec":
            i += 1;
            spec = process.argv[i];
            break;
        case "--skip-node":
            skipNode = true;
            break;
        case "-a":
        case "--all-browsers":
            allBrowsers = true;
            break;
    }
}

function runJest(httpsUrl: string, httpUrl: string) {
    if (skipNode) {
        console.log("Skipping NodeJS tests because '--skip-node' was specified.");
        return 0;
    }

    const jestPath = path.resolve(__dirname, "..", "..", "..", "..", "..", "..", "node_modules", "jest", "bin", "jest.js");
    const configPath = path.resolve(__dirname, "..", "func.jest.config.js");

    console.log("Starting Node tests using Jest.");
    return new Promise<number>((resolve, reject) => {
        const logStream = fs.createWriteStream(path.resolve(LOGS_DIR, "node.functionaltests.log"));
        // Use NODE_TLS_REJECT_UNAUTHORIZED to allow our test cert to be used by the Node tests (NEVER use this environment variable outside of testing)
        const p = exec(`"${process.execPath}" "${jestPath}" --config "${configPath}"`, { env: { SERVER_URL: `${httpsUrl};${httpUrl}`, NODE_TLS_REJECT_UNAUTHORIZED: 0 as any }, timeout: 200000, maxBuffer: 10 * 1024 * 1024 },
            (error: any, stdout, stderr) => {
                console.log("Finished Node tests.");
                if (error) {
                    console.log(error.message);
                    return resolve(error.code);
                }
                return resolve(0);
            });
        p.stdout.pipe(logStream);
        p.stderr.pipe(logStream);
    });
}

(async () => {
    try {
        const serverPath = path.resolve(ARTIFACTS_DIR, "bin", "SignalR.Client.FunctionalTestApp", configuration, "net11.0", "SignalR.Client.FunctionalTestApp.dll");

        debug(`Launching Functional Test Server: ${serverPath}`);
        const desiredServerUrl = "https://127.0.0.1:0;http://127.0.0.1:0";
        const dotnet = spawn("dotnet", [serverPath], {
            env: {
                ...process.env,
                ["ASPNETCORE_URLS"]: desiredServerUrl,
            },
        });

        function cleanup() {
            if (dotnet && !dotnet.killed) {
                console.log("Terminating dotnet process");
                dotnet.kill();
            }
        }

        const logStream = fs.createWriteStream(path.resolve(LOGS_DIR, "ts.functionaltests.dotnet.log"));
        dotnet.stdout.pipe(logStream);

        process.on("SIGINT", cleanup);
        process.on("exit", cleanup);

        debug("Waiting for Functional Test Server to start");
        const matches = await waitForMatches("dotnet", dotnet, /Now listening on: (https?:\/\/[^\/]+:[\d]+)/, 2);

        // The order of HTTP and HTTPS isn't guaranteed
        let httpsUrl;
        let httpUrl;
        if (matches[1].indexOf("https://") == 0) {
            httpsUrl = matches[1];
        } else if (matches[3].indexOf("https://") == 0) {
            httpsUrl = matches[3];
        }
        if (matches[1].indexOf("http://") == 0) {
            httpUrl = matches[1];
        } else if (matches[3].indexOf("http://") == 0) {
            httpUrl = matches[3];
        }

        if (!httpUrl || !httpsUrl) {
            console.error("Unable to identify URLs");
            process.exit(1);
        }

        debug(`Functional Test Server has started at ${httpsUrl} and ${httpUrl}`);

        const jestExit = await runJest(httpsUrl, httpUrl);
        const browserExit = await runBrowserTests(httpsUrl, httpUrl, LOGS_DIR, allBrowsers);
        console.log(`jest exit code: ${jestExit}`);
        console.log(`browser exit code: ${browserExit}`);

        process.exit(jestExit !== 0 ? jestExit : browserExit);
    } catch (e) {
        console.error(e);
        process.exit(1);
    }
})();

// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import * as fs from "fs";

export interface JUnitTestCase {
    name: string;
    className: string;
    time?: number;
    failure?: string;
    skipped?: boolean;
}

export interface JUnitTestSuite {
    name: string;
    time: number;
    testCases: JUnitTestCase[];
}

function escapeXml(value: string): string {
    // Drop characters that are not allowed in XML 1.0 documents.
    return value.replace(/[^\x09\x0A\x0D\x20-\uD7FF\uE000-\uFFFD\u{10000}-\u{10FFFF}]/gu, "")
        .replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");
}

export function writeJUnitReport(reportPath: string, suites: JUnitTestSuite[]): void {
    const count = (cases: JUnitTestCase[]) => ({
        tests: cases.length,
        failures: cases.filter(c => c.failure !== undefined).length,
        skipped: cases.filter(c => c.skipped).length,
    });
    const counts = (c: { tests: number; failures: number; skipped: number }) =>
        `tests="${c.tests}" failures="${c.failures}" errors="0" skipped="${c.skipped}"`;
    const lines = ['<?xml version="1.0" encoding="UTF-8"?>',
        `<testsuites ${counts(count(suites.reduce<JUnitTestCase[]>((all, s) => all.concat(s.testCases), [])))}>`];
    for (const suite of suites) {
        lines.push(`  <testsuite name="${escapeXml(suite.name)}" time="${suite.time}" ${counts(count(suite.testCases))}>`);
        for (const testCase of suite.testCases) {
            const time = testCase.time === undefined ? "" : ` time="${testCase.time}"`;
            const open = `    <testcase name="${escapeXml(testCase.name)}" classname="${escapeXml(testCase.className)}"${time}`;
            if (testCase.failure !== undefined) {
                const message = escapeXml(testCase.failure);
                lines.push(`${open}>`, `      <failure message="${message.replace(/\r?\n/g, "&#10;")}">${message}</failure>`, "    </testcase>");
            } else if (testCase.skipped) {
                lines.push(`${open}>`, "      <skipped/>", "    </testcase>");
            } else {
                lines.push(`${open}/>`);
            }
        }
        lines.push("  </testsuite>");
    }
    lines.push("</testsuites>", "");
    fs.writeFileSync(reportPath, lines.join("\n"));
}

# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

"""Convert the Build Insights check for a pull request into a versioned evidence contract.

The contract records only what the check reports. It never assigns a verdict such as
"flaky" or "caused by this PR", and it records every known gap in the data explicitly.
"""

import html
import json
import os
from pathlib import Path
import re
import subprocess
import sys

from log_excerpt import enrich
from render_comment import render


SCHEMA_VERSION = 1
# GitHub limits check run output text to 65,535 characters.
CHECK_OUTPUT_LIMIT = 65535
CHECK_OUTPUT_NEAR_LIMIT = CHECK_OUTPUT_LIMIT - 1024
FIELD_LIMIT = 2000

SECTION = re.compile(r"<h2\b[^>]*>(.*?)</h2>", re.I | re.S)
PIPELINE = re.compile(r":small_blue_diamond:\s*<a\b[^>]*>\s*<b>\s*\[All failing tests from ([^\]<]+)\]\s*</b>", re.I | re.S)
HIDDEN = re.compile(r":warning:\s*(\d+) failing tests? not displayed", re.I)
TEST = re.compile(r"<summary>\s*:x:\s*<b>(.*?)</b>(.*?)</summary>", re.I | re.S)
BUILD = re.compile(r"<h4\b[^>]*>(.*?)</h4>", re.I | re.S)
LINK = re.compile(r'<a\s+href="([^"]*)"[^>]*>(.*?)</a>', re.I | re.S)
FIELD = re.compile(r"<dt>\s*([^<>]+?)\s*</dt>\s*<dd>\s*<pre>(.*?)</pre>\s*</dd>", re.I | re.S)
RESULT = re.compile(r":x:\s*<b>(.*?)</b>", re.I | re.S)
ERROR = re.compile(r"<ul>\s*:x:(.*?)</ul>", re.I | re.S)
ISSUE = re.compile(r"https://github\.com/[^/]+/[^/]+/issues/[1-9]\d*")
RATE = re.compile(r"\[(\d+(?:\.\d+)?)% failure rate\]", re.I)


def text(value):
    return html.unescape(re.sub(r"<[^>]*>", "", value)).strip()


def clip(value):
    return value[:FIELD_LIMIT] if value else None


def links(value):
    return [(text(label), html.unescape(url)) for url, label in LINK.findall(value)]


def rows(section, pattern):
    matches = list(pattern.finditer(section))
    for index, match in enumerate(matches):
        end = matches[index + 1].start() if index + 1 < len(matches) else len(section)
        yield match, section[match.end():end]


def failure_fields(body):
    fields = {label.lower(): text(value) for label, value in FIELD.findall(body)}
    stack = fields.get("callstack") or fields.get("stack trace")
    return dict(exception=clip(fields.get("exception message")), stack=clip(stack))


def parse_report(report):
    """Parse the Build Insights check output into raw known-issue, test, and build rows."""
    known, tests, builds = [], [], []
    reported_tests = hidden_tests = 0
    for heading, section in rows(report, SECTION):
        title = text(heading[1]).lower()
        if known_kind := re.fullmatch(r"known (\w+) errors(?: \([^)]+\))?", title):
            for entry in ERROR.findall(section):
                references = links(entry)
                if not references:
                    continue
                name, details = references[0]
                issues = [dict(title=title, url=url) for title, url in references[1:] if ISSUE.fullmatch(url)]
                if issues and not any(item["name"] == name and item["issues"] == issues for item in known):
                    known.append(dict(kind=known_kind[1], name=name, details_url=details, issues=issues))
        elif title == "test failures" or title.startswith("test failures ("):
            if count := re.match(r"test failures \((\d+) tests? failed\)", title):
                reported_tests += int(count[1])
            hidden_tests += sum(int(count) for count in HIDDEN.findall(section))
            pipelines = list(rows(section, PIPELINE)) or [(None, section)]
            for pipeline, pipeline_body in pipelines:
                for test, body in rows(pipeline_body, TEST):
                    summary_links = links(test[2])
                    fields = failure_fields(RESULT.split(body, maxsplit=1)[0])
                    crash = re.search(r"<blockquote>(.*?)</blockquote>", body, re.I | re.S)
                    rate = next(((match[1], url) for label, url in summary_links if (match := RATE.fullmatch(label))), None)
                    tests.append(dict(
                        name=text(test[1]),
                        pipeline=text(pipeline[1]) if pipeline else None,
                        exception=fields["exception"] or clip(text(crash[1]) if crash else None),
                        stack=fields["stack"],
                        subresults=[
                            dict(name=text(result[1]), **failure_fields(result_body))
                            for result, result_body in rows(body, RESULT)
                        ],
                        details_url=dict(summary_links).get("[Details]"),
                        console_url=dict(summary_links).get("[Console]"),
                        rate=rate,
                    ))
        elif title == "build failures" or title.startswith("build failures ("):
            for build, body in rows(section, BUILD):
                build_links = links(build[1])
                builds.append(dict(
                    name=text(build[1]).removesuffix("/").strip(),
                    details_url=build_links[-1][1] if build_links else None,
                    errors=[clip(text(error)) for error in ERROR.findall(body)],
                ))
    return dict(known=known, tests=tests, builds=builds, reported_tests=reported_tests, hidden_tests=hidden_tests)


def build_evidence(pr, check, parsed):
    """Join parsed rows into the evidence contract. Contains no verdicts."""
    known_by_name = {}
    for item in parsed["known"]:
        known_by_name.setdefault(item["name"], []).extend(item["issues"])

    failures, joined = [], set()
    for build in parsed["builds"]:
        failures.append(dict(
            kind="build", name=build["name"], pipeline=None,
            known_issues=known_by_name.get(build["name"], []),
            error=build["errors"][0] if build["errors"] else None,
            errors=build["errors"], stack=None, subresults=[],
            details_url=build["details_url"], console_url=None,
            history=dict(status="not_applicable"),
        ))
        joined.add(build["name"])
    for test in parsed["tests"]:
        rate = test["rate"]
        failures.append(dict(
            kind="test", name=test["name"], pipeline=test["pipeline"],
            known_issues=known_by_name.get(test["name"], []),
            error=test["exception"], errors=[test["exception"]] if test["exception"] else [],
            stack=test["stack"], subresults=test["subresults"],
            details_url=test["details_url"], console_url=test["console_url"],
            history=dict(status="reported", failure_rate_percent=rate[0], url=rate[1]) if rate else dict(status="not_reported"),
        ))
        joined.add(test["name"])
    for item in parsed["known"]:
        if item["name"] in joined:
            continue
        joined.add(item["name"])
        failures.append(dict(
            kind=item["kind"] if item["kind"] in ("test", "build") else "unknown", name=item["name"], pipeline=None,
            known_issues=known_by_name[item["name"]], error=None, errors=[], stack=None, subresults=[],
            details_url=item["details_url"], console_url=None,
            history=dict(status="not_reported" if item["kind"] == "test" else "not_applicable"),
        ))

    output_length = max(len(check["output"].get(field) or "") for field in ("text", "summary"))
    parsed_tests = len(parsed["tests"])
    return dict(
        schema_version=SCHEMA_VERSION,
        pr=dict(number=pr["number"], head_sha=pr["head"]["sha"], base_sha=pr["base"]["sha"]),
        source=dict(
            name="Build Insights check run", url=check["html_url"],
            status=check["status"], conclusion=check["conclusion"],
        ),
        failures=failures,
        completeness=dict(
            reported_test_failures=parsed["reported_tests"],
            listed_test_failures=parsed_tests,
            hidden_test_failures=parsed["hidden_tests"],
            unlisted_test_failures=max(parsed["reported_tests"] - parsed_tests, 0),
            history_not_reported=sum(failure["history"]["status"] == "not_reported" for failure in failures),
            check_output_length=output_length,
            check_output_possibly_truncated=output_length >= CHECK_OUTPUT_NEAR_LIMIT,
            field_character_limit=FIELD_LIMIT,
        ),
    )


def github(resource, *args):
    return json.loads(subprocess.check_output(
        ["gh", "api", f"repos/{os.environ['GITHUB_REPOSITORY']}/{resource}", *args],
    ))


def is_build_insights(check, head):
    return (
        check["head_sha"] == head
        and check["name"] == "Build Insights"
        and check["app"]["slug"] == "build-insights"
    )


def is_same_repository(pr):
    head_repo = pr["head"]["repo"]
    return bool(head_repo and not head_repo["fork"] and head_repo["id"] == pr["base"]["repo"]["id"])


def latest_check(head):
    pages = github(f"commits/{head}/check-runs?check_name=Build%20Insights&per_page=100", "--paginate", "--slurp")
    return max(
        (check for page in pages for check in page["check_runs"] if is_build_insights(check, head)),
        key=lambda check: check["id"],
        default=None,
    )


def is_failure(check):
    return bool(check and check["status"] == "completed" and check["conclusion"] == "failure")


def collect(number, expected_sha=""):
    """Return (evidence, None) for a red Build Insights report, or (None, reason) to skip."""
    if not re.fullmatch(r"[1-9][0-9]*", number):
        raise ValueError("pr_number must be a positive integer.")

    pr = github(f"pulls/{number}")
    if pr["state"] != "open":
        return None, f"PR #{number} is no longer open."
    if not is_same_repository(pr):
        return None, f"PR #{number} does not have a non-fork head in the same repository."

    head = pr["head"]["sha"]
    if expected_sha and head != expected_sha:
        return None, f"PR #{number} moved to a different head."
    check = latest_check(head)
    if not is_failure(check):
        return None, f"No completed Build Insights failure for {head}."

    for field in ("text", "summary"):
        if report := check["output"].get(field):
            parsed = parse_report(report)
            if parsed["known"] or parsed["tests"] or parsed["builds"]:
                return build_evidence(pr, check, parsed), None
    return None, f"No recognized failure rows in {check['html_url']}."


def main(number, destination):
    evidence, reason = collect(number, os.environ.get("EXPECTED_SHA", ""))
    if evidence is None:
        print(f"Skipping PR #{number}: {reason}")
        return
    enrich(evidence["failures"])
    destination.mkdir(parents=True, exist_ok=True)
    (destination / "evidence.json").write_text(json.dumps(evidence, indent=2) + "\n", encoding="utf-8")
    (destination / "comment.md").write_text(render(evidence), encoding="utf-8")
    if output := os.environ.get("GITHUB_OUTPUT"):
        with open(output, "a", encoding="utf-8") as stream:
            stream.write(f"head_sha={evidence['pr']['head_sha']}\nbase_sha={evidence['pr']['base_sha']}\n")


if __name__ == "__main__":
    main(sys.argv[1], Path(sys.argv[2]))

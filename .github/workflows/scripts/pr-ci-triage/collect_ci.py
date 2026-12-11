# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

import html
import json
import os
from pathlib import Path
import re
import subprocess
import sys


SECTION = re.compile(r"<h2\b[^>]*>(.*?)</h2>", re.I | re.S)
TEST = re.compile(r"<summary>\s*:x:\s*<b>(.*?)</b>(.*?)</summary>", re.I | re.S)
BUILD = re.compile(r"<h4\b[^>]*>(.*?)</h4>", re.I | re.S)
LINK = re.compile(r'<a\s+href="([^"]*)"[^>]*>(.*?)</a>', re.I | re.S)
FIELD = re.compile(r"<dt>\s*([^<>]+?)\s*</dt>\s*<dd>\s*<pre>(.*?)</pre>\s*</dd>", re.I | re.S)
RESULT = re.compile(r":x:\s*<b>(.*?)</b>", re.I | re.S)
DIFF_LIMIT = 128 * 1024


def text(value):
    return html.unescape(re.sub(r"<[^>]*>", "", value)).strip()


def links(value):
    return [(text(label), html.unescape(url)) for url, label in LINK.findall(value)]


def prefilled_links(value):
    return {
        label: url
        for label, url in links(value)
        if url.startswith("https://build-insights.dot.net/known-issues/new?")
    }


def rows(section, pattern):
    matches = list(pattern.finditer(section))
    for index, match in enumerate(matches):
        end = matches[index + 1].start() if index + 1 < len(matches) else len(section)
        yield match, section[match.end():end]


def failure_fields(body):
    fields = {label.lower(): text(value)[:2000] for label, value in FIELD.findall(body)}
    return dict(exception=fields.get("exception message"), stack=fields.get("callstack") or fields.get("stack trace"))


def parse_report(report):
    known, tests, builds = [], [], []
    reported_tests = 0
    for heading, section in rows(report, SECTION):
        title = text(heading[1]).lower()
        if re.fullmatch(r"known .+ errors(?: \([^)]+\))?", title):
            for entry in re.findall(r"<ul>\s*:x:(.*?)</ul>", section, re.I | re.S):
                references = links(entry)
                if not references:
                    continue
                name, details = references[0]
                for issue_title, issue_url in references[1:]:
                    if re.fullmatch(r"https://github\.com/[^/]+/[^/]+/issues/[1-9]\d*", issue_url):
                        record = dict(name=name, details=details, issue_title=issue_title, issue_url=issue_url)
                        if not any(item["name"] == name and item["issue_url"] == issue_url for item in known):
                            known.append(record)
        elif title == "test failures" or title.startswith("test failures ("):
            if count := re.match(r"test failures \((\d+) tests? failed\)", title):
                reported_tests += int(count[1])
            for test, body in rows(section, TEST):
                summary_links = links(test[2])
                primary_body = RESULT.split(body, maxsplit=1)[0]
                fields = failure_fields(primary_body)
                subresults = [
                    dict(name=text(result[1]), **failure_fields(result_body))
                    for result, result_body in rows(body, RESULT)
                ]
                crash = re.search(r"<blockquote>(.*?)</blockquote>", body, re.I | re.S)
                history = next(
                    (dict(rate=match[1], url=url) for label, url in summary_links
                     if (match := re.fullmatch(r"\[(\d+(?:\.\d+)?)% failure rate\]", label, re.I))),
                    None,
                )
                tests.append(dict(
                    name=text(test[1]),
                    exception=fields["exception"] or (text(crash[1])[:2000] if crash else None),
                    stack=fields["stack"],
                    subresults=subresults,
                    details=dict(summary_links).get("[Details]"),
                    history=history,
                    prefilled_kbe=prefilled_links(body),
                ))
        elif title == "build failures" or title.startswith("build failures ("):
            for build, body in rows(section, BUILD):
                builds.append(dict(
                    name=text(build[1]).removesuffix(" /"),
                    details=links(build[1]),
                    errors=[text(error)[:2000] for error in re.findall(r"<ul>\s*:x:(.*?)</ul>", body, re.I | re.S)],
                    prefilled_kbe=prefilled_links(body),
                ))
    return dict(known=known, tests=tests, builds=builds, report_truncated=reported_tests > len(tests))


def github(resource, *args):
    return json.loads(subprocess.check_output(
        ["gh", "api", f"repos/{os.environ['GITHUB_REPOSITORY']}/{resource}", *args],
    ))


def git_diff(merge_base, head, *args):
    return ["git", "diff", "--no-ext-diff", "--no-textconv", *args, merge_base, head, "--"]


def collect(number, destination):
    if not re.fullmatch(r"[1-9][0-9]*", number):
        raise ValueError("pr_number must be a positive integer.")

    pr = github(f"pulls/{number}")
    if pr["state"] != "open":
        print(f"Skipping PR #{number}: it is no longer open.")
        return
    head, base = pr["head"]["sha"], pr["base"]["sha"]
    pages = github(f"commits/{head}/check-runs?check_name=Build%20Insights&per_page=100", "--paginate", "--slurp")
    check = max(
        (check for page in pages for check in page["check_runs"] if check["app"]["slug"] == "build-insights"),
        key=lambda check: check["id"],
        default=None,
    )
    if not check or check["status"] != "completed" or check["conclusion"] == "success":
        print(f"Skipping PR #{number}: Build Insights is missing, pending, or green for {head}.")
        return

    failures = parse_report(check["output"]["text"] or "")
    if not (failures["known"] or failures["tests"] or failures["builds"]):
        print(f"Skipping PR #{number}: no recognized failure rows in {check['html_url']}.")
        return

    merge_base = github(f"compare/{base}...{head}?per_page=1")["merge_base_commit"]["sha"]
    # Fetch commit objects only. Never check out or execute PR files.
    subprocess.run(["git", "fetch", "--no-tags", "--depth=1", "origin", merge_base, head], check=True)
    paths = subprocess.check_output(git_diff(merge_base, head, "--name-only", "-z"))
    destination.mkdir(parents=True, exist_ok=True)
    patch = destination / "pr.diff"
    with patch.open("wb") as stream:
        subprocess.run(git_diff(merge_base, head), stdout=stream, check=True)
    truncated = patch.stat().st_size > DIFF_LIMIT
    if truncated:
        with patch.open("r+b") as stream:
            stream.truncate(DIFF_LIMIT)

    evidence = dict(
        pr_number=int(number), head_sha=head, base_sha=base, merge_base=merge_base,
        head_ref=pr["head"]["ref"], base_ref=pr["base"]["ref"], diff_truncated=truncated,
        changed_files=paths.decode("utf-8", errors="replace").split("\0")[:-1],
        check={key: check[key] for key in ("status", "conclusion", "html_url")},
        **failures,
    )
    (destination / "evidence.json").write_text(json.dumps(evidence, indent=2) + "\n", encoding="utf-8")
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
        output.write(f"head_sha={head}\nbase_sha={base}\n")


if __name__ == "__main__":
    collect(sys.argv[1], Path(sys.argv[2]))

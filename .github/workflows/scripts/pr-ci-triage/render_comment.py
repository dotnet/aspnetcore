# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

"""Render the CI triage evidence contract as a deterministic pull request comment."""

import json
from pathlib import Path
import sys


MARKER = "<!-- pr-ci-triage -->"
MAX_ROWS = 30
ERROR_LENGTH = 200
# GitHub rejects comment bodies longer than 65,536 characters.
BODY_LIMIT = 60000
FOOTER = (
    "<sub>Generated deterministically from the Build Insights check only. "
    "Failure rates are Build Insights history across branches, not rates for this PR. "
    "Failures without a matched issue are not classified as flaky or caused by this PR.</sub>\n"
)


def wake_marker(head_sha):
    return f"<!-- bi-ci-failure head_sha={head_sha} -->"


def cell(value):
    value = " ".join((value or "").split())
    return value.replace("|", "\\|")


def code(value):
    value = cell(value).replace("`", "'")
    if len(value) > ERROR_LENGTH:
        value = value[:ERROR_LENGTH - 1] + "…"
    return f"`{value}`" if value else "Not reported"


def error(failure):
    more = len(failure["errors"]) - 1
    return code(failure["error"]) + (f" (+{more} more)" if more > 0 else "")


def link(label, url):
    label = cell(label).replace("[", "\\[").replace("]", "\\]")
    return f"[{label}]({url})" if url else label


def failure_name(failure):
    name = code(failure["name"])
    if failure["pipeline"]:
        name += f" ({cell(failure['pipeline'])})"
    return name


def history(failure):
    match failure["history"]["status"]:
        case "reported":
            return link(f"{failure['history']['failure_rate_percent']}%", failure["history"]["url"])
        case "not_reported":
            return "Not reported"
        case _:
            return "N/A"


def details(failure):
    parts = [link(label, failure[key]) for label, key in (("Details", "details_url"), ("Console", "console_url")) if failure[key]]
    return " · ".join(parts) or "None"


def table(header, failures, row):
    lines = [header, "| " + " | ".join("---" for _ in header.strip("|").split("|")) + " |"]
    lines += [row(failure) for failure in failures[:MAX_ROWS]]
    return lines


def data_limits(evidence, unmatched, omitted):
    completeness = evidence["completeness"]
    notes = []
    if completeness["unlisted_test_failures"] or completeness["hidden_test_failures"]:
        notes.append(
            f"Build Insights reported {completeness['reported_test_failures']} failed tests but listed only "
            f"{completeness['listed_test_failures']}. The others aren't shown here; open the pipeline test results "
            "from Build Insights."
        )
    if completeness["check_output_possibly_truncated"]:
        notes.append(
            f"The Build Insights output is {completeness['check_output_length']:,} characters, near GitHub's limit, "
            "so later failures may be missing."
        )
    if missing := sum(failure["history"]["status"] == "not_reported" for failure in unmatched):
        notes.append(f"Build Insights did not report a failure rate for {missing} test failure(s). A missing rate is not a 0% rate.")
    if omitted:
        notes.append(f"This comment shows at most {MAX_ROWS} rows per table; {omitted} more are in Build Insights.")
    return notes


def log_details(failures):
    lines = []
    for failure in failures[:MAX_ROWS]:
        excerpt = failure.get("log_excerpt")
        status = failure.get("log_excerpt_status")
        if not (excerpt or status or failure["stack"]):
            continue
        lines += ["", f"##### {failure_name(failure)}", ""]
        if failure["stack"]:
            lines += ["    " + line for line in failure["stack"].splitlines()]
            lines += [""]
        if excerpt:
            lines += ["Public log tail:", ""]
            lines += ["    " + line for line in excerpt.splitlines()]
        elif status:
            lines += [status]
    return lines


def render(evidence):
    if evidence.get("schema_version") != 1:
        raise ValueError(f"Unsupported evidence schema_version: {evidence.get('schema_version')!r}")

    failures = evidence["failures"]
    matched = [failure for failure in failures if failure["known_issues"]]
    unmatched = [failure for failure in failures if not failure["known_issues"]]
    omitted = max(len(matched) - MAX_ROWS, 0) + max(len(unmatched) - MAX_ROWS, 0)

    lines = [
        MARKER,
        *([wake_marker(evidence["pr"]["head_sha"])] if unmatched else []),
        "### CI triage",
        "",
        f"{link('Build Insights', evidence['source']['url'])} for `{evidence['pr']['head_sha'][:7]}`: "
        f"{len(unmatched)} without a matched issue, {len(matched)} matched to a known issue.",
    ]
    if unmatched:
        lines += ["", "#### Without a matched issue", ""]
        lines += table(
            "| Failure | Type | Error | Failure rate | Links |",
            unmatched,
            lambda failure: (
                f"| {failure_name(failure)} | {failure['kind'].capitalize()} | {error(failure)} "
                f"| {history(failure)} | {details(failure)} |"
            ),
        )
    if matched:
        lines += ["", "#### Matched to a known issue", ""]
        lines += table(
            "| Failure | Type | Known issue | Links |",
            matched,
            lambda failure: (
                f"| {failure_name(failure)} | {failure['kind'].capitalize()} "
                f"| {'<br>'.join(link(issue['title'], issue['url']) for issue in failure['known_issues'])} "
                f"| {details(failure)} |"
            ),
        )
    if notes := data_limits(evidence, unmatched, omitted):
        lines += ["", "#### Data limits", ""]
        lines += [f"- {note}" for note in notes]
    lines += log_details(unmatched)
    lines += ["", FOOTER]

    body = "\n".join(lines)
    if len(body) > BODY_LIMIT:
        body = body[:BODY_LIMIT].rsplit("\n", 1)[0] + "\n\n_Truncated to fit GitHub's comment limit; see Build Insights._\n\n" + FOOTER
    return body


if __name__ == "__main__":
    sys.stdout.write(render(json.loads(Path(sys.argv[1]).read_text(encoding="utf-8"))))

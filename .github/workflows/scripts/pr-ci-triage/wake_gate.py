# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

"""Fail the pull_request workflow only for a current Build Insights triage bundle."""

import json
import os
from pathlib import Path
import subprocess

from collect_ci import github, is_failure, is_same_repository, latest_check
from render_comment import MARKER, wake_marker


LABEL = "bi-ci-failure"
WAKE = 42


def current_bundle(pages, sha):
    prefix = f"{MARKER}\n{wake_marker(sha)}\n"
    return next((
        comment["body"] for page in pages for comment in page
        if (comment.get("user") or {}).get("login") == "github-actions[bot]"
        and (comment.get("body") or "").startswith(prefix)
    ), None)


def is_current(pr, sha):
    return pr["state"] == "open" and pr["head"]["sha"] == sha and is_same_repository(pr)


def run(event):
    event_pr = event["pull_request"]
    number, sha = event_pr["number"], event_pr["head"]["sha"]
    action = event["action"]
    if action == "labeled" and event["label"]["name"] != LABEL:
        return 0

    pr = github(f"pulls/{number}")
    if not is_current(pr, sha) or not any(label["name"] == LABEL for label in pr["labels"]):
        return 0

    pages = github(f"issues/{number}/comments?per_page=100", "--paginate", "--slurp")
    bundle = current_bundle(pages, sha)
    latest = github(f"pulls/{number}")
    if not is_current(latest, sha) or not any(label["name"] == LABEL for label in latest["labels"]):
        return 0

    if action != "labeled":
        if bundle is None:
            result = subprocess.run([
                "gh", "api", "--method", "DELETE",
                f"repos/{os.environ['GITHUB_REPOSITORY']}/issues/{number}/labels/{LABEL}",
            ], check=False)
            if result.returncode:
                print("Could not remove the stale Build Insights label.")
        return 0

    if bundle is None or not is_failure(latest_check(sha)):
        return 0

    print(f"Build Insights reported unmatched CI failures for PR #{number} at {sha}.")
    for line in bundle.splitlines()[2:]:
        print(f"  | {line}")
    print('Linux managed test repro (substitute the failing project path):')
    print('  ./eng/build.sh --restore --build --test --build-managed --projects "$PWD/path/to/Failing.Tests.csproj"')
    return WAKE


if __name__ == "__main__":
    event = json.loads(Path(os.environ["GITHUB_EVENT_PATH"]).read_text(encoding="utf-8"))
    raise SystemExit(run(event))

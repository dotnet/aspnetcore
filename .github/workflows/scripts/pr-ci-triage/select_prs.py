# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

"""Select bounded, current same-repository PRs for the Build Insights observer."""

import json
import os
from pathlib import Path

from collect_ci import github, is_build_insights, is_same_repository


POLL_LIMIT = 12


def select(event_name, event):
    if event_name == "workflow_dispatch":
        return [{"number": int(event["inputs"]["pr_number"]), "sha": ""}]

    if event_name == "check_run":
        check = event["check_run"]
        sha = check["head_sha"]
        if not is_build_insights(check, sha) or check["conclusion"] != "failure":
            return []
        pages = github(f"commits/{sha}/pulls?per_page=100", "--paginate", "--slurp")
        return [
            {"number": pr["number"], "sha": sha} for page in pages for pr in page
            if pr["state"] == "open" and pr["head"]["sha"] == sha and is_same_repository(pr)
        ]

    if event_name == "schedule":
        prs = github(f"pulls?state=open&sort=updated&direction=desc&per_page={POLL_LIMIT}")
        return [{"number": pr["number"], "sha": pr["head"]["sha"]} for pr in prs if is_same_repository(pr)]

    raise ValueError(f"Unexpected observer event: {event_name}.")


if __name__ == "__main__":
    event = json.loads(Path(os.environ["GITHUB_EVENT_PATH"]).read_text(encoding="utf-8"))
    candidates = select(os.environ["GITHUB_EVENT_NAME"], event)
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
        print(f"prs={json.dumps(candidates, separators=(',', ':'))}", file=output)
        print(f"has_prs={'true' if candidates else 'false'}", file=output)

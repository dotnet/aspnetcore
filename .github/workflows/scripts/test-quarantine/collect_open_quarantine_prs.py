#!/usr/bin/env python3

import json
import os
from pathlib import Path
import re
import subprocess


OPEN_PULL_REQUESTS = """
query($endCursor: String) {
  repository(owner: "dotnet", name: "aspnetcore") {
    pullRequests(states: OPEN, baseRefName: "main", first: 25, after: $endCursor) {
      pageInfo { hasNextPage endCursor }
      nodes {
        number
        baseRefName
        changedFiles
        files(first: 50) {
          pageInfo { hasNextPage }
          nodes { path changeType }
        }
      }
    }
  }
}
"""

QUARANTINE_ATTRIBUTE = re.compile(r"\bQuarantinedTest(?:Data)?(?:Attribute)?\b")


def candidate_paths(case_receipt, unquarantine_receipt):
    paths = {
        record["source_resolution"]["path"]
        for record in case_receipt["tests"].values()
        if (record["originating_case"] == "case-a" and record["status"] == "eligible")
        or (record["originating_case"] == "case-b" and record.get("case_b_eligible") is True)
    }
    return paths | {target["path"] for target in unquarantine_receipt["targets"]}


def gh_api(*args):
    return json.loads(subprocess.check_output(
        ["gh", "api", "--paginate", "--slurp", *args], encoding="utf-8",
    ))


def has_quarantine_change(file):
    if file["status"] in {"removed", "renamed"}:
        return True
    lines = [
        line for line in (file.get("patch") or "").splitlines()
        if line.startswith(("+", "-")) and not line.startswith(("+++", "---"))
    ]
    return (
        sum(line.startswith("+") for line in lines) != file["additions"]
        or sum(line.startswith("-") for line in lines) != file["deletions"]
        or any(QUARANTINE_ATTRIBUTE.search(line) for line in lines)
    )


def collect_open_quarantine_prs(candidates: set[str], api=gh_api):
    if not candidates:
        return {}
    pages = api("graphql", "-f", f"query={OPEN_PULL_REQUESTS}")
    listings = [page["data"]["repository"]["pullRequests"] for page in pages]
    if not listings or listings[-1]["pageInfo"]["hasNextPage"]:
        raise ValueError("Incomplete open pull request listing")
    conflicts = {}
    for listing in listings:
        for pr in listing["nodes"]:
            number = pr["number"]
            if type(number) is not int or number < 1:
                raise ValueError("Invalid pull request number")
            if pr["baseRefName"] != "main":
                continue
            files = pr["files"]
            if (
                not files["pageInfo"]["hasNextPage"]
                and len(files["nodes"]) == pr["changedFiles"]
                and not any(file["path"] in candidates or file["changeType"] == "RENAMED"
                            for file in files["nodes"])
            ):
                continue
            changed_files = [file for page in api(f"repos/dotnet/aspnetcore/pulls/{number}/files?per_page=100")
                             for file in page]
            if len({file["filename"] for file in changed_files}) != pr["changedFiles"]:
                raise ValueError(f"Incomplete or changed file listing for PR #{number}")
            for file in changed_files:
                direct = candidates & {file["filename"], file.get("previous_filename")}
                if direct and has_quarantine_change(file):
                    for path in direct:
                        conflicts.setdefault(path, set()).add(number)
    return {path: sorted(numbers) for path, numbers in sorted(conflicts.items())}


def main():
    temp = Path(os.environ["RUNNER_TEMP"])
    candidates = candidate_paths(
        json.loads((temp / "test-quarantine-case-a-eligibility.json").read_text(encoding="utf-8")),
        json.loads((temp / "test-quarantine-unquarantine-eligibility.json").read_text(encoding="utf-8")),
    )
    conflicts = collect_open_quarantine_prs(candidates)
    manifest = json.dumps(conflicts, separators=(",", ":"))
    if len(manifest.encode("utf-8")) > 120000:
        raise ValueError("Open quarantine PR manifest exceeds the safe job-output limit")
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
        output.write(f"open_quarantine_prs={manifest}\n")
    print(f"Checked {len(candidates)} candidate files; {len(conflicts)} have open PR conflicts")


if __name__ == "__main__":
    main()

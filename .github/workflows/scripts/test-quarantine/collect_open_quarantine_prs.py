#!/usr/bin/env python3

import json
import os
from pathlib import Path
import re
import subprocess


OPEN_PULL_REQUESTS = """
query($endCursor: String) {
  repository(owner: "dotnet", name: "aspnetcore") {
    pullRequests(states: OPEN, first: 25, after: $endCursor) {
      pageInfo { hasNextPage endCursor }
      nodes {
        number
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
    paths.update(target["path"] for target in unquarantine_receipt["targets"])
    return paths


def gh_api(*args):
    return json.loads(subprocess.check_output(
        ["gh", "api", "--paginate", "--slurp", *args],
        encoding="utf-8",
    ))


def may_change_quarantine(file):
    if file["status"] in {"removed", "renamed"}:
        return True
    patch = file.get("patch")
    if not patch:
        return True
    # A missing or truncated patch cannot establish that the file is clear.
    lines = patch.split("\n")
    return (
        sum(line.startswith("+") for line in lines) != file["additions"]
        or sum(line.startswith("-") for line in lines) != file["deletions"]
        or any(line.startswith(("+", "-")) and QUARANTINE_ATTRIBUTE.search(line)
               for line in lines)
    )


def collect_open_quarantine_prs(paths, api=gh_api):
    if not paths:
        return {}
    conflicts = {}
    pages = api("graphql", "-f", f"query={OPEN_PULL_REQUESTS}")
    if not pages or pages[-1]["data"]["repository"]["pullRequests"]["pageInfo"]["hasNextPage"]:
        raise ValueError("Incomplete open pull request listing")
    for page in pages:
        for pr in page["data"]["repository"]["pullRequests"]["nodes"]:
            number = pr["number"]
            if type(number) is not int or number < 1:
                raise ValueError("Invalid pull request number")
            files = pr["files"]
            # Only fetch patches for potentially relevant PRs. Renames and a
            # partial file list require REST to inspect the remaining/old paths.
            if (
                not files["pageInfo"]["hasNextPage"]
                and len(files["nodes"]) == pr["changedFiles"]
                and not any(file["path"] in paths or file["changeType"] == "RENAMED"
                            for file in files["nodes"])
            ):
                continue
            pages_of_files = api(f"repos/dotnet/aspnetcore/pulls/{number}/files?per_page=100")
            changed_files = [file for page_of_files in pages_of_files for file in page_of_files]
            if len({file["filename"] for file in changed_files}) != pr["changedFiles"]:
                raise ValueError(f"Incomplete or changed file listing for PR #{number}")
            for file in changed_files:
                overlap = paths.intersection((file["filename"], file.get("previous_filename")))
                if overlap and may_change_quarantine(file):
                    for path in overlap:
                        conflicts.setdefault(path, set()).add(number)
    return {path: sorted(numbers) for path, numbers in sorted(conflicts.items())}


def main():
    temp = Path(os.environ["RUNNER_TEMP"])
    paths = candidate_paths(
        json.loads((temp / "test-quarantine-case-a-eligibility.json").read_text(encoding="utf-8")),
        json.loads((temp / "test-quarantine-unquarantine-eligibility.json").read_text(encoding="utf-8")),
    )
    conflicts = collect_open_quarantine_prs(paths)
    manifest = json.dumps(conflicts, separators=(",", ":"))
    if len(manifest.encode("utf-8")) > 120000:
        raise ValueError("Open quarantine PR manifest exceeds the safe job-output limit")
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
        output.write(f"open_quarantine_prs={manifest}\n")
    print(f"Checked {len(paths)} candidate files; {len(conflicts)} have open PR conflicts")


if __name__ == "__main__":
    main()

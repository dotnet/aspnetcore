#!/usr/bin/env python3

import base64
import binascii
import json
import os
from pathlib import Path
import re
import subprocess

from collect_case_a_eligibility import sanitize_csharp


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
CONDITIONAL_DIRECTIVE = re.compile(r"^[+-]\s*#\s*(?:if|elif|else|endif|define|undef)\b")
HUNK = re.compile(r"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@")
CONSTRUCTOR = re.compile(
    r"(?<!@)\bnew\s+(?:global\s*::\s*)?(?:\w+\s*\.\s*)*"
    r"(?P<name>QuarantinedTest(?:Data)?(?:Attribute)?)\s*\("
)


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


def reconstruct_base(patch_lines, head):
    head_lines = head.split("\n")
    base_lines = []
    deleted = set()
    added = set()
    head_index = 0
    old_remaining = new_remaining = 0
    for line in patch_lines:
        if hunk := HUNK.match(line):
            if old_remaining or new_remaining:
                return None
            old_remaining = int(hunk[2] or 1)
            new_remaining = int(hunk[4] or 1)
            old_start = int(hunk[1]) - (old_remaining > 0)
            new_start = int(hunk[3]) - (new_remaining > 0)
            if not head_index <= new_start <= len(head_lines):
                return None
            base_lines.extend(head_lines[head_index:new_start])
            if len(base_lines) != old_start:
                return None
            head_index = new_start
        elif line == r"\ No newline at end of file":
            continue
        elif not line or line[0] not in " +-":
            return None
        else:
            if line[0] in " -":
                if old_remaining <= 0:
                    return None
                base_lines.append(line[1:])
                old_remaining -= 1
                if line[0] == "-":
                    deleted.add(len(base_lines))
            if line[0] in " +":
                if new_remaining <= 0 or head_index >= len(head_lines) or line[1:] != head_lines[head_index]:
                    return None
                head_index += 1
                new_remaining -= 1
                if line[0] == "+":
                    added.add(head_index)
    if old_remaining or new_remaining or not (deleted or added):
        return None
    base_lines.extend(head_lines[head_index:])
    return "\n".join(base_lines), deleted, added


def overlaps_quarantine_attribute(source, changed):
    if not changed or not QUARANTINE_ATTRIBUTE.search(source):
        return False
    clean = sanitize_csharp(source)
    if len(QUARANTINE_ATTRIBUTE.findall(clean)) != len(QUARANTINE_ATTRIBUTE.findall(source)):
        return True
    ignored = {match.start("name") for match in CONSTRUCTOR.finditer(clean)}
    names = {match.start() for match in QUARANTINE_ATTRIBUTE.finditer(clean)} - ignored
    if not names:
        return False
    depth = 0
    start = 0
    has_attribute = False
    spans = []
    offset = 0
    for line_number, line in enumerate(clean.split("\n"), 1):
        for column, character in enumerate(line):
            if character == "[":
                depth += 1
                if depth == 1:
                    start = line_number
                    has_attribute = False
            elif offset + column in names:
                if not depth:
                    return True
                has_attribute = True
            elif character == "]":
                if not depth:
                    return True
                depth -= 1
                if depth == 0 and has_attribute:
                    spans.append((start, line_number))
        offset += len(line) + 1
    return depth != 0 or not spans or any(
        start <= line <= end for start, end in spans for line in changed
    )


def may_change_quarantine(file, api):
    if file["status"] in {"removed", "renamed"}:
        return True
    patch = file.get("patch")
    if not patch:
        return True
    # A missing or truncated patch cannot establish that the file is clear.
    lines = patch.splitlines()
    if (
        sum(line.startswith("+") for line in lines) != file["additions"]
        or sum(line.startswith("-") for line in lines) != file["deletions"]
    ):
        return True

    sha = file.get("sha", "")
    if not re.fullmatch(r"[a-f0-9]{40}", sha):
        return True
    blob, = api(f"repos/dotnet/aspnetcore/git/blobs/{sha}")
    if blob.get("encoding") != "base64" or not isinstance(blob.get("content"), str):
        return True
    try:
        source = base64.b64decode("".join(blob["content"].split()), validate=True).decode("utf-8-sig")
    except (binascii.Error, UnicodeDecodeError):
        return True
    head = source.replace("\r\n", "\n")
    sides = reconstruct_base(lines, head)
    if sides is None:
        return True
    base, deleted, added = sides
    # A conditional can change which declaration owns an attribute as well as
    # whether the attribute is compiled. Defer rather than evaluate symbols here.
    return (
        overlaps_quarantine_attribute(base, deleted)
        or overlaps_quarantine_attribute(head, added)
        or (
            (QUARANTINE_ATTRIBUTE.search(base) is not None or QUARANTINE_ATTRIBUTE.search(head) is not None)
            and any(CONDITIONAL_DIRECTIVE.match(line) for line in lines)
        )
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
                if overlap and may_change_quarantine(file, api):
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

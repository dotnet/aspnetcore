#!/usr/bin/env python3

import base64
import binascii
from functools import cache
import json
import os
from pathlib import Path, PurePosixPath
import re
import subprocess

from collect_case_a_eligibility import (
    compile_glob_matches,
    declaration_ranges,
    full_type_name,
    has_conditional_namespace,
    project_context,
    project_membership,
    sanitize_csharp,
)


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
FILE_NAMESPACE = re.compile(r"(?m)^[ \t]*namespace\s+([A-Za-z_][A-Za-z0-9_.]*)\s*;")
TYPE_PREFIX = re.compile(
    r"\s*(?:(?:public|internal|private|protected|file|abstract|sealed|static|"
    r"partial|new|readonly|ref|unsafe)\s+)*"
)


def add_candidate_scope(scopes, root, target, *, source=None):
    entries = scopes.setdefault(target["path"], set())

    def add(project, owner, scope):
        if project is not None:
            project = Path(project)
            if project.is_absolute():
                project = project.relative_to(root)
            entries.add((project.as_posix(), owner, scope))

    scope = target.get("scope", "method")
    add(target.get("project_root"), target.get("declaring_type") or target.get("type"), scope)
    if source is not None:
        add(source.get("assembly_project_root"), None, scope)
        for location in source.get("type_history_locations", ()):
            add(location["project_root"], location["type"], scope)


def candidate_scopes(root, case_receipt, unquarantine_receipt):
    scopes = {}
    for record in case_receipt["tests"].values():
        if (record["originating_case"] == "case-a" and record["status"] == "eligible") or (
            record["originating_case"] == "case-b" and record.get("case_b_eligible") is True
        ):
            source = record["source_resolution"]
            add_candidate_scope(scopes, root, source, source=source)
    for target in unquarantine_receipt["targets"]:
        add_candidate_scope(scopes, root, target)
    return scopes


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
    unchanged = zip(
        (line for line in range(1, len(base_lines) + 1) if line not in deleted),
        (line for line in range(1, len(head_lines) + 1) if line not in added),
        strict=True,
    )
    return "\n".join(base_lines), deleted, added, list(unchanged)


def changed_quarantine_scopes(clean, changed, conditional_changed):
    if not changed or not QUARANTINE_ATTRIBUTE.search(clean):
        return set()
    ignored = {match.start("name") for match in CONSTRUCTOR.finditer(clean)}
    names = {match.start() for match in QUARANTINE_ATTRIBUTE.finditer(clean)} - ignored
    if not names:
        return set()
    depth = 0
    start = 0
    has_attribute = False
    spans = []
    attribute_lists = list(clean)
    offset = 0
    for line_number, line in enumerate(clean.split("\n"), 1):
        for column, character in enumerate(line):
            if character == "[":
                depth += 1
                if depth == 1:
                    start = offset + column
                    start_line = line_number
                    has_attribute = False
            elif offset + column in names:
                if not depth:
                    return None
                has_attribute = True
            elif character == "]":
                if not depth:
                    return None
                depth -= 1
                if depth == 0:
                    end = offset + column + 1
                    if has_attribute and (
                        conditional_changed or any(start_line <= line <= line_number for line in changed)
                    ):
                        spans.append((start, end))
                    attribute_lists[start:end] = " " * (end - start)
        offset += len(line) + 1
    if depth:
        return None
    if not spans:
        return set()
    if has_conditional_namespace(clean):
        return None
    without_attributes = "".join(attribute_lists)
    # Keep offsets while treating conditional directives between attributes and
    # declarations as trivia; both sides of such edits are considered.
    without_attributes = re.sub(r"(?m)^[ \t]*#[^\n]*", lambda m: " " * len(m[0]), without_attributes)
    ranges = declaration_ranges(clean)
    types = {entry[4]: entry[3] for entry in ranges if entry[2] == "type"}
    namespace = FILE_NAMESPACE.search(clean)
    namespace = namespace[1] if namespace else None
    scopes = set()
    for start, end in spans:
        if re.match(r"\[\s*assembly\s*:", clean[start:end]):
            scopes.add(("assembly", None))
        else:
            position = TYPE_PREFIX.match(without_attributes, end).end()
            if position in types:
                scopes.add(("type", full_type_name(ranges, position, namespace, types[position])))
            elif any(entry[2] == "type" and entry[0] < start < entry[1] for entry in ranges):
                scopes.add(("member", full_type_name(ranges, start, namespace)))
            else:
                return None
    return scopes


def quarantine_changes(file, api):
    removed = file["status"] == "removed"
    moved = file["status"] in {"renamed", "added"}
    patch = file.get("patch")
    if not patch and not (file["status"] == "renamed" and file["additions"] == file["deletions"] == 0):
        return None
    # A missing or truncated patch cannot establish that the file is clear.
    lines = patch.splitlines() if patch else []
    if (
        sum(line.startswith("+") for line in lines) != file["additions"]
        or sum(line.startswith("-") for line in lines) != file["deletions"]
    ):
        return None

    head = ""
    if not removed:
        sha = file.get("sha", "")
        if not re.fullmatch(r"[a-f0-9]{40}", sha):
            return None
        blob, = api(f"repos/dotnet/aspnetcore/git/blobs/{sha}")
        if blob.get("encoding") != "base64" or not isinstance(blob.get("content"), str):
            return None
        try:
            source = base64.b64decode("".join(blob["content"].split()), validate=True).decode("utf-8-sig")
        except (binascii.Error, UnicodeDecodeError):
            return None
        head = source.replace("\r\n", "\n")
    if not lines:
        return changed_quarantine_scopes(sanitize_csharp(head), range(1, head.count("\n") + 2), False)
    sides = reconstruct_base(lines, head)
    if sides is None:
        return None
    base, deleted, added, unchanged = sides
    if not (QUARANTINE_ATTRIBUTE.search(base) or QUARANTINE_ATTRIBUTE.search(head)):
        return set()
    base = sanitize_csharp(base)
    head = sanitize_csharp(head)
    base_lines = base.split("\n")
    head_lines = head.split("\n")
    # Delimiter-only edits can change which tokens are visible on unchanged lines.
    for old_line, new_line in unchanged:
        old_text, new_text = base_lines[old_line - 1], head_lines[new_line - 1]
        if old_text != new_text:
            old_names = {match.start() for match in QUARANTINE_ATTRIBUTE.finditer(old_text)}
            new_names = {match.start() for match in QUARANTINE_ATTRIBUTE.finditer(new_text)}
            if old_names - new_names:
                deleted.add(old_line)
            if new_names - old_names:
                added.add(new_line)
    if moved:
        added = range(1, head.count("\n") + 2)
    if file["status"] == "renamed":
        deleted = range(1, base.count("\n") + 2)
    # A conditional can change which declaration owns an attribute as well as
    # whether the attribute is compiled. Defer rather than evaluate symbols here.
    conditional_changed = any(CONDITIONAL_DIRECTIVE.match(line) for line in lines)
    old_scopes = changed_quarantine_scopes(base, deleted, conditional_changed)
    new_scopes = changed_quarantine_scopes(head, added, conditional_changed)
    return None if old_scopes is None or new_scopes is None else old_scopes | new_scopes


def collect_open_quarantine_prs(candidates, api=gh_api, *, root=None):
    if not candidates:
        return {}
    root = Path.cwd() if root is None else Path(root)
    projects = {}
    for candidate, scopes in candidates.items():
        for project, owner, scope in scopes:
            projects.setdefault(project, set()).add((candidate, owner, scope))
    contexts = {
        project: context | {"project_root": project}
        for project in projects
        if (context := project_context(root, project)) is not None
    }

    @cache
    def relevant_scopes(path):
        if not path or not path.endswith(".cs"):
            return set()
        scopes = set()
        for project, entries in projects.items():
            context = contexts.get(project)
            membership = project_membership(root, project, context, path, allow_conditional=True)
            if membership is True or (membership is None and (
                PurePosixPath(project) in PurePosixPath(path).parents
                or any(compile_glob_matches(root, project, pattern, path)
                       for pattern in (context or {}).get("includes", ()))
            )):
                scopes.update(entries)
        return scopes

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
                and not any(file["path"] in candidates or relevant_scopes(file["path"])
                            or file["changeType"] == "RENAMED"
                            for file in files["nodes"])
            ):
                continue
            pages_of_files = api(f"repos/dotnet/aspnetcore/pulls/{number}/files?per_page=100")
            changed_files = [file for page_of_files in pages_of_files for file in page_of_files]
            if len({file["filename"] for file in changed_files}) != pr["changedFiles"]:
                raise ValueError(f"Incomplete or changed file listing for PR #{number}")
            for file in changed_files:
                path, previous = file["filename"], file.get("previous_filename")
                direct = candidates.keys() & {path, previous}
                related = relevant_scopes(path) | relevant_scopes(previous)
                if not direct and not related:
                    continue
                if direct and file["status"] in {"removed", "renamed"}:
                    for candidate in direct:
                        conflicts.setdefault(candidate, set()).add(number)
                    related = {entry for entry in related if entry[0] not in direct}
                    if not related:
                        continue
                changes = quarantine_changes(file, api)
                if changes or changes is None:
                    affected = direct | {
                        candidate for candidate, owner, scope in related
                        if changes is None or any(
                            changed_scope == "assembly" or scope == "assembly"
                            or (owner == changed_owner and (changed_scope == "type" or scope == "type"))
                            for changed_scope, changed_owner in changes
                        )
                    }
                    for candidate in affected:
                        conflicts.setdefault(candidate, set()).add(number)
    return {path: sorted(numbers) for path, numbers in sorted(conflicts.items())}


def main():
    temp = Path(os.environ["RUNNER_TEMP"])
    root = Path(os.environ["GITHUB_WORKSPACE"])
    candidates = candidate_scopes(
        root,
        json.loads((temp / "test-quarantine-case-a-eligibility.json").read_text(encoding="utf-8")),
        json.loads((temp / "test-quarantine-unquarantine-eligibility.json").read_text(encoding="utf-8")),
    )
    conflicts = collect_open_quarantine_prs(candidates, root=root)
    manifest = json.dumps(conflicts, separators=(",", ":"))
    if len(manifest.encode("utf-8")) > 120000:
        raise ValueError("Open quarantine PR manifest exceeds the safe job-output limit")
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
        output.write(f"open_quarantine_prs={manifest}\n")
    print(f"Checked {len(candidates)} candidate files; {len(conflicts)} have open PR conflicts")


if __name__ == "__main__":
    main()

#!/usr/bin/env python3

# Compute quarantine eligibility before the agent runs. Combine main-branch
# and merged-PR failures, resolve each exact test's source and quarantine
# history, and exclude stale, pre-cutoff-source, or test-changing-PR evidence.
# Require two distinct builds for Case A and one for Case B, and bind an
# eligible Case A test to exact build/run/result evidence. Emit
# repository/commit-bound receipts, including rejection reasons, for agent
# candidate selection and safe-output validation.
# This script does not diagnose failures, choose matchers, or create GitHub objects.

import argparse
import datetime
import hashlib
import json
import os
import pathlib
import re
import subprocess
import time
import urllib.error
import urllib.parse
import urllib.request
import xml.etree.ElementTree as ET


WORK_ITEM_SUFFIX = ".WorkItemExecution"
QUARANTINE = "QuarantinedTest"
QUARANTINE_HISTORY_PATTERN = "QuarantinedTest|^[[:space:]]*#(if|elif|else|endif)"
OPERATING_SYSTEMS = (
    "OperatingSystems.Linux",
    "OperatingSystems.MacOSX",
    "OperatingSystems.Windows",
)
QUARANTINE_ATTRIBUTE_PATTERN = re.compile(
    r"(?:\[|,)\s*(?:assembly\s*:\s*)?"
    r"(?:[A-Za-z_][A-Za-z0-9_]*\.)*"
    r"QuarantinedTest(?:Data)?(?:Attribute)?\s*(?:\(|\])"
)
ASSEMBLY_QUARANTINE_PATTERN = re.compile(
    r"\[\s*assembly\s*:\s*"
    r"(?:[A-Za-z_][A-Za-z0-9_]*\.)*"
    r"QuarantinedTest(?:Attribute)?\s*(?:\(|\])"
)
METHOD_QUARANTINE_PATTERN = re.compile(
    r"^\s*\[\s*(?:[A-Za-z_][A-Za-z0-9_]*\.)*"
    r"QuarantinedTest(?:Attribute)?\s*\(\s*"
    r'"(?P<reason>[^"]*)"\s*'
    r"(?:,\s*(?P<operating_systems>[^,\]]+))?\s*\)\s*\]\s*$"
)
DATA_QUARANTINE_PATTERN = re.compile(
    r"^\s*\[\s*(?:[A-Za-z_][A-Za-z0-9_]*\.)*"
    r"QuarantinedTestData(?:Attribute)?\s*\(\s*"
    r'"(?P<reason>[^"]*)"\s*,\s*'
    r"(?P<operating_systems>[^,]+)\s*,\s*"
    r"(?P<data>.*)\)\s*\]\s*$"
)
INLINE_DATA_PATTERN = re.compile(
    r"^\s*\[\s*(?:[A-Za-z_][A-Za-z0-9_]*\.)*"
    r"InlineData(?:Attribute)?\s*\((?P<data>.*)\)\s*\]\s*$"
)
CONDITIONAL_THEORY_PATTERN = re.compile(
    r"^\s*\[\s*(?:global::)?(?:[A-Za-z_][A-Za-z0-9_]*\.)*"
    r"ConditionalTheory(?:Attribute)?\s*(?:\(.*\))?\s*\]\s*$"
)
TRAIT_PATTERN = re.compile(
    r"^\s*\[\s*(?:global::)?(?:Xunit\.)?"
    r"Trait(?:Attribute)?\s*\(.*\)\s*\]\s*$"
)
NON_DATA_CONDITION_PATTERN = re.compile(
    r"^\s*\[\s*(?:global::)?(?:Microsoft\.AspNetCore\.InternalTesting\.)?"
    r"(?:MsQuicSupported|OSSkipCondition|FrameworkSkipCondition|"
    r"EnvironmentVariableSkipCondition|MinimumOSVersion|MaximumOSVersion|"
    r"DockerOnly|RemoteExecutionSupported|SkipNonHelix|SkipOnHelix|SkipOnCI|SkipOnAlpine)"
    r"(?:Attribute)?\s*(?:\(.*\))?\s*\]\s*$"
)
QUARANTINE_ISSUE_PATTERN = re.compile(
    r"https://github\.com/dotnet/aspnetcore/issues/(?P<issue>\d+)"
)
QUARANTINE_REFERENCE_PATTERN = re.compile(
    r"https://github\.com/dotnet/aspnetcore/issues/"
    r"(?P<reference>\d+|#aw_[A-Za-z0-9_]{3,12})"
)
METHOD_PATTERN = re.compile(
    r"(?m)^[ \t]*(?:public|internal|protected|private)\s+"
    r"(?:(?:static|virtual|override|sealed|async|new|unsafe|partial|extern)\s+)*"
    r"(?:[A-Za-z_][A-Za-z0-9_?.<>\[\],]*\s+)+"
    r"(?P<method>[A-Za-z_][A-Za-z0-9_]*)\s*(?:<[^>{}]*>)?\s*\("
)
SOURCE_C_FAILURE_PATTERN = re.compile(
    r"(?m)^[ \t]*(?P<test>.+?)[ \t]+\[FAIL\][ \t]*$"
)
IDENTITY_HISTORY_CACHE = {}
PROJECT_CONTEXT_CACHE = {}
PROJECT_PATH_CACHE = {}
PROJECT_QUARANTINE_HISTORY_CACHE = {}
PROJECT_LINEAGE_CACHE = {}
FIRST_PARENT_ORDER_CACHE = {}
PROJECT_RENAME_HINTS = {
    (
        "5a70f5312fb57fc3788e5af56a99e7b43761e195",
        "src/Components/test/E2ETest/Microsoft.AspNetCore.Components.E2ETests.csproj",
    ): (
        "src/Components/test/Microsoft.AspNetCore.Components.E2ETest/"
        "Microsoft.AspNetCore.Components.E2ETest.csproj"
    ),
}


def file_lineage(root, relative_path, history_ref):
    history = git_result(
        root, "log", "--first-parent", "--follow", "--name-status",
        "--find-renames",
        "--format=@@COMMIT@@%H", history_ref, "--", relative_path,
    )
    locations = []
    if history.returncode == 0:
        path = relative_path
        commit = None
        for line in history.stdout.splitlines():
            if line.startswith("@@COMMIT@@"):
                commit = line.removeprefix("@@COMMIT@@")
                continue
            fields = line.split("\t")
            if commit is None or len(fields) < 2 or fields[-1] != path:
                continue
            locations.append((commit, path))
            status = fields[0][0]
            # A copy starts a new identity; only renames preserve its lineage.
            if status in ("A", "C"):
                predecessor = PROJECT_RENAME_HINTS.get((commit, path))
                if predecessor:
                    parent = git_result(root, "rev-parse", f"{commit}^")
                    if parent.returncode != 0:
                        return []
                    parent = parent.stdout.strip()
                    if (
                        git_result(root, "cat-file", "-e", f"{parent}:{predecessor}").returncode
                        or git_result(root, "cat-file", "-e", f"{commit}:{predecessor}").returncode == 0
                        or git_result(root, "cat-file", "-e", f"{parent}:{path}").returncode == 0
                    ):
                        return []
                    previous = file_lineage(root, predecessor, parent)
                    if not previous:
                        return []
                    locations.extend(previous)
                break
            if status == "R":
                path = fields[1]
            commit = None
    return locations


def project_lineage(root, project_root, history_ref="HEAD"):
    history_ref = git(root, "rev-parse", history_ref)
    key = (str(root), project_root, history_ref)
    if key in PROJECT_LINEAGE_CACHE:
        return PROJECT_LINEAGE_CACHE[key]
    files = list(pathlib.Path(root, project_root).glob("*.csproj"))
    locations = (
        file_lineage(root, str(files[0].relative_to(root)), history_ref)
        if len(files) == 1 else []
    )
    result = {
        "locations": locations,
        "order": first_parent_order(root, history_ref),
    } if locations else None
    PROJECT_LINEAGE_CACHE[key] = result
    return result


def project_context(root, project_root, commit=None):
    root = pathlib.Path(root)
    if commit is not None and not re.fullmatch(r"[0-9a-f]{40}", commit):
        resolved = git_result(root, "rev-parse", "--verify", commit)
        if resolved.returncode != 0:
            return None
        commit = resolved.stdout.strip()
    key = (str(root), project_root, commit)
    if commit is not None and key in PROJECT_CONTEXT_CACHE:
        return PROJECT_CONTEXT_CACHE[key]
    if commit is None:
        files = [str(path.relative_to(root)) for path in (root / project_root).glob("*.csproj")]
    else:
        lineage = project_lineage(root, project_root)
        position = lineage["order"].get(commit) if lineage else None
        files = next((
            [path] for sha, path in lineage["locations"]
            if position is not None and lineage["order"][sha] >= position
        ), []) if lineage else []
    if len(files) != 1:
        return None
    try:
        text = (
            (root / files[0]).read_text(encoding="utf-8-sig")
            if commit is None else git(root, "show", f"{commit}:{files[0]}")
        )
        document = ET.fromstring(text)
    except (OSError, ET.ParseError, subprocess.CalledProcessError):
        return None
    constants = set()
    includes = []
    compile_items = []
    supported = True
    for group in document:
        for item in group:
            tag = item.tag.rsplit("}", 1)[-1]
            if tag == "DefineConstants":
                value = (item.text or "").replace("$(DefineConstants)", ";".join(sorted(constants)))
                if group.get("Condition") or item.get("Condition") or "$(" in value:
                    supported = False
                constants = set(re.findall(r"\b[A-Za-z_][A-Za-z0-9_]*\b", value))
            elif tag == "Compile":
                values = [item.get(name, "") for name in ("Include", "Exclude", "Remove")]
                conditional = bool(group.get("Condition") or item.get("Condition"))
                compile_items.append({
                    name: [pattern for pattern in value.replace("\\", "/").split(";") if pattern]
                    for name, value in zip(("include", "exclude", "remove"), values)
                } | {
                    "conditional": conditional,
                    "conditions": [
                        condition for condition in (group.get("Condition"), item.get("Condition"))
                        if condition
                    ],
                })
                # Conditional literal paths still need history scans, not exact ownership.
                if "$(" not in values[0] and "@(" not in values[0]:
                    includes.extend(values[0].replace("\\", "/").split(";"))
    result = {
        "constants": constants,
        "supported": supported,
        "includes": [value for value in includes if value],
        "compile_items": compile_items,
        "project_root": str(pathlib.PurePosixPath(files[0]).parent),
    }
    if commit is not None:
        PROJECT_CONTEXT_CACHE[key] = result
    return result


def compile_glob_matches(root, project_root, pattern, relative_path):
    absolute = os.path.normpath(os.path.join(str(root), project_root, pattern))
    path = os.path.normpath(os.path.join(str(root), relative_path))
    expression = re.escape(absolute).replace(r"\*\*/", "(?:.*/)?")
    expression = expression.replace(r"\*", "[^/]*").replace(r"\?", "[^/]")
    return re.fullmatch(expression, path) is not None


def project_membership(
    root, project_root, context, relative_path, *, allow_conditional=False, properties=None,
):
    if context is None:
        return None
    project_root = context["project_root"]
    local = pathlib.PurePosixPath(project_root) in pathlib.PurePosixPath(relative_path).parents
    conditions = [
        condition for item in context["compile_items"] for condition in item["conditions"]
    ]
    comparisons = [
        re.fullmatch(r"\s*'\$\((\w+)\)'\s*(==|!=)\s*'([^'$()]*)'\s*", condition)
        for condition in conditions
    ]
    if allow_conditional and local and properties is None and comparisons and all(comparisons):
        names = {match[1].casefold() for match in comparisons}
        if len(names) == 1:
            name = names.pop()
            values = {match[3].casefold() for match in comparisons}
            other = "__other__"
            while other in values:
                other += "_"
            memberships = [
                project_membership(
                    root, project_root, context, relative_path, properties={name: value},
                )
                for value in [*values, other]
            ]
            if True in memberships:
                return True
            return None if None in memberships else False

    def matches(patterns):
        unknown = False
        for pattern in patterns:
            if "$(" in pattern or "@(" in pattern:
                unknown = True
            elif compile_glob_matches(root, project_root, pattern, relative_path):
                return True
        return None if unknown else False

    membership = local
    for item in context["compile_items"]:
        conditional = item["conditional"]
        if properties is not None:
            selected = []
            for condition in item["conditions"]:
                match = re.fullmatch(
                    r"\s*'\$\((\w+)\)'\s*(==|!=)\s*'([^'$()]*)'\s*", condition,
                )
                if match is None or match[1].casefold() not in properties:
                    selected.append(None)
                else:
                    equal = properties[match[1].casefold()] == match[3].casefold()
                    selected.append(equal if match[2] == "==" else not equal)
            if False in selected:
                continue
            conditional = None in selected
        included = matches(item["include"])
        excluded = matches(item["exclude"])
        if included is not False and excluded is not True:
            if included is True and excluded is False and not conditional:
                membership = True
            elif membership is False:
                membership = None
        removed = matches(item["remove"])
        if removed is True and not conditional:
            membership = False
        elif removed is not False and membership is not False:
            membership = None
    return membership


def project_includes(root, project_root, context, relative_path, *, allow_conditional=False):
    return project_membership(
        root, project_root, context, relative_path, allow_conditional=allow_conditional,
    ) is True


def conditional_source(text, constants):
    """Mask inactive C# branches without moving source lines or offsets."""
    clean = sanitize_csharp(text)
    stack = []
    active = True
    output = []

    def evaluate(expression):
        tokens = re.findall(r"&&|\|\||==|!=|[!()]|[A-Za-z_][A-Za-z0-9_]*", expression)
        if "".join(tokens) != re.sub(r"\s+", "", expression):
            raise ValueError("unsupported preprocessor expression")
        position = 0

        def atom():
            nonlocal position
            token = tokens[position]
            position += 1
            if token == "!":
                return not atom()
            if token == "(":
                value = disjunction()
                if tokens[position] != ")":
                    raise ValueError("unbalanced preprocessor expression")
                position += 1
                return value
            if not re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", token):
                raise ValueError("invalid preprocessor token")
            return token == "true" or (token != "false" and token in constants)

        def equality():
            nonlocal position
            value = atom()
            while position < len(tokens) and tokens[position] in ("==", "!="):
                operator = tokens[position]
                position += 1
                other = atom()
                value = (value == other) if operator == "==" else (value != other)
            return value

        def conjunction():
            nonlocal position
            value = equality()
            while position < len(tokens) and tokens[position] == "&&":
                position += 1
                other = equality()
                value = value and other
            return value

        def disjunction():
            nonlocal position
            value = conjunction()
            while position < len(tokens) and tokens[position] == "||":
                position += 1
                other = conjunction()
                value = value or other
            return value

        value = disjunction()
        if position != len(tokens):
            raise ValueError("trailing preprocessor tokens")
        return value

    try:
        for line, clean_line in zip(text.splitlines(keepends=True), clean.splitlines(keepends=True)):
            directive = re.match(r"^\s*#\s*(if|elif|else|endif|define|undef)\b(.*)", clean_line)
            if directive:
                kind, expression = directive.groups()
                if kind == "if":
                    selected = evaluate(expression.strip())
                    stack.append([active, selected])
                    active = active and selected
                elif kind == "elif":
                    parent, selected = stack[-1]
                    branch = evaluate(expression.strip())
                    active = parent and not selected and branch
                    stack[-1][1] = selected or branch
                elif kind == "else":
                    parent, selected = stack[-1]
                    active = parent and not selected
                    stack[-1][1] = True
                elif kind == "endif":
                    active = stack.pop()[0]
                else:
                    return None
            output.append(line if active and not directive else re.sub(r"[^\r\n]", " ", line))
    except (ValueError, IndexError):
        return None
    return "".join(output) if not stack else None


def has_conditional_namespace(text):
    clean = sanitize_csharp(text)
    return (
        re.search(r"(?m)^\s*#\s*if\b", clean) is not None
        and len(re.findall(r"\bnamespace\s+[A-Za-z_][A-Za-z0-9_.]*\s*[;{]", clean)) > 1
    )


def source_views(root, relative_path, text, projects):
    assembly_source = ASSEMBLY_QUARANTINE_PATTERN.search(sanitize_csharp(text)) is not None
    needs_context = has_conditional_namespace(text) or assembly_source
    configuration_independent = not assembly_source and not re.search(
        r"(?m)^\s*#\s*(?:if|elif|else|endif)\b", sanitize_csharp(text),
    )
    if not needs_context and not has_quarantine_attribute(text):
        return [(find_project_root(root, relative_path), text)]
    views = []
    for project_root, context in projects.items():
        membership = project_membership(
            root, project_root, context, relative_path, allow_conditional=configuration_independent,
        )
        if membership is not True:
            if membership is None:
                if pathlib.PurePosixPath(project_root) in pathlib.PurePosixPath(relative_path).parents or (
                    context and any(
                        compile_glob_matches(root, project_root, pattern, relative_path)
                        for pattern in context["includes"]
                    )
                ):
                    views.append((pathlib.Path(root, project_root), None))
            continue
        processed = text
        if needs_context:
            processed = conditional_source(text, context["constants"]) if context["supported"] else None
        if processed is not None:
            views.append((pathlib.Path(root, project_root), processed))
        else:
            views.append((pathlib.Path(root, project_root), None))
    return views


def project_paths(root, project_root, commit):
    context = project_context(root, project_root, commit)
    project_root = context["project_root"] if context else project_root
    paths = {project_root}
    if context is not None:
        for pattern in context["includes"]:
            prefix = re.split(r"[*?]", pattern, maxsplit=1)[0]
            if not prefix.endswith("/"):
                prefix = str(pathlib.PurePosixPath(prefix).parent)
            path = os.path.normpath(os.path.join(project_root, prefix))
            if path != ".." and not path.startswith("../") and not os.path.isabs(path):
                paths.add(path)
    return sorted(paths)


def project_history_paths(root, project_root, history_ref):
    resolved = git_result(root, "rev-parse", "--verify", history_ref)
    if resolved.returncode != 0:
        return [project_root]
    history_ref = resolved.stdout.strip()
    key = (str(root), project_root, history_ref)
    if key in PROJECT_PATH_CACHE:
        return PROJECT_PATH_CACHE[key]
    paths = set(project_paths(root, project_root, history_ref))
    lineage = project_lineage(root, project_root, history_ref)
    if lineage:
        for commit, _ in lineage["locations"]:
            paths.update(project_paths(root, project_root, commit))
    PROJECT_PATH_CACHE[key] = sorted(paths)
    return PROJECT_PATH_CACHE[key]


def project_quarantine_history(root, project_root, history_ref):
    resolved = git_result(root, "rev-parse", "--verify", history_ref)
    if resolved.returncode != 0:
        return resolved
    history_ref = resolved.stdout.strip()
    key = (str(root), project_root, history_ref)
    if key in PROJECT_QUARANTINE_HISTORY_CACHE:
        return PROJECT_QUARANTINE_HISTORY_CACHE[key]
    source = git_result(
        root, "log", "--first-parent", "--format=%H%x09%P%x09%cI",
        "-G", QUARANTINE_HISTORY_PATTERN, history_ref, "--",
        *project_history_paths(root, project_root, history_ref),
    )
    lineage = project_lineage(root, project_root, history_ref)
    project_files = sorted({path for _, path in lineage["locations"]}) if lineage else [
        f":(glob){project_root}/*.csproj",
    ]
    project = git_result(
        root, "log", "--first-parent", "--format=%H%x09%P%x09%cI",
        history_ref, "--", *project_files,
    )
    if source.returncode != 0 or project.returncode != 0:
        return source if source.returncode != 0 else project
    lines = {line.split("\t")[0]: line for line in
             source.stdout.splitlines() + project.stdout.splitlines()}
    if project.stdout:
        order = first_parent_order(root, history_ref)
        source.stdout = "\n".join(lines[sha] for sha in sorted(lines, key=order.__getitem__))
    PROJECT_QUARANTINE_HISTORY_CACHE[key] = source
    return source


def contextual_source(root, relative_path, text, project_root, commit=None):
    if not has_conditional_namespace(text) and not ASSEMBLY_QUARANTINE_PATTERN.search(sanitize_csharp(text)):
        return text
    context = project_context(root, project_root, commit)
    if not context or not context["supported"] or not project_includes(
        root, project_root, context, relative_path,
    ):
        return None
    return conditional_source(text, context["constants"])


def identity_project(root, relative_path, type_name):
    projects = {
        str(path.parent.relative_to(root)): project_context(
            root, str(path.parent.relative_to(root)),
        )
        for path in pathlib.Path(root, "src").rglob("*.csproj")
    }
    text = pathlib.Path(root, relative_path).read_text(encoding="utf-8")
    matches = set()
    for project_root, view in source_views(root, relative_path, text, projects):
        if view is None:
            continue
        clean = sanitize_csharp(view)
        namespace = re.search(r"\bnamespace\s+([A-Za-z_][A-Za-z0-9_.]*)\s*;", clean)
        file_namespace = namespace.group(1) if namespace else None
        ranges = declaration_ranges(clean)
        if any(
            full_type_name(ranges, entry[4], file_namespace, declared_type=entry[3]) == type_name
            for entry in ranges if entry[2] == "type"
        ):
            matches.add(str(project_root.relative_to(root)))
    return next(iter(matches)) if len(matches) == 1 else None


def has_quarantine_attribute(text):
    return QUARANTINE_ATTRIBUTE_PATTERN.search(sanitize_csharp(text)) is not None


def split_arguments(value):
    arguments = []
    start = 0
    depth = 0
    quote = None
    escaped = False
    for index, character in enumerate(value):
        if quote is not None:
            if escaped:
                escaped = False
            elif character == "\\":
                escaped = True
            elif character == quote:
                quote = None
            continue
        if character in ('"', "'"):
            quote = character
        elif character in "([{":
            depth += 1
        elif character in ")]}":
            depth -= 1
        elif character == "," and depth == 0:
            arguments.append(value[start:index].strip())
            start = index + 1
    arguments.append(value[start:].strip())
    return arguments


def normalize_data_value(value):
    value = value.strip()
    label = re.match(r"^[A-Za-z_][A-Za-z0-9_]*\s*:\s*(.*)$", value)
    if label:
        value = label.group(1).strip()
    while True:
        cast = re.match(
            r"^\(\s*[A-Za-z_][A-Za-z0-9_.<>\[\]?]*\s*\)\s*(.*)$",
            value,
        )
        if not cast:
            break
        value = cast.group(1).strip()
    if value.startswith('"') and value.endswith('"'):
        return value
    if value in ("true", "false"):
        return value.title()
    integer = re.fullmatch(
        r"([+-]?(?:0[xX][0-9a-fA-F_]+|0[bB][01_]+|[0-9][0-9_]*))"
        r"(?:[uU][lL]?|[lL][uU]?)?",
        re.sub(r"\s+", "", value),
    )
    if integer:
        digits = integer.group(1).replace("_", "")
        unsigned = digits.lstrip("+-").lower()
        base = 16 if unsigned.startswith("0x") else 2 if unsigned.startswith("0b") else 10
        return str(int(digits, base))
    if re.fullmatch(r"[A-Za-z_][A-Za-z0-9_.]*", value):
        return value.rsplit(".", 1)[-1]
    return re.sub(r"\s+", "", value)


def data_values(value):
    return tuple(normalize_data_value(item) for item in split_arguments(value))


def operating_system_values(value):
    if value is None:
        return OPERATING_SYSTEMS
    values = tuple(
        item.strip()
        for item in value.split("|")
    )
    if (
        len(values) != len(set(values))
        or any(item not in OPERATING_SYSTEMS for item in values)
    ):
        return None
    return tuple(
        item for item in OPERATING_SYSTEMS
        if item in values
    )


def operating_system_from_queue(value):
    if not isinstance(value, str):
        return None
    platform = value.strip().split(".", 1)[0].lower()
    if platform in {
        "linux",
        "ubuntu",
        "debian",
        "alpine",
        "centos",
        "rhel",
        "azurelinux",
        "almalinux",
        "fedora",
    }:
        return "OperatingSystems.Linux"
    if platform in {"mac", "macos", "osx"}:
        return "OperatingSystems.MacOSX"
    if platform in {
        "win",
        "win7",
        "win10",
        "win11",
        "windows",
    }:
        return "OperatingSystems.Windows"
    return None


def square_bracket_delta(value):
    depth = 0
    quote = None
    escaped = False
    for character in value:
        if quote is not None:
            if escaped:
                escaped = False
            elif character == "\\":
                escaped = True
            elif character == quote:
                quote = None
            continue
        if character in ('"', "'"):
            quote = character
        elif character == "[":
            depth += 1
        elif character == "]":
            depth -= 1
    return depth


def logical_attributes(attributes, *, include_locations=False):
    result = []
    start = None
    depth = 0
    for index, character in enumerate(sanitize_csharp(attributes)):
        if character == "[":
            if depth == 0:
                start = index + 1
            depth += 1
        elif character == "]" and depth:
            depth -= 1
            if depth == 0:
                inner = " ".join(attributes[start:index].splitlines()).strip()
                result.extend(
                    (f"[{item}]", attributes.count("\n", 0, start - 1))
                    if include_locations else f"[{item}]"
                    for item in split_arguments(inner)
                    if item
                )
    return result


def quarantine_attributes(attributes, attribute_locations=None):
    result = {
        "method": [],
        "data": [],
        "inline": [],
    }
    for attribute in logical_attributes(attributes):
        method = METHOD_QUARANTINE_PATTERN.fullmatch(attribute)
        if method:
            result["method"].append({
                "attribute": attribute,
                "reason": method.group("reason"),
                "operating_systems": method.group("operating_systems"),
                "operating_system_values": operating_system_values(
                    method.group("operating_systems")
                ),
            })
            continue
        data = DATA_QUARANTINE_PATTERN.fullmatch(attribute)
        if data:
            raw_data = data.group("data").strip()
            result["data"].append({
                "attribute": attribute,
                "reason": data.group("reason"),
                "operating_systems": data.group("operating_systems").strip(),
                "operating_system_values": operating_system_values(
                    data.group("operating_systems")
                ),
                "data": raw_data,
                "values": data_values(raw_data),
            })
            continue
        inline = INLINE_DATA_PATTERN.fullmatch(attribute)
        if inline:
            raw_data = inline.group("data").strip()
            result["inline"].append({
                "attribute": attribute,
                "data": raw_data,
                "values": data_values(raw_data),
            })
    if attribute_locations is not None:
        for kind in ("method", "data"):
            for attribute in result[kind]:
                attribute["attribute_lines"] = attribute_locations[attribute["attribute"]]
    return result


def split_test_name(test_name):
    opening = test_name.find("(")
    if opening < 0:
        return test_name, None
    if not test_name.endswith(")"):
        return test_name[:opening], None
    return test_name[:opening], tuple(
        normalize_data_value(item)
        for item in split_arguments(test_name[opening + 1:-1])
    )


def parse_utc(value):
    if not value:
        return None
    return datetime.datetime.fromisoformat(value.replace("Z", "+00:00"))


def git(root, *args):
    return subprocess.check_output(
        ["git", "-C", str(root), *args],
        text=True,
        stderr=subprocess.DEVNULL,
    ).strip()


def git_result(root, *args):
    return subprocess.run(
        ["git", "-C", str(root), *args],
        check=False,
        capture_output=True,
        text=True,
    )


def sanitize_csharp(text):
    output = list(text)
    state = "code"
    raw_delimiter_length = 0
    index = 0
    while index < len(text):
        character = text[index]
        following = text[index + 1] if index + 1 < len(text) else ""
        if state == "code":
            if character == "/" and following == "/":
                output[index] = output[index + 1] = " "
                state = "line-comment"
                index += 2
                continue
            if character == "/" and following == "*":
                output[index] = output[index + 1] = " "
                state = "block-comment"
                index += 2
                continue
            if character == '"':
                output[index] = " "
                if text[index - 1:index] == "@" or text[index - 2:index] == "@$":
                    state = "verbatim-string"
                elif text.startswith('"""', index):
                    end = index
                    while end < len(text) and text[end] == '"':
                        output[end] = " "
                        end += 1
                    raw_delimiter_length = end - index
                    state = "raw-string"
                    index = end
                    continue
                else:
                    state = "string"
            elif character == "'":
                output[index] = " "
                state = "character"
        elif state == "line-comment":
            if character == "\n":
                state = "code"
            else:
                output[index] = " "
        elif state == "block-comment":
            if character == "*" and following == "/":
                output[index] = output[index + 1] = " "
                state = "code"
                index += 2
                continue
            if character != "\n":
                output[index] = " "
        elif state == "raw-string":
            if text.startswith('"' * raw_delimiter_length, index):
                output[index:index + raw_delimiter_length] = " " * raw_delimiter_length
                index += raw_delimiter_length
                state = "code"
                continue
            if character != "\n":
                output[index] = " "
        elif state == "verbatim-string":
            if character == '"' and following == '"':
                output[index] = output[index + 1] = " "
                index += 2
                continue
            if character == '"':
                output[index] = " "
                state = "code"
            elif character != "\n":
                output[index] = " "
        elif state in ("string", "character"):
            delimiter = '"' if state == "string" else "'"
            if character == "\\":
                output[index] = " "
                if index + 1 < len(text) and following != "\n":
                    output[index + 1] = " "
                    index += 2
                    continue
            elif character == delimiter:
                output[index] = " "
                state = "code"
            elif character != "\n":
                output[index] = " "
        index += 1
    return "".join(output)


def matching_brace(text, opening):
    depth = 0
    for index in range(opening, len(text)):
        if text[index] == "{":
            depth += 1
        elif text[index] == "}":
            depth -= 1
            if depth == 0:
                return index
    return None


def declaration_ranges(clean):
    ranges = []
    pattern = re.compile(
        r"\b(?:(namespace)\s+([A-Za-z_][A-Za-z0-9_.]*)|"
        r"(?:class|struct|record(?:\s+(?:class|struct))?)\s+([A-Za-z_][A-Za-z0-9_]*))"
        r"[^;{]*\{"
    )
    for match in pattern.finditer(clean):
        opening = clean.find("{", match.start(), match.end())
        closing = matching_brace(clean, opening)
        if closing is None:
            continue
        kind = "namespace" if match.group(1) else "type"
        name = match.group(2) or match.group(3)
        base_type = None
        if kind == "type":
            header = clean[match.start():opening]
            base_match = re.search(
                r":\s*([A-Za-z_][A-Za-z0-9_.]*)",
                re.sub(r"<[^<>]*>", "", header),
            )
            if base_match:
                base_type = base_match.group(1)
        ranges.append((opening, closing, kind, name, match.start(), base_type))
    return ranges


def attribute_block(lines, declaration_line, *, include_locations=False):
    collected = []
    collected_lines = []
    bracket_depth = 0
    index = declaration_line - 1
    while index >= 0:
        stripped = sanitize_csharp(lines[index]).strip()
        if not stripped or stripped.startswith("//"):
            if collected:
                collected.append(lines[index])
                collected_lines.append(index + 1)
            index -= 1
            continue
        bracket_depth += stripped.count("]") - stripped.count("[")
        if stripped.startswith("[") or bracket_depth > 0:
            collected.append(lines[index])
            collected_lines.append(index + 1)
            index -= 1
            continue
        break
    if include_locations:
        attributes = "\n".join(reversed(collected))
        physical_lines = list(reversed(collected_lines))
        locations = {}
        for attribute, line in logical_attributes(attributes, include_locations=True):
            locations.setdefault(attribute, []).append(physical_lines[line])
        return attributes, locations
    return "\n".join(reversed(collected))


def normalize_type_name(value):
    return re.sub(r"`\d+", "", value.replace("+", "."))


def full_type_name(ranges, position, file_namespace, declared_type=None):
    containing = [
        entry for entry in ranges
        if entry[0] < position < entry[1]
    ]
    namespaces = [entry[3] for entry in containing if entry[2] == "namespace"]
    types = [entry for entry in containing if entry[2] == "type"]
    types.sort(key=lambda entry: entry[0])
    parts = []
    if file_namespace:
        parts.append(file_namespace)
    parts.extend(namespaces)
    parts.extend(entry[3] for entry in types)
    if declared_type:
        parts.append(declared_type)
    return normalize_type_name(".".join(parts))


def find_project_root(root, relative_path):
    file_path = pathlib.Path(root, relative_path)
    for parent in [file_path.parent, *file_path.parents]:
        if parent == pathlib.Path(root).parent:
            break
        if any(parent.glob("*.csproj")):
            return parent
    return file_path.parent


def source_files(root):
    root = pathlib.Path(root)
    projects = {
        str(path.parent.relative_to(root)): project_context(
            root, str(path.parent.relative_to(root)),
        )
        for path in (root / "src").rglob("*.csproj")
    }
    for file_path in (root / "src").rglob("*.cs"):
        relative_path = str(file_path.relative_to(root)).replace(os.sep, "/")
        text = file_path.read_text(encoding="utf-8", errors="replace")
        for project_root, view in source_views(root, relative_path, text, projects):
            yield relative_path, project_root, view


def build_source_index(root):
    root = pathlib.Path(root)
    files = []
    type_quarantines = {}
    assembly_quarantines = {}
    assembly_quarantine_ambiguities = {}
    assembly_targets = []
    method_index = {}
    type_index = {}
    unresolved_sources = {}

    for relative_path, project_root, text in source_files(root):
        if text is None:
            unresolved_sources.setdefault(relative_path, set()).add(str(project_root))
            raw = (root / relative_path).read_text(encoding="utf-8", errors="replace")
            if ASSEMBLY_QUARANTINE_PATTERN.search(sanitize_csharp(raw)):
                assembly_quarantine_ambiguities[str(project_root)] = True
            continue
        clean = sanitize_csharp(text)
        lines = text.splitlines()
        file_namespace = None
        namespace_match = re.search(
            r"(?m)^[ \t]*namespace\s+([A-Za-z_][A-Za-z0-9_.]*)\s*;",
            clean,
        )
        if namespace_match:
            file_namespace = namespace_match.group(1)
        ranges = declaration_ranges(clean)
        files.append((
            relative_path,
            str(project_root),
            clean,
            lines,
            file_namespace,
            ranges,
        ))
        if ASSEMBLY_QUARANTINE_PATTERN.search(clean):
            project_files = list(project_root.glob("*.csproj"))
            if len(project_files) == 1:
                assembly_quarantines[str(project_root)] = True
            else:
                assembly_quarantine_ambiguities[str(project_root)] = True
            for line_number, line in enumerate(lines, 1):
                if not ASSEMBLY_QUARANTINE_PATTERN.search(
                    sanitize_csharp(line)
                ):
                    continue
                issue = QUARANTINE_ISSUE_PATTERN.search(line)
                assembly_targets.append({
                    "scope": "assembly",
                    "path": relative_path,
                    "project_root": str(project_root),
                    "issue": int(issue.group("issue")) if issue else None,
                    "quarantine_attribute": line,
                    "attribute_lines": [line_number],
                })

        for entry in ranges:
            if entry[2] != "type":
                continue
            position = entry[4]
            type_name = full_type_name(
                ranges,
                position,
                file_namespace,
                declared_type=entry[3],
            )
            declaration_line = clean.count("\n", 0, position)
            attributes, attribute_locations = attribute_block(lines, declaration_line, include_locations=True)
            prefix_start = max(
                clean.rfind(delimiter, 0, position) for delimiter in (";", "{", "}", "]")
            ) + 1
            quarantined = has_quarantine_attribute(attributes)
            if quarantined:
                type_quarantines[(str(project_root), type_name)] = True
            type_index.setdefault(type_name, []).append({
                "type": type_name,
                "base": entry[5],
                "is_abstract": re.search(r"\babstract\b", clean[prefix_start:position]) is not None,
                "path": relative_path,
                "attribute_lines": sorted({
                    line for attribute, locations in attribute_locations.items()
                    if has_quarantine_attribute(attribute) for line in locations
                }),
                "project_root": str(project_root),
                "quarantined": quarantined,
                "quarantine_attribute": attributes if quarantined else "",
                "assembly_quarantined": assembly_quarantines.get(str(project_root), False),
                "assembly_quarantine_ambiguous": assembly_quarantine_ambiguities.get(
                    str(project_root),
                    False,
                ),
            })

    for declarations in type_index.values():
        for declaration in declarations:
            declaration["assembly_quarantined"] = assembly_quarantines.get(
                declaration["project_root"],
                False,
            )
            declaration["assembly_quarantine_ambiguous"] = (
                assembly_quarantine_ambiguities.get(
                    declaration["project_root"],
                    False,
                )
            )

    for relative_path, project_root, clean, lines, file_namespace, ranges in files:
        for method_match in METHOD_PATTERN.finditer(clean):
            position = method_match.start()
            type_name = full_type_name(ranges, position, file_namespace)
            method = method_match.group("method")
            method_line = clean.count("\n", 0, position)
            attributes, attribute_locations = attribute_block(lines, method_line, include_locations=True)
            parsed_attributes = quarantine_attributes(attributes, attribute_locations)
            method_index.setdefault(method, []).append({
                "path": relative_path,
                "type": type_name,
                "method": method,
                "method_line": method_line + 1,
                "attribute_lines": sorted({
                    line for attribute in parsed_attributes["method"]
                    for line in attribute["attribute_lines"]
                }),
                "is_test": any(
                    re.search(
                        r"\[\s*(?:global::)?(?:\w+\.)*\w*(?:Fact|Theory)(?:Attribute)?\b",
                        sanitize_csharp(attribute),
                    ) is not None
                    for attribute in logical_attributes(attributes)
                ),
                "project_root": project_root,
                "method_quarantined": bool(parsed_attributes["method"]),
                "method_operating_systems": (
                    parsed_attributes["method"][0][
                        "operating_system_values"
                    ]
                    if len(parsed_attributes["method"]) == 1
                    else None
                ),
                "quarantine_attribute": (
                    "\n".join(
                        item["attribute"]
                        for item in parsed_attributes["method"]
                    )
                ),
                "data_quarantines": parsed_attributes["data"],
                "inline_data": parsed_attributes["inline"],
                "has_row_data": re.search(
                    r"\b(?:InlineData|QuarantinedTestData)(?:Attribute)?\s*\(",
                    sanitize_csharp(attributes),
                ) is not None,
                "conditional_theory": any(
                    CONDITIONAL_THEORY_PATTERN.fullmatch(attribute)
                    for attribute in logical_attributes(attributes)
                ),
                "has_unproven_data_provider": any(
                    not any(pattern.fullmatch(attribute) for pattern in (
                        CONDITIONAL_THEORY_PATTERN,
                        INLINE_DATA_PATTERN,
                        DATA_QUARANTINE_PATTERN,
                        METHOD_QUARANTINE_PATTERN,
                        TRAIT_PATTERN,
                        NON_DATA_CONDITION_PATTERN,
                    ))
                    for attribute in logical_attributes(attributes)
                ),
                "type_quarantined": type_quarantines.get(
                    (project_root, type_name),
                    False,
                ),
                "assembly_quarantined": assembly_quarantines.get(project_root, False),
                "assembly_quarantine_ambiguous": assembly_quarantine_ambiguities.get(
                    project_root,
                    False,
                ),
            })
    return {
        "methods": method_index,
        "types": type_index,
        "assemblies": assembly_targets,
        "unresolved_sources": unresolved_sources,
    }


def logical_type(source_index, type_name, project_root=None):
    declarations = source_index["types"].get(type_name, [])
    if project_root is not None:
        declarations = [
            entry for entry in declarations
            if entry["project_root"] == project_root
        ]
    if not declarations:
        return {"status": "missing"}

    projects = {entry["project_root"] for entry in declarations}
    if len(projects) != 1:
        return {"status": "ambiguous"}
    project_root = next(iter(projects))
    bases = {
        normalize_type_name(entry["base"])
        for entry in declarations
        if entry.get("base")
    }
    if len(bases) > 1:
        return {"status": "ambiguous"}

    base = next(iter(bases), None)
    base_declaration = None
    if base:
        base_declaration = min(
            (
                entry for entry in declarations
                if entry.get("base")
                and normalize_type_name(entry["base"]) == base
            ),
            key=lambda entry: entry["path"],
        )
    return {
        "status": "exact",
        "type": type_name,
        "project_root": project_root,
        "declarations": declarations,
        "base": base,
        "base_declaration": base_declaration,
        "quarantined": any(entry["quarantined"] for entry in declarations),
        "assembly_quarantined": declarations[0]["assembly_quarantined"],
        "assembly_quarantine_ambiguous": declarations[0][
            "assembly_quarantine_ambiguous"
        ],
    }


def resolve_base_type(source_index, current_type, base_name, project_root):
    return resolve_base_type_name(
        (
            name
            for name, declarations in source_index["types"].items()
            if any(entry["project_root"] == project_root for entry in declarations)
        ),
        current_type,
        base_name,
    )


def resolve_base_type_name(type_names, current_type, base_name):
    type_names = set(type_names)
    namespace = current_type.rsplit(".", 1)[0] if "." in current_type else ""
    qualified_base = f"{namespace}.{base_name}" if namespace else base_name
    if re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", base_name) and qualified_base in type_names:
        return {"status": "exact", "type": qualified_base}
    candidates = {
        name
        for name in type_names
        if (
            name == base_name
            or name == qualified_base
            or name.endswith(f".{base_name}")
        )
    }
    if not candidates:
        return {"status": "missing"}
    if len(candidates) != 1:
        return {"status": "ambiguous"}
    return {
        "status": "exact",
        "type": next(iter(candidates)),
    }


def resolve_source(root, test_name, source_index=None):
    source_test_name, test_arguments = split_test_name(test_name)
    method = source_test_name.rsplit(".", 1)[-1]
    expected_type = normalize_type_name(source_test_name.rsplit(".", 1)[0])
    source_index = source_index or build_source_index(root)
    expected_runner = logical_type(source_index, expected_type)
    if expected_runner["status"] != "exact":
        return {"status": expected_runner["status"], "matches": []}
    project_root = expected_runner["project_root"]
    matches = [
        entry for entry in source_index["methods"].get(method, [])
        if entry["type"] == expected_type and entry["project_root"] == project_root
    ]
    runner_types = []
    resolution_status = None
    if not matches:
        current_type = expected_type
        visited = set()
        while current_type not in visited:
            visited.add(current_type)
            runner_type = logical_type(source_index, current_type, project_root)
            if runner_type["status"] == "ambiguous":
                resolution_status = "ambiguous"
                break
            if runner_type["status"] != "exact" or not runner_type["base"]:
                break
            project_root = runner_type["project_root"]
            runner_types.append(runner_type)
            base_type = resolve_base_type(
                source_index,
                current_type,
                runner_type["base"],
                runner_type["project_root"],
            )
            if base_type["status"] == "ambiguous":
                resolution_status = "ambiguous"
                break
            if base_type["status"] != "exact":
                break
            current_type = base_type["type"]
            matches = [
                entry for entry in source_index["methods"].get(method, [])
                if (
                    entry["type"] == current_type
                    and entry["project_root"] == runner_type["project_root"]
                )
            ]
            if matches:
                break
    if resolution_status == "ambiguous" or len(matches) != 1:
        return {
            "status": (
                "ambiguous"
                if resolution_status == "ambiguous" or matches
                else "missing"
            ),
            "matches": matches[:5],
        }

    declaring_type = logical_type(
        source_index,
        matches[0]["type"],
        matches[0]["project_root"],
    )
    if declaring_type["status"] != "exact":
        return {
            "status": declaring_type["status"],
            "matches": matches[:5],
        }

    result = dict(matches[0])
    result["status"] = "exact"
    result["test_arguments"] = test_arguments
    result["data_quarantine"] = None
    result["matching_inline_data"] = None
    if (
        result["conditional_theory"]
        and result["has_row_data"]
        and result["has_unproven_data_provider"]
    ):
        return {"status": "ambiguous", "matches": matches[:5]}
    if test_arguments is not None:
        data_matches = [
            item for item in result["data_quarantines"]
            if item["values"] == test_arguments
        ]
        inline_matches = [
            item for item in result["inline_data"]
            if result["conditional_theory"] and item["values"] == test_arguments
        ]
        if len(data_matches) + len(inline_matches) > 1:
            return {
                "status": "ambiguous",
                "matches": matches[:5],
            }
        if data_matches:
            result["data_quarantine"] = data_matches[0]
        if inline_matches:
            result["matching_inline_data"] = inline_matches[0]
    if (
        result["conditional_theory"]
        and result["has_row_data"]
        and result["data_quarantine"] is None
        and result["matching_inline_data"] is None
    ):
        return {"status": "unmatched-data-row", "matches": matches[:5]}
    result["declaring_type"] = result["type"]
    result["type"] = expected_type
    result["type_quarantined"] = (
        declaring_type["quarantined"]
        or any(entry["quarantined"] for entry in runner_types)
    )
    assembly_declaration = runner_types[0] if runner_types else declaring_type
    result["assembly_quarantined"] = assembly_declaration["assembly_quarantined"]
    result["assembly_quarantine_ambiguous"] = assembly_declaration[
        "assembly_quarantine_ambiguous"
    ]
    result["assembly_project_root"] = assembly_declaration["project_root"]
    locations = [{
        "path": result["path"],
        "type": result["declaring_type"],
        "method": result["method"],
        "project_root": result["project_root"],
    }]
    locations.extend({
        "path": entry["base_declaration"]["path"],
        "type": entry["type"],
        "method": None,
        "project_root": entry["project_root"],
    } for entry in runner_types)
    delegated = matches[0]
    visited = {delegated["type"]}
    while True:
        text = pathlib.Path(root, delegated["path"]).read_text(encoding="utf-8-sig")
        delegation = rf"\bbase\s*\.\s*{re.escape(method)}\s*\("
        if not re.search(delegation, text):
            break
        text = contextual_source(
            root, delegated["path"], text, str(pathlib.Path(project_root).relative_to(root)),
        )
        if text is None:
            return {"status": "ambiguous", "matches": matches[:5]}
        snapshot = target_snapshot(text, delegated["type"], method)
        if snapshot is None or not re.search(
            delegation,
            sanitize_csharp(snapshot[1][0][1]),
        ):
            break
        owner = logical_type(source_index, delegated["type"], project_root)
        while True:
            base = resolve_base_type(source_index, owner["type"], owner["base"], project_root) if (
                owner["status"] == "exact" and owner["base"]
            ) else {"status": "missing"}
            if base["status"] != "exact" or base["type"] in visited:
                return {"status": "ambiguous", "matches": matches[:5]}
            visited.add(base["type"])
            inherited = [
                entry for entry in source_index["methods"].get(method, [])
                if entry["type"] == base["type"] and entry["project_root"] == project_root
            ]
            if inherited:
                break
            owner = logical_type(source_index, base["type"], project_root)
            if owner["status"] != "exact" or not owner["base_declaration"]:
                return {"status": "ambiguous", "matches": []}
            locations.append({
                "path": owner["base_declaration"]["path"],
                "type": owner["type"],
                "method": None,
                "project_root": project_root,
            })
        if len(inherited) != 1:
            return {"status": "ambiguous", "matches": inherited[:5]}
        delegated = inherited[0]
        locations.append({
            "path": delegated["path"],
            "type": delegated["type"],
            "method": method,
            "project_root": project_root,
        })
    result["history_locations"] = list({
        (entry["path"], entry["type"], entry["method"]): dict(entry)
        for entry in locations
    }.values())
    setup_types = [(owner, set()) for owner in [declaring_type, *runner_types]]
    visited = set()
    while setup_types:
        owner, ancestors = setup_types.pop()
        if owner["type"] in ancestors:
            return {"status": "ambiguous", "matches": matches[:5]}
        if owner["type"] in visited:
            continue
        visited.add(owner["type"])
        locations.extend({
            "path": declaration["path"],
            "type": owner["type"],
            "method": None,
            "project_root": owner["project_root"],
            "setup_only": True,
        } for declaration in owner["declarations"])
        if owner["base"]:
            base = resolve_base_type(
                source_index, owner["type"], owner["base"], owner["project_root"],
            )
            if base["status"] == "ambiguous":
                return {"status": "ambiguous", "matches": matches[:5]}
            if base["status"] == "exact":
                base_owner = logical_type(source_index, base["type"], owner["project_root"])
                if base_owner["status"] != "exact":
                    return {"status": "ambiguous", "matches": matches[:5]}
                setup_types.append((base_owner, ancestors | {owner["type"]}))
    history_locations = {}
    for location in locations:
        key = (location["path"], location["type"])
        if key not in history_locations or location["method"] is not None:
            history_locations[key] = location
    result["freshness_locations"] = list(history_locations.values())
    texts = {
        entry["path"]: contextual_source(
            root, entry["path"],
            pathlib.Path(root, entry["path"]).read_text(encoding="utf-8-sig"),
            str(pathlib.Path(entry["project_root"]).relative_to(root)),
        )
        for entry in result["freshness_locations"]
    }
    if any(text is None for text in texts.values()):
        return {"status": "ambiguous", "matches": matches[:5]}
    method_names = {
        name for name, declarations in source_index["methods"].items()
        if any(
            declaration["type"] in visited and declaration["project_root"] == project_root
            for declaration in declarations
        )
    }
    test_methods = {
        name for name, declarations in source_index["methods"].items()
        if any(
            declaration["is_test"]
            and declaration["type"] in visited
            and declaration["project_root"] == project_root
            for declaration in declarations
        )
    }
    dependencies = set()
    while True:
        references = set()
        for location in result["freshness_locations"]:
            text = texts[location["path"]]
            snapshot = target_snapshot(
                text, location["type"], location["method"], dependencies, test_methods,
            )
            if snapshot is None:
                location["whole_file"] = True
                fragments = [text]
            else:
                fragments = [
                    value for section in snapshot[:2] for member in section for value in member
                ] + list(snapshot[2])
            references.update(re.findall(r"\b[A-Za-z_]\w*\b", "\n".join(fragments)))
        expanded = dependencies | (references & method_names)
        if expanded == dependencies:
            break
        dependencies = expanded
    for location in result["freshness_locations"]:
        location["dependencies"] = sorted(dependencies)
        location["test_methods"] = sorted(test_methods)
    assembly_locations = [locations[0]]
    if runner_types:
        assembly_locations.append(locations[1])
    result["assembly_history_locations"] = list({
        (entry["path"], entry["type"], entry["method"]): entry
        for entry in assembly_locations
    }.values())
    type_locations = [{
        "type": declaring_type["type"],
        "project_root": declaring_type["project_root"],
    }]
    type_locations.extend({
        "type": entry["type"],
        "project_root": entry["project_root"],
    } for entry in runner_types)
    result["type_history_locations"] = list({
        (entry["project_root"], entry["type"]): entry
        for entry in type_locations
    }.values())
    return result


def historical_assembly_state(root, project_root, commit, state_cache):
    cache_key = (project_root, commit)
    if cache_key in state_cache:
        return state_cache[cache_key]
    if commit is None:
        return {"status": "exact", "quarantined": False, "issue": None}

    context = project_context(root, project_root, commit)
    paths_to_scan = project_paths(root, project_root, commit)
    tree = git_result(
        root,
        "ls-tree",
        "-r",
        "--name-only",
        commit,
        "--",
        *paths_to_scan,
    )
    if tree.returncode != 0:
        result = {"status": "ambiguous"}
        state_cache[cache_key] = result
        return result
    paths = tree.stdout.splitlines()
    project_directories = {}
    for path in paths:
        if path.endswith(".csproj"):
            directory = str(pathlib.PurePosixPath(path).parent)
            project_directories.setdefault(directory, []).append(path)

    matches = git_result(
        root,
        "grep",
        "-l",
        "-F",
        QUARANTINE,
        commit,
        "--",
        *paths_to_scan,
    )
    if matches.returncode not in (0, 1):
        return {"status": "ambiguous"}

    assembly_files = []
    assembly_issues = set()
    for match in matches.stdout.splitlines():
        relative_path = match.split(":", 1)[-1]
        if not relative_path.endswith(".cs"):
            continue
        membership = project_membership(root, project_root, context, relative_path)
        if membership is False:
            continue
        content = git_result(root, "show", f"{commit}:{relative_path}")
        if content.returncode != 0:
            return {"status": "ambiguous"}
        if not ASSEMBLY_QUARANTINE_PATTERN.search(sanitize_csharp(content.stdout)):
            continue
        if membership is None:
            return {"status": "ambiguous"}
        text = contextual_source(root, relative_path, content.stdout, project_root, commit)
        if text is None:
            return {"status": "ambiguous"}
        if not ASSEMBLY_QUARANTINE_PATTERN.search(sanitize_csharp(text)):
            continue

        directory = pathlib.PurePosixPath(relative_path).parent
        associated_directory = None
        while True:
            directory_string = str(directory)
            if directory_string in project_directories:
                associated_directory = directory_string
                break
            if directory_string in ("", "."):
                break
            directory = directory.parent
        owning_project_root = context["project_root"] if context else project_root
        if project_includes(root, project_root, context, relative_path):
            associated_directory = owning_project_root
        if associated_directory is None:
            return {"status": "ambiguous"}
        if associated_directory != owning_project_root:
            continue
        if len(project_directories.get(associated_directory, [])) != 1:
            return {"status": "ambiguous"}
        assembly_files.append(relative_path)
        for source_line in text.splitlines():
            if not ASSEMBLY_QUARANTINE_PATTERN.search(
                sanitize_csharp(source_line)
            ):
                continue
            for issue_match in QUARANTINE_ISSUE_PATTERN.finditer(source_line):
                assembly_issues.add(int(issue_match.group("issue")))

    state = {
        "status": "exact",
        "quarantined": bool(assembly_files),
        "paths": assembly_files,
        "issue": (
            next(iter(assembly_issues))
            if len(assembly_issues) == 1
            else None
        ),
    }
    state_cache[cache_key] = state
    return state


def assembly_quarantine_history(root, project_root, history_ref):
    history = project_quarantine_history(root, project_root, history_ref)
    if history.returncode != 0:
        return {"status": "ambiguous"}

    events = []
    state_cache = {}
    for line in history.stdout.splitlines():
        sha, parent_values, timestamp = line.split("\t", 2)
        parent = parent_values.split()[0] if parent_values else None
        current_state = historical_assembly_state(
            root,
            project_root,
            sha,
            state_cache,
        )
        parent_state = historical_assembly_state(
            root,
            project_root,
            parent,
            state_cache,
        )
        if (
            current_state["status"] != "exact"
            or parent_state["status"] != "exact"
        ):
            return {"status": "ambiguous", "commit": sha, "utc": timestamp}
        if current_state["quarantined"] == parent_state["quarantined"]:
            continue
        events.append({
            "status": "added" if current_state["quarantined"] else "removed",
            "commit": sha,
            "parent": parent,
            "utc": timestamp,
            "issue": (
                current_state["issue"]
                if current_state["quarantined"]
                else parent_state["issue"]
            ),
            "scope": "assembly",
        })
    return {"status": "exact", "events": events}


def historical_project_source_index(
    root,
    project_root,
    commit,
    source_cache,
    content_cache,
    *,
    quarantine_only=False,
    types_only=False,
):
    cache_key = (commit, project_root, quarantine_only, types_only)
    if cache_key in source_cache:
        return source_cache[cache_key]

    context = project_context(root, project_root, commit)
    paths_to_scan = project_paths(root, project_root, commit)
    tree = git_result(
        root,
        "ls-tree",
        "-r",
        "--name-only",
        commit,
        "--",
        *paths_to_scan,
    )
    if tree.returncode != 0:
        return {"status": "ambiguous"}
    paths = tree.stdout.splitlines()
    quarantine_paths = None
    if quarantine_only:
        matches = git_result(
            root,
            "grep",
            "-l",
            "-F",
            QUARANTINE,
            commit,
            "--",
            *paths_to_scan,
        )
        if matches.returncode not in (0, 1):
            return {"status": "ambiguous"}
        quarantine_paths = {
            match.split(":", 1)[-1]
            for match in matches.stdout.splitlines()
        }
    project_directories = {}
    for path in paths:
        if path.endswith(".csproj"):
            directory = str(pathlib.PurePosixPath(path).parent)
            project_directories.setdefault(directory, []).append(path)
    owning_project_root = context["project_root"] if context else project_root
    if len(project_directories.get(owning_project_root, [])) > 1:
        result = {"status": "ambiguous"}
        source_cache[cache_key] = result
        return result

    types = set()
    bases = {}
    type_quarantines = set()
    type_quarantine_issues = {}
    methods = {}
    method_quarantines = set()
    method_quarantine_issues = {}
    data_quarantines = set()
    data_quarantine_issues = {}
    for relative_path in paths:
        if not relative_path.endswith(".cs"):
            continue
        if quarantine_paths is not None and relative_path not in quarantine_paths:
            continue
        membership = project_membership(root, project_root, context, relative_path)
        if membership is False:
            continue
        directory = pathlib.PurePosixPath(relative_path).parent
        while str(directory) not in project_directories:
            if str(directory) in ("", "."):
                directory = None
                break
            directory = directory.parent
        if directory is None or str(directory) != owning_project_root:
            if not project_includes(root, project_root, context, relative_path):
                continue

        content_key = (commit, relative_path)
        if content_key not in content_cache:
            content = git_result(root, "show", f"{commit}:{relative_path}")
            if content.returncode != 0:
                result = {"status": "ambiguous"}
                source_cache[cache_key] = result
                return result
            content_cache[content_key] = content.stdout
        text = content_cache[content_key]
        if membership is None and context is not None:
            membership = project_membership(
                root, project_root, context, relative_path,
                allow_conditional=(
                    not re.search(r"(?m)^\s*#\s*(?:if|elif|else|endif)\b", sanitize_csharp(text))
                    and not ASSEMBLY_QUARANTINE_PATTERN.search(sanitize_csharp(text))
                ),
            )
            if membership is False:
                continue
            if membership is None:
                result = {"status": "ambiguous"}
                source_cache[cache_key] = result
                return result
        text = contextual_source(root, relative_path, text, project_root, commit)
        if text is None:
            result = {"status": "ambiguous"}
            source_cache[cache_key] = result
            return result
        clean = sanitize_csharp(text)
        lines = text.splitlines()
        file_namespace = None
        namespace_match = re.search(
            r"(?m)^[ \t]*namespace\s+([A-Za-z_][A-Za-z0-9_.]*)\s*;",
            clean,
        )
        if namespace_match:
            file_namespace = namespace_match.group(1)
        ranges = declaration_ranges(clean)
        for entry in ranges:
            if entry[2] != "type":
                continue
            type_name = full_type_name(
                ranges,
                entry[4],
                file_namespace,
                declared_type=entry[3],
            )
            types.add(type_name)
            type_bases = bases.setdefault(type_name, set())
            if entry[5]:
                type_bases.add(normalize_type_name(entry[5]))
            declaration_line = clean.count("\n", 0, entry[4])
            attributes = attribute_block(lines, declaration_line)
            if has_quarantine_attribute(attributes):
                type_quarantines.add(type_name)
                issues = {
                    int(match.group("issue"))
                    for match in QUARANTINE_ISSUE_PATTERN.finditer(attributes)
                }
                issue = next(iter(issues)) if len(issues) == 1 else None
                if (
                    type_name in type_quarantine_issues
                    and type_quarantine_issues[type_name] != issue
                ):
                    type_quarantine_issues[type_name] = None
                else:
                    type_quarantine_issues[type_name] = issue
        if types_only:
            continue
        for match in METHOD_PATTERN.finditer(clean):
            key = (
                full_type_name(ranges, match.start(), file_namespace),
                match.group("method"),
            )
            methods[key] = methods.get(key, 0) + 1
            declaration_line = clean.count("\n", 0, match.start())
            attributes = attribute_block(lines, declaration_line)
            parsed_attributes = quarantine_attributes(attributes)
            if parsed_attributes["method"]:
                method_quarantines.add(key)
                issues = {
                    int(match.group("issue"))
                    for item in parsed_attributes["method"]
                    for match in QUARANTINE_ISSUE_PATTERN.finditer(
                        item["attribute"]
                    )
                }
                issue = next(iter(issues)) if len(issues) == 1 else None
                if (
                    key in method_quarantine_issues
                    and method_quarantine_issues[key] != issue
                ):
                    method_quarantine_issues[key] = None
                else:
                    method_quarantine_issues[key] = issue
            for data_attribute in parsed_attributes["data"]:
                data_key = (*key, data_attribute["values"])
                data_quarantines.add(data_key)
                issue = quarantine_issue(data_attribute["attribute"])
                if (
                    data_key in data_quarantine_issues
                    and data_quarantine_issues[data_key] != issue
                ):
                    data_quarantine_issues[data_key] = None
                else:
                    data_quarantine_issues[data_key] = issue

    result = {
        "status": "exact",
        "types": types,
        "bases": bases,
        "type_quarantines": type_quarantines,
        "type_quarantine_issues": type_quarantine_issues,
        "methods": methods,
        "method_quarantines": method_quarantines,
        "method_quarantine_issues": method_quarantine_issues,
        "data_quarantines": data_quarantines,
        "data_quarantine_issues": data_quarantine_issues,
    }
    source_cache[cache_key] = result
    return result


def historical_runner_absent(
    root, project_root, runner_type, commit, source_cache, content_cache,
):
    if commit is None:
        return True
    runner_type = normalize_type_name(runner_type)
    cache_key = ("runner-absence", commit, project_root, runner_type)
    if cache_key in source_cache:
        return source_cache[cache_key]
    source_cache[cache_key] = False
    short_name = re.split(r"[<`]", runner_type.rsplit(".", 1)[-1], maxsplit=1)[0]
    matches = git_result(
        root, "grep", "-l", "-z", "-F", short_name, commit, "--",
        *project_paths(root, project_root, commit),
    )
    if matches.returncode not in (0, 1):
        return False
    for entry in matches.stdout.split("\0"):
        relative_path = entry.split(":", 1)[-1]
        if not relative_path.endswith(".cs"):
            continue
        content_key = (commit, relative_path)
        if content_key not in content_cache:
            content = git_result(root, "show", f"{commit}:{relative_path}")
            if content.returncode != 0:
                return False
            content_cache[content_key] = content.stdout
        clean = sanitize_csharp(content_cache[content_key])
        if re.search(r"(?m)^\s*#\s*(?:if|elif|else|endif)\b", clean):
            return False
        namespace_match = re.search(
            r"(?m)^[ \t]*namespace\s+([A-Za-z_][A-Za-z0-9_.]*)\s*;", clean,
        )
        file_namespace = namespace_match.group(1) if namespace_match else None
        ranges = declaration_ranges(clean)
        if any(
            entry[2] == "type"
            and full_type_name(
                ranges, entry[4], file_namespace, declared_type=entry[3],
            ) == runner_type
            for entry in ranges
        ):
            return False
    source_cache[cache_key] = True
    return True


def historical_test_source(
    root,
    project_root,
    test_name,
    commit,
    source_cache,
    content_cache,
):
    source_test_name, _ = split_test_name(test_name)
    runner_type, method = source_test_name.rsplit(".", 1)
    if historical_runner_absent(
        root, project_root, runner_type, commit, source_cache, content_cache,
    ):
        return {"status": "missing"}
    source_index = historical_project_source_index(
        root,
        project_root,
        commit,
        source_cache,
        content_cache,
    )
    if source_index["status"] != "exact":
        return {"status": "ambiguous"}

    current_type = normalize_type_name(runner_type)
    if current_type not in source_index["types"]:
        return {"status": "missing"}
    visited = set()
    while current_type not in visited:
        visited.add(current_type)
        bases = source_index["bases"].get(current_type, set())
        if len(bases) > 1:
            return {"status": "ambiguous"}
        matches = source_index["methods"].get((current_type, method), 0)
        if matches > 1:
            return {"status": "ambiguous"}
        if matches == 1:
            return {
                "status": "exact",
                "declaring_type": current_type,
                "types": visited,
            }
        if not bases:
            return {"status": "missing"}
        base_type = resolve_base_type_name(
            source_index["types"],
            current_type,
            next(iter(bases)),
        )
        if base_type["status"] != "exact":
            # An unresolved declared base may still provide the method.
            return {"status": "ambiguous"}
        current_type = base_type["type"]
    return {"status": "ambiguous"}


def assembly_quarantine_transition(
    root,
    project_root,
    test_name,
    history_ref,
    history_cache,
    source_cache,
    content_cache,
):
    root = pathlib.Path(root)
    relative_project_root = str(
        pathlib.Path(project_root).relative_to(root)
    ).replace(os.sep, "/")
    if relative_project_root not in history_cache:
        history_cache[relative_project_root] = assembly_quarantine_history(
            root,
            relative_project_root,
            history_ref,
        )
    history = history_cache[relative_project_root]
    if history["status"] != "exact":
        return {
            "status": "ambiguous",
            "commit": history.get("commit"),
            "utc": history.get("utc"),
        }

    for event in history["events"]:
        applicable_commit = (
            event["parent"] if event["status"] == "removed" else event["commit"]
        )
        if applicable_commit is None:
            continue
        historical_source = historical_test_source(
            root,
            relative_project_root,
            test_name,
            applicable_commit,
            source_cache,
            content_cache,
        )
        if historical_source["status"] == "ambiguous":
            return {
                "status": "ambiguous",
                "commit": event["commit"],
                "utc": event["utc"],
            }
        if historical_source["status"] == "exact":
            return {
                key: value
                for key, value in event.items()
                if key != "parent"
            }
    return {"status": "none"}


def known_type_ancestry(source_index, type_name):
    current_type = normalize_type_name(type_name)
    visited = set()
    while current_type in source_index["types"] and current_type not in visited:
        visited.add(current_type)
        bases = source_index["bases"].get(current_type, set())
        if len(bases) > 1:
            return None
        if not bases:
            return visited
        base_type = resolve_base_type_name(
            source_index["types"], current_type, next(iter(bases)),
        )
        if base_type["status"] != "exact":
            return visited
        current_type = base_type["type"]
    return None


def type_quarantine_transition(
    root,
    project_root,
    test_name,
    history_ref,
    history_cache,
    source_cache,
    content_cache,
    *,
    stop_commit=None,
):
    root = pathlib.Path(root)
    relative_project_root = str(
        pathlib.Path(project_root).relative_to(root)
    ).replace(os.sep, "/")
    if relative_project_root not in history_cache:
        history = project_quarantine_history(root, relative_project_root, history_ref)
        if history.returncode != 0:
            history_cache[relative_project_root] = {
                "lines": None,
                "tests": {},
            }
        else:
            history_cache[relative_project_root] = {
                "lines": history.stdout.splitlines(),
                "tests": {},
            }
    cached_history = history_cache[relative_project_root]
    target_key = (test_name, stop_commit)
    if target_key in cached_history["tests"]:
        return cached_history["tests"][target_key]
    history = cached_history["lines"]
    if history is None:
        return {"status": "ambiguous"}

    source_test_name, _ = split_test_name(test_name)
    runner_type = source_test_name.rsplit(".", 1)[0]
    for line in history:
        sha, parent_values, timestamp = line.split("\t", 2)
        parent = parent_values.split()[0] if parent_values else None
        indices = []
        for commit in (sha, parent):
            if historical_runner_absent(
                root, relative_project_root, runner_type, commit,
                source_cache, content_cache,
            ):
                index = {
                    "status": "exact",
                    "type_quarantines": set(),
                    "type_quarantine_issues": {},
                }
            else:
                index = historical_project_source_index(
                    root, relative_project_root, commit, source_cache,
                    content_cache, types_only=True,
                )
            indices.append(index)
        current_index, parent_index = indices
        if (
            current_index["status"] != "exact"
            or parent_index["status"] != "exact"
        ):
            result = {
                "status": "ambiguous",
                "commit": sha,
                "utc": timestamp,
            }
            cached_history["tests"][target_key] = result
            return result
        current_types = current_index["type_quarantines"]
        parent_types = parent_index["type_quarantines"]
        applicable_changes = []
        for status, changed_types, applicable_commit in (
            ("added", current_types - parent_types, sha),
            ("removed", parent_types - current_types, parent),
        ):
            if not changed_types:
                continue
            source_index = current_index if status == "added" else parent_index
            known_types = known_type_ancestry(source_index, runner_type)
            if known_types:
                for changed_type in list(changed_types):
                    if changed_type in known_types:
                        continue
                    changed_ancestry = known_type_ancestry(source_index, changed_type)
                    # A sibling/descendant cannot be an ancestor without a cycle.
                    if changed_ancestry and changed_ancestry.intersection(known_types):
                        changed_types.discard(changed_type)
            if not changed_types:
                continue
            historical_source = historical_test_source(
                root,
                relative_project_root,
                test_name,
                applicable_commit,
                source_cache,
                content_cache,
            )
            if historical_source["status"] == "ambiguous":
                applicable_changes.append(("ambiguous", None, None))
            elif historical_source["status"] == "exact":
                matching_types = changed_types.intersection(
                    historical_source["types"]
                )
                issues = (
                    current_index["type_quarantine_issues"]
                    if status == "added"
                    else parent_index["type_quarantine_issues"]
                )
                applicable_changes.extend(
                    (status, changed_type, issues.get(changed_type))
                    for changed_type in matching_types
                )
        if not applicable_changes:
            if sha == stop_commit:
                break
            continue
        if (
            len(applicable_changes) != 1
            or applicable_changes[0][0] == "ambiguous"
            or applicable_changes[0][2] is None
        ):
            result = {
                "status": "ambiguous",
                "commit": sha,
                "utc": timestamp,
            }
            cached_history["tests"][target_key] = result
            return result
        result = {
            "status": applicable_changes[0][0],
            "commit": sha,
            "utc": timestamp,
            "scope": "type",
            "type": applicable_changes[0][1],
            "issue": applicable_changes[0][2],
        }
        cached_history["tests"][target_key] = result
        return result
    result = {"status": "none"}
    cached_history["tests"][target_key] = result
    return result


def quarantine_transitions(root, relative_path, method, type_name, history_ref):
    try:
        history = git(
            root,
            "log",
            "--first-parent",
            "--follow",
            "--format=@@COMMIT@@%H%x09%cI",
            "-G",
            QUARANTINE,
            "-p",
            history_ref,
            "--",
            relative_path,
        )
    except subprocess.CalledProcessError:
        return [{"status": "ambiguous"}]
    if not history:
        return []
    events = []
    commits = re.split(r"(?=@@COMMIT@@)", history)
    for commit in commits:
        if not commit.startswith("@@COMMIT@@"):
            continue
        header, *patch_lines = commit.splitlines()
        metadata = header.removeprefix("@@COMMIT@@").split("\t", 1)
        sha = metadata[0]
        timestamp = metadata[1] if len(metadata) > 1 else None
        patch = "\n".join(patch_lines)
        relevant_changes = []
        ambiguous = False
        type_short_name = type_name.rsplit(".", 1)[-1]
        for hunk in re.split(r"(?=^@@)", patch, flags=re.MULTILINE):
            hunk_lines = hunk.splitlines()
            changed = [
                (index, line) for index, line in enumerate(hunk_lines)
                if line.startswith(("+", "-")) and not line.startswith(("+++", "---"))
                and has_quarantine_attribute(line)
            ]
            if not changed:
                continue
            hunk_ambiguous = False
            for change_index, changed_line in changed:
                if ASSEMBLY_QUARANTINE_PATTERN.search(
                    sanitize_csharp(changed_line)
                ):
                    continue
                target = None
                for candidate in hunk_lines[change_index + 1:change_index + 21]:
                    content = candidate[1:] if candidate[:1] in ("+", "-", " ") else candidate
                    stripped = content.strip()
                    if (
                        not stripped
                        or stripped.startswith("//")
                        or stripped.startswith("[")
                        or stripped in ("]", ")]")
                    ):
                        continue
                    target = stripped
                    break
                if target is None:
                    hunk_ambiguous = True
                elif method and re.search(rf"\b{re.escape(method)}\s*\(", target):
                    relevant_changes.append(changed_line)
                elif not method and re.search(
                    rf"\b(?:class|struct|record)\s+{re.escape(type_short_name)}\b",
                    target,
                ):
                    relevant_changes.append(changed_line)
                elif re.search(
                    r"\b(?:class|struct|record)\s+[A-Za-z_][A-Za-z0-9_]*\b|"
                    r"\b[A-Za-z_][A-Za-z0-9_]*\s*(?:<[^>{}]*>)?\s*\(",
                    target,
                ):
                    continue
                else:
                    hunk_ambiguous = True
            if hunk_ambiguous:
                ambiguous = True
        if not relevant_changes:
            if ambiguous:
                events.append({
                    "status": "ambiguous",
                    "commit": sha,
                    "utc": timestamp,
                })
            continue
        removed = any(
            line.startswith("-") and has_quarantine_attribute(line)
            for line in relevant_changes
        )
        added = any(
            line.startswith("+") and has_quarantine_attribute(line)
            for line in relevant_changes
        )
        if removed and added:
            status = "modified"
        elif removed:
            status = "removed"
        elif added:
            status = "added"
        else:
            status = "ambiguous"
        events.append({
            "status": status,
            "commit": sha,
            "utc": timestamp,
        })
    return events


def quarantine_transition(root, relative_path, method, type_name, history_ref):
    for event in quarantine_transitions(
        root,
        relative_path,
        method,
        type_name,
        history_ref,
    ):
        if event["status"] != "modified":
            return event
    return {"status": "none"}


def target_identity_rename_detected(
    root,
    relative_path,
    type_name,
    method,
    history_ref,
):
    current_text = pathlib.Path(root, relative_path).read_text(encoding="utf-8")
    conditional_project = (
        identity_project(root, relative_path, type_name)
        if has_conditional_namespace(current_text) else None
    )
    if has_conditional_namespace(current_text) and conditional_project is None:
        return True
    if conditional_project is not None:
        history_ref = git(root, "rev-parse", history_ref)
    type_short_name = type_name.rsplit(".", 1)[-1]
    identity_cache_key = (
        str(pathlib.Path(root).resolve()),
        relative_path,
        history_ref,
        conditional_project,
    )
    if identity_cache_key not in IDENTITY_HISTORY_CACHE:
        history = git_result(
            root,
            "log",
            "--first-parent",
            "--follow",
            "--format=@@COMMIT@@%H",
            "--name-only",
            history_ref,
            "--",
            relative_path,
        )
        identities = []
        if history.returncode == 0:
            historical_locations = []
            commit = None
            for line in history.stdout.splitlines():
                if line.startswith("@@COMMIT@@"):
                    commit = line.removeprefix("@@COMMIT@@")
                elif line and commit is not None:
                    historical_locations.append((commit, line))
                    commit = None
            for commit, historical_path in historical_locations:
                content = git_result(
                    root,
                    "show",
                    f"{commit}:{historical_path}",
                )
                if content.returncode != 0:
                    continue
                text = content.stdout
                if conditional_project is not None:
                    text = contextual_source(
                        root, historical_path, text, conditional_project, commit,
                    )
                    if text is None:
                        IDENTITY_HISTORY_CACHE[identity_cache_key] = None
                        return True
                clean = sanitize_csharp(text)
                file_namespace_match = re.search(
                    r"(?m)^[ \t]*namespace\s+"
                    r"([A-Za-z_][A-Za-z0-9_.]*)\s*;",
                    clean,
                )
                file_namespace = (
                    file_namespace_match.group(1)
                    if file_namespace_match else None
                )
                ranges = declaration_ranges(clean)
                methods = {}
                method_counts = {}
                method_signatures = {}
                for match in METHOD_PATTERN.finditer(clean):
                    declaring_type = full_type_name(
                        ranges,
                        match.start(),
                        file_namespace,
                    )
                    method_name = match.group("method")
                    methods.setdefault(declaring_type, set()).add(method_name)
                    counts = method_counts.setdefault(declaring_type, {})
                    counts[method_name] = counts.get(method_name, 0) + 1
                    depth = 0
                    signature_end = None
                    for index in range(match.end() - 1, len(clean)):
                        if clean[index] == "(":
                            depth += 1
                        elif clean[index] == ")":
                            depth -= 1
                            if depth == 0:
                                signature_end = index + 1
                                break
                    signature = re.sub(
                        r"\s+",
                        " ",
                        clean[match.start():signature_end or match.end()],
                    ).strip()
                    signatures = method_signatures.setdefault(
                        declaring_type,
                        {},
                    )
                    signatures.setdefault(method_name, set()).add(signature)
                identities.append({
                    "commit": commit,
                    "path": historical_path,
                    "types": {
                        full_type_name(
                            ranges,
                            entry[4],
                            file_namespace,
                            declared_type=entry[3],
                        )
                        for entry in ranges
                        if entry[2] == "type"
                    },
                    "methods": methods,
                    "method_counts": method_counts,
                    "method_signatures": method_signatures,
                })
        else:
            identities = None
        IDENTITY_HISTORY_CACHE[identity_cache_key] = identities
    identities = IDENTITY_HISTORY_CACHE[identity_cache_key]
    if identities is None:
        return True
    lineage = []
    for identity in identities:
        if lineage and identity["path"] != lineage[-1]["path"]:
            old_path_still_exists = git_result(
                root,
                "cat-file",
                "-e",
                f"{lineage[-1]['commit']}:{identity['path']}",
            )
            if old_path_still_exists.returncode == 0:
                break
        lineage.append(identity)
    identities = lineage
    if any(
        historical_type.rsplit(".", 1)[-1] == type_short_name
        and historical_type != type_name
        and (
            method is None
            or method in identity["methods"].get(historical_type, set())
        )
        for identity in identities
        for historical_type in identity["types"]
    ):
        return True

    for older, newer in zip(reversed(identities), reversed(identities[:-1])):
        if method is None:
            if type_name in older["types"] or type_name not in newer["types"]:
                continue
            if older["types"] - newer["types"]:
                return True
            continue

        older_counts = older["method_counts"].get(type_name, {})
        newer_counts = newer["method_counts"].get(type_name, {})
        if not newer_counts.get(method, 0):
            continue
        if type_name not in older["types"] and older["types"] - newer["types"]:
            return True
        older_signatures = older["method_signatures"].get(
            type_name,
            {},
        ).get(method, set())
        newer_signatures = newer["method_signatures"].get(
            type_name,
            {},
        ).get(method, set())
        if older_signatures == newer_signatures:
            continue
        if any(
            name != method and count > newer_counts.get(name, 0)
            for name, count in older_counts.items()
        ):
            return True
    return False


def namespace_rename_detected(root, relative_path, type_name, history_ref):
    path = pathlib.Path(root, relative_path)
    try:
        text = path.read_text(encoding="utf-8")
        if has_conditional_namespace(text):
            return target_identity_rename_detected(
                root, relative_path, type_name, None, history_ref,
            )
        current = sanitize_csharp(text)
    except OSError:
        return True
    file_namespace_match = re.search(
        r"(?m)^[ \t]*namespace\s+"
        r"(?P<name>[A-Za-z_][A-Za-z0-9_.]*)\s*;",
        current,
    )
    file_namespace = (
        file_namespace_match.group("name")
        if file_namespace_match else None
    )
    ranges = declaration_ranges(current)
    current_names = None
    for entry in ranges:
        if entry[2] != "type":
            continue
        declared_type = full_type_name(
            ranges,
            entry[4],
            file_namespace,
            declared_type=entry[3],
        )
        if declared_type != type_name:
            continue
        namespaces = [
            containing[3]
            for containing in ranges
            if (
                containing[2] == "namespace"
                and containing[0] < entry[4] < containing[1]
            )
        ]
        current_names = [
            part for part in [file_namespace, *namespaces] if part
        ]
        break
    if not current_names:
        return False
    namespace_pattern = re.compile(
        r"\bnamespace\s+"
        r"(?P<name>[A-Za-z_][A-Za-z0-9_.]*)\b"
    )
    for current_name in current_names:
        history = git_result(
            root,
            "log",
            "--first-parent",
            "--follow",
            "--format=@@COMMIT@@%H",
            "-G",
            re.escape(current_name),
            "-p",
            history_ref,
            "--",
            relative_path,
        )
        if history.returncode != 0:
            return True
        for commit in re.split(r"(?=@@COMMIT@@)", history.stdout):
            if not commit.startswith("@@COMMIT@@") or "\ncopy from " in commit:
                continue
            changed = [
                line for line in commit.splitlines()
                if line.startswith(("+", "-"))
                and not line.startswith(("+++", "---"))
            ]
            added = {
                match.group("name")
                for line in changed
                if line.startswith("+")
                and (match := namespace_pattern.search(line)) is not None
            }
            if current_name not in added:
                continue
            removed = {
                match.group("name")
                for line in changed
                if line.startswith("-")
                and (match := namespace_pattern.search(line)) is not None
            }
            if removed - added:
                return True
    return False


def quarantine_event_issues(events):
    issues = set()
    for event in events:
        candidates = [event.get("issue")]
        candidates.extend(event.get("issues", []))
        issues.update(
            issue for issue in candidates
            if isinstance(issue, int) and not isinstance(issue, bool)
        )
    return issues


def method_quarantine_transitions(
    root,
    project_root,
    type_name,
    method,
    history_ref,
    history_cache,
    source_cache,
    content_cache,
):
    root = pathlib.Path(root)
    relative_project_root = str(
        pathlib.Path(project_root).relative_to(root)
    ).replace(os.sep, "/")
    if relative_project_root not in history_cache:
        history = project_quarantine_history(root, relative_project_root, history_ref)
        history_cache[relative_project_root] = {
            "lines": (
                history.stdout.splitlines()
                if history.returncode == 0 else None
            ),
            "methods": {},
            "data": {},
        }
    cached_history = history_cache[relative_project_root]
    target = (type_name, method)
    if target in cached_history["methods"]:
        return cached_history["methods"][target]
    if cached_history["lines"] is None:
        return [{"status": "ambiguous"}]

    events = []
    for line in cached_history["lines"]:
        sha, parent_values, timestamp = line.split("\t", 2)
        parent = parent_values.split()[0] if parent_values else None
        current_index = historical_project_source_index(
            root,
            relative_project_root,
            sha,
            source_cache,
            content_cache,
            quarantine_only=True,
        )
        if parent is None:
            parent_index = {
                "status": "exact",
                "method_quarantines": set(),
                "method_quarantine_issues": {},
            }
        else:
            parent_index = historical_project_source_index(
                root,
                relative_project_root,
                parent,
                source_cache,
                content_cache,
                quarantine_only=True,
            )
        if (
            current_index["status"] != "exact"
            or parent_index["status"] != "exact"
        ):
            result = [{
                "status": "ambiguous",
                "commit": sha,
                "utc": timestamp,
            }]
            cached_history["methods"][target] = result
            return result
        current = target in current_index["method_quarantines"]
        previous = target in parent_index["method_quarantines"]
        if current == previous:
            if current:
                previous_issue = parent_index["method_quarantine_issues"].get(target)
                current_issue = current_index["method_quarantine_issues"].get(target)
                if previous_issue != current_issue:
                    events.append({
                        "status": "modified",
                        "commit": sha,
                        "utc": timestamp,
                        "scope": "method",
                        "type": type_name,
                        "method": method,
                        "issues": [previous_issue, current_issue],
                    })
            continue
        events.append({
            "status": "added" if current else "removed",
            "commit": sha,
            "utc": timestamp,
            "scope": "method",
            "type": type_name,
            "method": method,
            "issue": (
                current_index["method_quarantine_issues"].get(target)
                if current
                else parent_index["method_quarantine_issues"].get(target)
            ),
        })
    cached_history["methods"][target] = events
    return events


def data_quarantine_transitions(
    root,
    project_root,
    type_name,
    method,
    data_values,
    history_ref,
    history_cache,
    source_cache,
    content_cache,
):
    root = pathlib.Path(root)
    relative_project_root = str(
        pathlib.Path(project_root).relative_to(root)
    ).replace(os.sep, "/")
    if relative_project_root not in history_cache:
        history = project_quarantine_history(root, relative_project_root, history_ref)
        history_cache[relative_project_root] = {
            "lines": (
                history.stdout.splitlines()
                if history.returncode == 0 else None
            ),
            "methods": {},
            "data": {},
        }
    cached_history = history_cache[relative_project_root]
    target = (type_name, method, data_values)
    if target in cached_history["data"]:
        return cached_history["data"][target]
    if cached_history["lines"] is None:
        return [{"status": "ambiguous"}]

    events = []
    for line in cached_history["lines"]:
        sha, parent_values, timestamp = line.split("\t", 2)
        parent = parent_values.split()[0] if parent_values else None
        current_index = historical_project_source_index(
            root,
            relative_project_root,
            sha,
            source_cache,
            content_cache,
            quarantine_only=True,
        )
        if parent is None:
            parent_index = {
                "status": "exact",
                "data_quarantines": set(),
                "data_quarantine_issues": {},
            }
        else:
            parent_index = historical_project_source_index(
                root,
                relative_project_root,
                parent,
                source_cache,
                content_cache,
                quarantine_only=True,
            )
        if (
            current_index["status"] != "exact"
            or parent_index["status"] != "exact"
        ):
            result = [{
                "status": "ambiguous",
                "commit": sha,
                "utc": timestamp,
            }]
            cached_history["data"][target] = result
            return result
        current = target in current_index["data_quarantines"]
        previous = target in parent_index["data_quarantines"]
        if current == previous:
            if current:
                previous_issue = parent_index["data_quarantine_issues"].get(target)
                current_issue = current_index["data_quarantine_issues"].get(target)
                if previous_issue != current_issue:
                    events.append({
                        "status": "modified",
                        "commit": sha,
                        "utc": timestamp,
                        "scope": "data",
                        "type": type_name,
                        "method": method,
                        "data": data_values,
                        "issues": [previous_issue, current_issue],
                    })
            continue
        events.append({
            "status": "added" if current else "removed",
            "commit": sha,
            "utc": timestamp,
            "scope": "data",
            "type": type_name,
            "method": method,
            "data": data_values,
            "issue": (
                current_index["data_quarantine_issues"].get(target)
                if current
                else parent_index["data_quarantine_issues"].get(target)
            ),
        })
    cached_history["data"][target] = events
    return events


def target_quarantine_transitions(
    root,
    project_root,
    scope,
    type_name,
    method,
    data_values,
    history_ref,
    history_cache,
    source_cache,
    content_cache,
    assembly_state_cache,
):
    root = pathlib.Path(root)
    relative_project_root = str(
        pathlib.Path(project_root).relative_to(root)
    ).replace(os.sep, "/")
    if relative_project_root not in history_cache:
        history = project_quarantine_history(root, relative_project_root, history_ref)
        history_cache[relative_project_root] = (
            history.stdout.splitlines()
            if history.returncode == 0 else None
        )
    history = history_cache[relative_project_root]
    if history is None:
        return [{"status": "ambiguous"}]

    # Proxy scopes preserve cross-scope history before and after this target's
    # own attribute, but cannot create transitions while it remains present.
    def target_state(source, assembly, commit):
        if source["status"] != "exact" or assembly["status"] != "exact":
            return None
        if scope == "assembly":
            proxies = {
                ("type", item)
                for item in source["type_quarantines"]
            }
            proxies.update(
                ("method", item[0], item[1])
                for item in source["method_quarantines"]
            )
            proxies.update(
                ("data", item[0], item[1], item[2])
                for item in source["data_quarantines"]
            )
            return assembly["quarantined"], frozenset(proxies)
        type_quarantined = type_name in source["type_quarantines"]
        if scope == "type":
            proxies = {
                ("method", item[0], item[1])
                for item in source["method_quarantines"]
                if item[0] == type_name
            }
            proxies.update(
                ("data", item[0], item[1], item[2])
                for item in source["data_quarantines"]
                if item[0] == type_name
            )
            if proxies or type_quarantined:
                if assembly["quarantined"]:
                    proxies.add(("assembly",))
            elif assembly["quarantined"]:
                full_source = historical_project_source_index(
                    root,
                    relative_project_root,
                    commit,
                    source_cache,
                    content_cache,
                )
                if full_source["status"] != "exact":
                    return None
                if type_name in full_source["types"]:
                    proxies.add(("assembly",))
            return type_quarantined, frozenset(proxies)
        method_quarantined = (
            type_name,
            method,
        ) in source["method_quarantines"]
        data_quarantined = (
            type_name,
            method,
            data_values,
        ) in source["data_quarantines"] if scope == "data" else False
        proxies = set()
        if type_quarantined:
            proxies.add(("type", type_name))
        if scope == "data" and method_quarantined:
            proxies.add(("method", type_name, method))
        if data_quarantined or method_quarantined or type_quarantined:
            if assembly["quarantined"]:
                proxies.add(("assembly",))
        elif assembly["quarantined"]:
            full_source = historical_project_source_index(
                root,
                relative_project_root,
                commit,
                source_cache,
                content_cache,
            )
            if full_source["status"] != "exact":
                return None
            if (type_name, method) in full_source["methods"]:
                proxies.add(("assembly",))
        return (
            data_quarantined if scope == "data" else method_quarantined,
            frozenset(proxies),
        )

    events = []
    for line in history:
        sha, parent_values, timestamp = line.split("\t", 2)
        parent = parent_values.split()[0] if parent_values else None
        current_source = historical_project_source_index(
            root,
            relative_project_root,
            sha,
            source_cache,
            content_cache,
            quarantine_only=True,
        )
        current_assembly = historical_assembly_state(
            root,
            relative_project_root,
            sha,
            assembly_state_cache,
        )
        if parent is None:
            parent_source = {
                "status": "exact",
                "types": set(),
                "methods": {},
                "type_quarantines": set(),
                "method_quarantines": set(),
                "data_quarantines": set(),
            }
            parent_assembly = {
                "status": "exact",
                "quarantined": False,
            }
        else:
            parent_source = historical_project_source_index(
                root,
                relative_project_root,
                parent,
                source_cache,
                content_cache,
                quarantine_only=True,
            )
            parent_assembly = historical_assembly_state(
                root,
                relative_project_root,
                parent,
                assembly_state_cache,
            )
        current_state = target_state(current_source, current_assembly, sha)
        previous_state = (
            (False, frozenset())
            if parent is None
            else target_state(parent_source, parent_assembly, parent)
        )
        if current_state is None or previous_state is None:
            return [{
                "status": "ambiguous",
                "commit": sha,
                "utc": timestamp,
            }]
        current_own, current_proxies = current_state
        previous_own, previous_proxies = previous_state
        if current_own and previous_own:
            continue
        if (
            current_own == previous_own
            and current_proxies == previous_proxies
        ):
            continue
        current_covered = current_own or bool(current_proxies)
        previous_covered = previous_own or bool(previous_proxies)
        identity_missing = (
            scope != "assembly"
            and (
                type_name not in parent_source["types"]
                or (
                    scope in ("method", "data")
                    and (type_name, method) not in parent_source["methods"]
                )
            )
        )
        if current_covered and not previous_covered and identity_missing:
            full_parent_source = (
                {
                    "status": "exact",
                    "types": set(),
                }
                if parent is None
                else historical_project_source_index(
                    root,
                    relative_project_root,
                    parent,
                    source_cache,
                    content_cache,
                )
            )
            status = (
                "added"
                if (
                    full_parent_source["status"] == "exact"
                    and type_name in full_parent_source["types"]
                    and (
                        scope not in ("method", "data")
                        or (type_name, method) in full_parent_source["methods"]
                    )
                )
                else "ambiguous"
            )
        elif previous_own and not current_own:
            status = "removed"
        elif current_own and not previous_own:
            status = (
                "removed"
                if previous_proxies - current_proxies
                else "added"
            )
        else:
            added = current_proxies - previous_proxies
            removed = previous_proxies - current_proxies
            if added and removed:
                status = (
                    "removed"
                    if scope in ("type", "assembly")
                    else "modified"
                )
            elif added:
                status = "added"
            elif removed:
                status = "removed"
            else:
                status = "ambiguous"
        events.append({
            "status": status,
            "commit": sha,
            "utc": timestamp,
        })
    return events


def type_quarantine_transitions(
    root,
    project_root,
    type_name,
    history_ref,
    source_cache,
    content_cache,
):
    root = pathlib.Path(root)
    relative_project_root = str(
        pathlib.Path(project_root).relative_to(root)
    ).replace(os.sep, "/")
    history = project_quarantine_history(root, relative_project_root, history_ref)
    if history.returncode != 0:
        return [{"status": "ambiguous"}]

    events = []
    for line in history.stdout.splitlines():
        sha, parent_values, timestamp = line.split("\t", 2)
        parent = parent_values.split()[0] if parent_values else None
        current_index = historical_project_source_index(
            root,
            relative_project_root,
            sha,
            source_cache,
            content_cache,
            quarantine_only=True,
        )
        if parent is None:
            parent_index = {
                "status": "exact",
                "type_quarantines": set(),
            }
        else:
            parent_index = historical_project_source_index(
                root,
                relative_project_root,
                parent,
                source_cache,
                content_cache,
                quarantine_only=True,
            )
        if (
            current_index["status"] != "exact"
            or parent_index["status"] != "exact"
        ):
            return [{
                "status": "ambiguous",
                "commit": sha,
                "utc": timestamp,
            }]
        current = type_name in current_index["type_quarantines"]
        previous = type_name in parent_index["type_quarantines"]
        if current == previous:
            continue
        events.append({
            "status": "added" if current else "removed",
            "commit": sha,
            "utc": timestamp,
        })
    return events


def classify_current_quarantine_history(events):
    meaningful = [event for event in events if event["status"] != "modified"]
    if not meaningful or meaningful[0]["status"] != "added":
        return "ambiguous"
    for event in meaningful[1:]:
        if event["status"] == "ambiguous":
            return "ambiguous"
        if event["status"] == "removed":
            return "re-quarantined"
    return "first-quarantine"


def quarantine_issue(attribute):
    issues = {
        int(match.group("issue"))
        for match in QUARANTINE_ISSUE_PATTERN.finditer(attribute)
    }
    return next(iter(issues)) if len(issues) == 1 else None


def quarantine_reference(attribute):
    references = {
        match.group("reference")
        for match in QUARANTINE_REFERENCE_PATTERN.finditer(attribute)
    }
    return next(iter(references)) if len(references) == 1 else None


def unproven_quarantine_paths(source_index):
    consumers = {}

    def record(scope, declaration, data=None):
        key = (
            scope, declaration["path"], declaration.get("type"),
            declaration.get("method"), data,
        )
        consumers.setdefault(key, set()).add(declaration["project_root"])

    for assembly in source_index["assemblies"]:
        record("assembly", assembly)
    for declarations in source_index["types"].values():
        for declaration in declarations:
            if declaration["quarantined"]:
                record("type", declaration)
    for declarations in source_index["methods"].values():
        for declaration in declarations:
            if declaration["method_quarantined"]:
                record("method", declaration)
            for attribute in declaration["data_quarantines"]:
                record("data", declaration, attribute["values"])
    return set(source_index.get("unresolved_sources", {})) | {
        key[1] for key, projects in consumers.items() if len(projects) > 1
    }


def current_quarantine_targets(source_index):
    targets = []
    seen = set()
    for declarations in source_index["methods"].values():
        for declaration in declarations:
            if declaration["method_quarantined"]:
                key = (
                    "method",
                    declaration["path"],
                    declaration["type"],
                    declaration["method"],
                )
                if key not in seen:
                    seen.add(key)
                    targets.append({
                        "scope": "method",
                        "path": declaration["path"],
                        "project_root": declaration["project_root"],
                        "type": declaration["type"],
                        "method": declaration["method"],
                        "attribute_lines": declaration["attribute_lines"],
                        "reference": quarantine_reference(
                            declaration["quarantine_attribute"]
                        ),
                        "operating_systems": list(
                            declaration["method_operating_systems"] or ()
                        ),
                    })
            for data_attribute in declaration["data_quarantines"]:
                data_key = (
                    "data",
                    declaration["path"],
                    declaration["type"],
                    declaration["method"],
                    data_attribute["values"],
                )
                if data_key in seen:
                    continue
                seen.add(data_key)
                targets.append({
                    "scope": "data",
                    "path": declaration["path"],
                    "project_root": declaration["project_root"],
                    "type": declaration["type"],
                    "method": declaration["method"],
                    "data": data_attribute["data"],
                    "attribute_lines": data_attribute["attribute_lines"],
                    "operating_systems": list(
                        data_attribute["operating_system_values"] or ()
                    ),
                    "reference": quarantine_reference(
                        data_attribute["attribute"]
                    ),
                })
    for declarations in source_index["types"].values():
        for declaration in declarations:
            if not declaration["quarantined"]:
                continue
            key = ("type", declaration["path"], declaration["type"], None)
            if key in seen:
                continue
            seen.add(key)
            targets.append({
                "scope": "type",
                "path": declaration["path"],
                "project_root": declaration["project_root"],
                "type": declaration["type"],
                "method": None,
                "attribute_lines": declaration["attribute_lines"],
                "reference": quarantine_reference(
                    declaration["quarantine_attribute"]
                ),
            })
    for assembly in source_index["assemblies"]:
        key = ("assembly", assembly["path"], None, None)
        if key in seen:
            continue
        seen.add(key)
        targets.append({
            "scope": "assembly",
            "path": assembly["path"],
            "project_root": assembly["project_root"],
            "type": None,
            "method": None,
            "attribute_lines": assembly["attribute_lines"],
            "reference": quarantine_reference(
                assembly["quarantine_attribute"]
            ),
        })
    ambiguous_paths = unproven_quarantine_paths(source_index)
    for target in targets:
        if target["path"] in ambiguous_paths:
            target["source_ambiguous"] = True
    return targets


def collect_requarantine_history(
    root,
    history_ref,
    repository=None,
    ref=None,
    commit=None,
):
    root = pathlib.Path(root)
    source_index = build_source_index(root)
    targets = []
    seen = set()
    project_history_cache = {}
    target_history_cache = {}
    source_cache = {}
    content_cache = {}
    assembly_state_cache = {}

    for declarations in source_index["methods"].values():
        for declaration in declarations:
            if declaration["method_quarantined"]:
                key = (
                    "method",
                    declaration["path"],
                    declaration["type"],
                    declaration["method"],
                )
                if key not in seen:
                    seen.add(key)
                    issue = quarantine_issue(
                        declaration["quarantine_attribute"]
                    )
                    history_complete = project_history_is_complete(
                        root,
                        declaration["project_root"],
                        [declaration["path"]],
                        history_ref,
                        project_history_cache,
                    )
                    events = (
                        target_quarantine_transitions(
                            root,
                            declaration["project_root"],
                            "method",
                            declaration["type"],
                            declaration["method"],
                            None,
                            history_ref,
                            target_history_cache,
                            source_cache,
                            content_cache,
                            assembly_state_cache,
                        )
                        if history_complete else [{"status": "ambiguous"}]
                    )
                    if (
                        target_identity_rename_detected(
                            root,
                            declaration["path"],
                            declaration["type"],
                            declaration["method"],
                            history_ref,
                        )
                    ):
                        events = [{"status": "ambiguous"}]
                    targets.append({
                        "scope": "method",
                        "path": declaration["path"],
                        "type": declaration["type"],
                        "method": declaration["method"],
                        "issue": issue,
                        "introduced_utc": next((
                            event.get("utc") for event in events
                            if event["status"] == "added"
                        ), None),
                        "status": (
                            classify_current_quarantine_history(events)
                            if issue is not None else "ambiguous"
                        ),
                    })
            for data_attribute in declaration["data_quarantines"]:
                key = (
                    "data",
                    declaration["path"],
                    declaration["type"],
                    declaration["method"],
                    data_attribute["values"],
                )
                if key in seen:
                    continue
                seen.add(key)
                issue = quarantine_issue(data_attribute["attribute"])
                history_complete = project_history_is_complete(
                    root,
                    declaration["project_root"],
                    [declaration["path"]],
                    history_ref,
                    project_history_cache,
                )
                events = (
                    target_quarantine_transitions(
                        root,
                        declaration["project_root"],
                        "data",
                        declaration["type"],
                        declaration["method"],
                        data_attribute["values"],
                        history_ref,
                        target_history_cache,
                        source_cache,
                        content_cache,
                        assembly_state_cache,
                    )
                    if history_complete else [{"status": "ambiguous"}]
                )
                if (
                    target_identity_rename_detected(
                        root,
                        declaration["path"],
                        declaration["type"],
                        declaration["method"],
                        history_ref,
                    )
                ):
                    events = [{"status": "ambiguous"}]
                targets.append({
                    "scope": "data",
                    "path": declaration["path"],
                    "type": declaration["type"],
                    "method": declaration["method"],
                    "data": data_attribute["data"],
                    "issue": issue,
                    "introduced_utc": next((
                        event.get("utc") for event in events
                        if event["status"] == "added"
                    ), None),
                    "status": (
                        classify_current_quarantine_history(events)
                        if issue is not None else "ambiguous"
                    ),
                })

    for declarations in source_index["types"].values():
        for declaration in declarations:
            if not declaration["quarantined"]:
                continue
            key = ("type", declaration["path"], declaration["type"])
            if key in seen:
                continue
            seen.add(key)
            issue = quarantine_issue(declaration["quarantine_attribute"])
            history_complete = project_history_is_complete(
                root,
                declaration["project_root"],
                [declaration["path"]],
                history_ref,
                project_history_cache,
            )
            events = (
                target_quarantine_transitions(
                    root,
                    declaration["project_root"],
                    "type",
                    declaration["type"],
                    None,
                    None,
                    history_ref,
                    target_history_cache,
                    source_cache,
                    content_cache,
                    assembly_state_cache,
                )
                if history_complete else [{"status": "ambiguous"}]
            )
            if target_identity_rename_detected(
                root,
                declaration["path"],
                declaration["type"],
                None,
                history_ref,
            ) or namespace_rename_detected(
                root,
                declaration["path"],
                declaration["type"],
                history_ref,
            ):
                events = [{"status": "ambiguous"}]
            targets.append({
                "scope": "type",
                "path": declaration["path"],
                "type": declaration["type"],
                "method": None,
                "issue": issue,
                "introduced_utc": next((
                    event.get("utc") for event in events
                    if event["status"] == "added"
                ), None),
                "status": (
                    classify_current_quarantine_history(events)
                    if issue is not None else "ambiguous"
                ),
            })

    assemblies_by_project = {}
    for assembly in source_index["assemblies"]:
        assemblies_by_project.setdefault(
            assembly["project_root"],
            [],
        ).append(assembly)
    for assembly in source_index["assemblies"]:
        key = ("assembly", assembly["path"], assembly["issue"])
        if key in seen:
            continue
        seen.add(key)
        history_complete = project_history_is_complete(
            root,
            assembly["project_root"],
            [assembly["path"]],
            history_ref,
            project_history_cache,
        )
        events = (
            target_quarantine_transitions(
                root,
                assembly["project_root"],
                "assembly",
                None,
                None,
                None,
                history_ref,
                target_history_cache,
                source_cache,
                content_cache,
                assembly_state_cache,
            )
            if history_complete else [{"status": "ambiguous"}]
        )
        targets.append({
            "scope": "assembly",
            "path": assembly["path"],
            "issue": assembly["issue"],
            "introduced_utc": next((
                event.get("utc") for event in events
                if event["status"] == "added"
            ), None),
            "type": None,
            "method": None,
            "status": (
                classify_current_quarantine_history(events)
                if (
                    assembly["issue"] is not None
                    and len(assemblies_by_project[assembly["project_root"]]) == 1
                )
                else "ambiguous"
            ),
        })

    ambiguous_paths = unproven_quarantine_paths(source_index)
    for target in targets:
        if target["path"] in ambiguous_paths:
            target["status"] = "ambiguous"
            target["introduced_utc"] = None

    return {
        "schema_version": 1,
        "repository": repository,
        "ref": ref,
        "commit": commit,
        "history_ref": history_ref,
        "history_commit": git(root, "rev-parse", "--verify", history_ref),
        "targets": sorted(
            targets,
            key=lambda item: (
                item["path"],
                item["scope"],
                item.get("type") or "",
                item.get("method") or "",
                item.get("data") or "",
                item.get("issue") or 0,
            ),
        ),
    }


def member_snapshot(text, clean, match):
    stack = []
    body = expression = False
    for index in range(match.end() - 1, len(clean)):
        character = clean[index]
        if not stack and clean.startswith("=>", index):
            expression = True
        if character in "([{":
            if character == "{" and not stack and not expression:
                body = True
            stack.append(character)
        elif character in ")]}":
            if not stack or stack.pop() != {")": "(", "]": "[", "}": "{"}[character]:
                return None
            if body and not stack:
                break
        elif character == ";" and not stack:
            break
    else:
        return None
    attributes = attribute_block(text.splitlines(), clean.count("\n", 0, match.start()))
    return attributes, text[match.start():index + 1]


def target_snapshot(text, type_name, method, dependencies=(), test_methods=()):
    clean = sanitize_csharp(text)
    namespace = re.search(r"(?m)^\s*namespace\s+([A-Za-z_][A-Za-z0-9_.]*)\s*;", clean)
    namespace = namespace[1] if namespace else None
    ranges = declaration_ranges(clean)
    type_ranges = [
        entry for entry in ranges
        if entry[2] == "type"
        and full_type_name(ranges, entry[4], namespace, declared_type=entry[3]) == type_name
    ]
    headers = tuple(
        (
            attribute_block(text.splitlines(), clean.count("\n", 0, entry[4])),
            text[entry[4]:entry[0] + 1],
        )
        for entry in type_ranges
    )
    if not headers:
        return None
    methods = [
        match for match in METHOD_PATTERN.finditer(clean)
        if full_type_name(ranges, match.start(), namespace) == type_name
    ]
    selected = [match for match in methods if match["method"] == method] if method else []
    if method and len(selected) != 1:
        return None
    constructor = re.compile(
        rf"(?m)^[ \t]*(?:(?:public|internal|protected|private|static)\s+)*"
        rf"{re.escape(type_name.rsplit('.', 1)[-1])}\s*\("
    )
    constructors = [
        match for match in constructor.finditer(clean)
        if full_type_name(ranges, match.start(), namespace) == type_name
    ]
    members = {}
    spans = []
    line_offsets = [0, *(match.end() for match in re.finditer("\n", text))]
    for match in [*methods, *constructors]:
        fragment = member_snapshot(text, clean, match)
        if fragment is None:
            return None
        members[match.start()] = fragment
        line = clean.count("\n", 0, match.start())
        _, attributes = attribute_block(text.splitlines(), line, include_locations=True)
        start_line = min(
            (number for numbers in attributes.values() for number in numbers),
            default=line + 1,
        )
        spans.append((line_offsets[start_line - 1], match.start() + len(fragment[1])))
    state = []
    for opening, closing, *_ in type_ranges:
        cursor = opening + 1
        for start, end in sorted(spans):
            if opening < start < closing:
                if start < cursor or end > closing:
                    return None
                if (fragment := text[cursor:start].strip()) and sanitize_csharp(fragment).strip():
                    state.append(fragment)
                cursor = end
        if (fragment := text[cursor:closing].strip()) and sanitize_csharp(fragment).strip():
            state.append(fragment)
    setup = []
    for match in methods:
        attributes, fragment = members[match.start()]
        test = match["method"] in test_methods or re.search(
            r"\[\s*(?:global::)?(?:\w+\.)*"
            r"(?:Fact|Theory|ConditionalFact|ConditionalTheory)(?:Attribute)?\b",
            attributes,
        )
        if (
            match["method"] in ("InitializeAsync", "Dispose", "DisposeAsync")
            or (
                not test
                and (
                    attributes
                    or re.search(r"\b(?:virtual|override)\b", clean[match.start():match.end()])
                )
            )
        ):
            setup.append(match)
    references = set(dependencies)
    references.update(re.findall(r"\b[A-Za-z_]\w*\b", "\n".join(state)))
    pending = [
        *selected, *constructors, *setup,
        *(match for match in methods if match["method"] in references),
    ]
    fragments = []
    seen = set()
    while pending:
        match = pending.pop(0)
        if match.start() in seen:
            continue
        seen.add(match.start())
        fragment = members[match.start()]
        fragments.append(fragment)
        references = set(re.findall(r"\b[A-Za-z_]\w*\b", "\n".join(fragment)))
        pending.extend(candidate for candidate in methods if candidate["method"] in references)
    return headers, tuple(fragments), tuple(state)


def latest_target_change(root, location, history_ref):
    newer = None
    snapshot = None
    meaningful = False
    for commit, path in file_lineage(root, location["path"], history_ref):
        text = git(root, "show", f"{commit}:{path}")
        project_root = str(pathlib.Path(location["project_root"]).relative_to(root))
        text = contextual_source(root, path, text, project_root, commit)
        older_snapshot = (
            target_snapshot(
                text, location["type"], location["method"], location.get("dependencies", ()),
                location.get("test_methods", ()),
            )
            if text and not location.get("whole_file") else None
        )
        if text and older_snapshot is None:
            older_snapshot = ("whole-file", text)
        elif older_snapshot and location.get("setup_only") and all(
            not attributes.strip() and re.fullmatch(r"\s*class\s+\w+\s*\{\s*", header)
            for attributes, header in older_snapshot[0]
        ):
            older_snapshot = ((), *older_snapshot[1:])
        meaningful |= bool(older_snapshot and any(older_snapshot))
        if newer is not None and older_snapshot != snapshot:
            break
        newer = commit
        snapshot = older_snapshot
    if newer is None:
        raise ValueError(f"No source history for {location['path']}")
    if location.get("setup_only") and not meaningful:
        return None
    return {
        "utc": git(root, "show", "-s", "--format=%cI", newer),
        "reason": "latest-test-file-change",
        "commit": newer,
    }


def first_parent_order(root, history_ref):
    history_ref = git(root, "rev-parse", history_ref)
    key = (str(root), history_ref)
    if key not in FIRST_PARENT_ORDER_CACHE:
        FIRST_PARENT_ORDER_CACHE[key] = {
            commit: index
            for index, commit in enumerate(
                git(root, "rev-list", "--first-parent", history_ref).splitlines()
            )
        }
    return FIRST_PARENT_ORDER_CACHE[key]


def newest_history_item(items, history_order):
    return min(items, key=lambda item: history_order[item["commit"]])


def project_history_is_complete(
    root,
    project_root,
    target_paths,
    history_ref,
    cache,
):
    root = pathlib.Path(root)
    relative_project_root = str(
        pathlib.Path(project_root).relative_to(root)
    ).replace(os.sep, "/")
    cache_key = (relative_project_root, tuple(sorted(target_paths)))
    if cache_key in cache:
        return cache[cache_key]

    project_cache_key = (relative_project_root, None)
    if project_cache_key not in cache:
        lineage = project_lineage(root, relative_project_root, history_ref)
        project_metadata = None
        if lineage:
            creation = lineage["locations"][-1][0]
            if creation in lineage["order"]:
                project_metadata = (creation, lineage["order"])
        cache[project_cache_key] = project_metadata
    project_metadata = cache[project_cache_key]
    if project_metadata is None:
        cache[cache_key] = False
        return False
    project_creation, history_order = project_metadata

    for target_path in target_paths:
        linked_target = (
            pathlib.PurePosixPath(relative_project_root)
            not in pathlib.PurePosixPath(target_path).parents
            and project_includes(
                root, relative_project_root,
                project_context(root, relative_project_root, history_ref),
                target_path,
            )
        )
        history_paths = project_history_paths(root, relative_project_root, history_ref)
        target_history = file_lineage(root, target_path, history_ref)
        commits = [sha for sha, _ in target_history]
        historical_target_paths = [path for _, path in target_history]
        if (
            not commits
            or commits[-1] not in history_order
            or (
                not linked_target
                and history_order[commits[-1]] > history_order[project_creation]
            )
            or any(
                not any(
                    pathlib.PurePosixPath(path) == pathlib.PurePosixPath(scope)
                    or pathlib.PurePosixPath(scope) in pathlib.PurePosixPath(path).parents
                    for scope in history_paths
                )
                for path in historical_target_paths
            )
        ):
            cache[cache_key] = False
            return False

    cache[cache_key] = True
    return True


def latest_closed_attempt(closed_prs, test_name):
    candidates = []
    for pr in closed_prs:
        haystack = f"{pr.get('title', '')}\n{pr.get('body', '')}"
        if test_name not in haystack:
            continue
        timestamps = []
        if pr.get("trusted_closed") and pr.get("closed_at"):
            timestamps.append((pr["closed_at"], "trusted-closed-quarantine-attempt"))
        if pr.get("quarantine_label_added_at"):
            timestamps.append((pr["quarantine_label_added_at"], "quarantine-suppression-label"))
        for timestamp, reason in timestamps:
            candidates.append({
                "utc": timestamp,
                "reason": reason,
                "pull_request": pr.get("number"),
            })
    return max(candidates, key=lambda item: parse_utc(item["utc"]), default=None)


def github_changed_paths(items):
    files = set()
    for item in items:
        files.add(item["filename"])
        if item.get("previous_filename"):
            files.add(item["previous_filename"])
    return files


def github_pr_files(repository, pr_number, token):
    if not token:
        raise ValueError("A GitHub token is required to inspect pull request files")

    url = f"https://api.github.com/repos/{repository}/pulls/{pr_number}/files?per_page=100"
    files = set()
    while url:
        request = urllib.request.Request(
            url,
            headers={
                "Authorization": f"Bearer {token}",
                "Accept": "application/vnd.github+json",
                "User-Agent": "aspnetcore-test-quarantine",
            },
        )
        with urllib.request.urlopen(request, timeout=30) as response:
            files.update(github_changed_paths(json.load(response)))
            link = response.headers.get("Link", "")
        url = None
        for part in link.split(","):
            if 'rel="next"' in part:
                url = part.split("<", 1)[1].split(">", 1)[0]
                break
    return files


def github_commit_contains(repository, ancestor, descendant, token):
    if not token:
        raise ValueError("A GitHub token is required to compare build commits")

    comparison = (
        f"https://api.github.com/repos/{repository}/compare/"
        f"{urllib.parse.quote(ancestor, safe='')}..."
        f"{urllib.parse.quote(descendant, safe='')}"
    )
    status = None
    last_error = None
    for attempt in range(3):
        request = urllib.request.Request(
            comparison,
            headers={
                "Authorization": f"Bearer {token}",
                "Accept": "application/vnd.github+json",
                "User-Agent": "aspnetcore-test-quarantine",
            },
        )
        try:
            with urllib.request.urlopen(request, timeout=30) as response:
                status = json.load(response).get("status")
            break
        except urllib.error.HTTPError as error:
            if error.code in (404, 422):
                raise ValueError(
                    f"GitHub could not compare {ancestor} to {descendant}"
                ) from error
            if error.code != 403 and error.code < 500:
                raise
            last_error = error
        except OSError as error:
            last_error = error
        time.sleep(2 * (attempt + 1))
    if status is None:
        raise last_error or ValueError("GitHub comparison returned no status")
    if status in ("ahead", "identical"):
        return True
    if status in ("behind", "diverged"):
        return False
    raise ValueError(f"Unexpected GitHub comparison status: {status!r}")


def github_issue_exists(repository, issue, token):
    if not token:
        raise ValueError("A GitHub token is required to verify tracking issues")
    request = urllib.request.Request(
        f"https://api.github.com/repos/{repository}/issues/{issue}",
        headers={
            "Authorization": f"Bearer {token}",
            "Accept": "application/vnd.github+json",
            "User-Agent": "aspnetcore-test-quarantine",
        },
    )
    for attempt in range(3):
        try:
            with urllib.request.urlopen(request, timeout=30) as response:
                data = json.load(response)
            return (
                data.get("number") == issue
                and data.get("url") == f"https://api.github.com/repos/{repository}/issues/{issue}"
                and "pull_request" not in data
                and data.get("state") in ("open", "closed")
            )
        except urllib.error.HTTPError as error:
            if error.code == 404:
                return False
            if attempt == 2 or error.code not in (403, 429) and error.code < 500:
                raise
        except OSError:
            if attempt == 2:
                raise
        time.sleep(2 * (attempt + 1))


def commit_contains(root, repository, ancestor, descendant, token):
    if not ancestor or not descendant:
        raise ValueError("Both ancestor and descendant commits are required")

    local = git_result(root, "merge-base", "--is-ancestor", ancestor, descendant)
    if local.returncode == 0:
        return True
    descendant_exists = git_result(
        root,
        "cat-file",
        "-e",
        f"{descendant}^{{commit}}",
    ).returncode == 0
    if local.returncode == 1 and descendant_exists:
        return False
    return github_commit_contains(repository, ancestor, descendant, token)


def source_c_failure_records(source_c):
    records = {}
    for item in source_c:
        build_id = item.get("build")
        if not isinstance(build_id, int):
            continue
        for match in SOURCE_C_FAILURE_PATTERN.finditer(item.get("fail_blocks", "")):
            test_name = match.group("test").strip()
            if not test_name or test_name.endswith(WORK_ITEM_SUFFIX):
                continue
            record = records.setdefault(test_name, {"builds": []})
            if build_id not in record["builds"]:
                record["builds"].append(build_id)
            record.setdefault("queues", {}).setdefault(str(build_id), []).append(
                item.get("queue")
            )
    return records


def quarantine_operating_systems(record_a, record_b, record_c, builds):
    by_build = {}
    for record in (record_a, record_b, record_c):
        if not record:
            continue
        for build in record.get("builds", []):
            queues = record.get("queues", {}).get(str(build))
            operating_systems = {
                operating_system_from_queue(queue) for queue in (queues or [None])
            }
            by_build.setdefault(build, set()).update(operating_systems)

    resolved = set()
    for build in builds:
        operating_systems = by_build.get(build)
        if operating_systems is None or None in operating_systems:
            return list(OPERATING_SYSTEMS)
        resolved.update(operating_systems)
    return [
        operating_system for operating_system in OPERATING_SYSTEMS
        if operating_system in resolved
    ]


def collect(
    part1,
    part1_bytes,
    root,
    closed_prs,
    repository,
    ref,
    commit,
    pr_files_provider=None,
    commit_contains_provider=None,
    history_ref="HEAD",
    issue_exists_provider=None,
):
    root = pathlib.Path(root)
    token = os.environ.get("GH_TOKEN", "")
    pr_files_provider = pr_files_provider or (
        lambda pr: github_pr_files(repository, pr, token)
    )
    commit_contains_provider = commit_contains_provider or (
        lambda ancestor, descendant: commit_contains(
            root,
            repository,
            ancestor,
            descendant,
            token,
        )
    )
    issue_exists_provider = issue_exists_provider or (
        lambda issue: github_issue_exists(repository, issue, token)
    )
    source_index = build_source_index(root)
    history_commit = git(root, "rev-parse", "--verify", history_ref)
    history_order = first_parent_order(root, history_ref)
    builds = part1.get("builds", {})
    source_a = part1.get("source_a", {})
    source_b = part1.get("source_b", {})
    source_c = source_c_failure_records(part1.get("source_c", []))
    test_names = sorted(set(source_a) | set(source_b) | set(source_c))
    receipts = {}
    pr_files_cache = {}
    ancestry_cache = {}
    issue_cache = {}
    optional_issue_cache = {}
    project_history_cache = {}
    assembly_history_cache = {}
    method_history_cache = {}
    type_history_cache = {}
    historical_source_cache = {}
    historical_content_cache = {}

    for test_name in test_names:
        reasons = []
        record_a = source_a.get(test_name)
        record_b = source_b.get(test_name)
        record_c = source_c.get(test_name)
        raw_builds = sorted({
            *([] if not record_a else record_a.get("builds", [])),
            *([] if not record_b else record_b.get("builds", [])),
            *([] if not record_c else record_c.get("builds", [])),
        })
        receipt = {
            "status": "unproven",
            "originating_case": "work-item" if test_name.endswith(WORK_ITEM_SUFFIX) else "unknown",
            "source_resolution": {"status": "not-attempted"},
            "current_quarantine_state": "unknown",
            "latest_quarantine_transition": "unknown",
            "is_consistent_regression": False if not record_a else record_a.get("is_consistent_regression"),
            "raw_failure_builds": raw_builds,
            "excluded_builds": [],
            "cutoff": None,
            "required_ancestor": None,
            "ancestry_verified_builds": [],
            "eligible_failure_builds": [],
            "case_b_eligible": False,
            "case_b_issue": None,
            "case_b_issue_verified": False,
            "case_b_verified_issues": [],
            "quarantine_operating_systems": None,
            "evidence": None,
            "reasons": reasons,
        }
        receipts[test_name] = receipt
        if test_name.endswith(WORK_ITEM_SUFFIX):
            receipt["status"] = "ineligible"
            reasons.append("work-item-record")
            continue

        source = resolve_source(root, test_name, source_index)
        receipt["source_resolution"] = source
        if source["status"] != "exact":
            reasons.append(f"source-{source['status']}")
            continue
        if not project_history_is_complete(
            root,
            source["project_root"],
            [location["path"] for location in source["freshness_locations"]],
            history_ref,
            project_history_cache,
        ):
            reasons.append("project-history-incomplete")
            continue
        if any(
            (
                target_identity_rename_detected(
                    root,
                    location["path"],
                    location["type"],
                    location["method"],
                    history_ref,
                )
                or (
                    location["method"] is None
                    and namespace_rename_detected(
                        root,
                        location["path"],
                        location["type"],
                        history_ref,
                    )
                )
            )
            for location in source["history_locations"]
        ):
            reasons.append("target-identity-rename-ambiguous")
            continue
        if source["assembly_quarantine_ambiguous"]:
            reasons.append("current-assembly-association-ambiguous")
            continue

        quarantined = (
            source["method_quarantined"]
            or source["data_quarantine"] is not None
            or source["type_quarantined"]
            or source["assembly_quarantined"]
        )
        receipt["current_quarantine_state"] = (
            "quarantined" if quarantined else "not-quarantined"
        )
        transitions = []
        target_history_issues = set()
        for location in source["history_locations"]:
            if location["method"] is None:
                continue
            events = method_quarantine_transitions(
                root,
                location["project_root"],
                location["type"],
                location["method"],
                history_ref,
                method_history_cache,
                historical_source_cache,
                historical_content_cache,
            )
            target_history_issues.update(quarantine_event_issues(events))
            transitions.append(events[0] if events else {"status": "none"})
        data_target = (
            source["data_quarantine"]
            or source["matching_inline_data"]
        )
        if data_target is not None:
            events = data_quarantine_transitions(
                root,
                source["project_root"],
                source["declaring_type"],
                source["method"],
                data_target["values"],
                history_ref,
                method_history_cache,
                historical_source_cache,
                historical_content_cache,
            )
            target_history_issues.update(quarantine_event_issues(events))
            transitions.append(
                events[0] if events else {"status": "none"}
            )
        known_transitions = [
            item for item in transitions
            if item["status"] in ("added", "removed") and item.get("commit") in history_order
        ]
        latest_known = (
            newest_history_item(known_transitions, history_order)
            if known_transitions else {}
        )
        type_history_stop = (
            latest_known["commit"]
            if not quarantined and latest_known.get("status") == "removed"
            else None
        )
        transitions.append(type_quarantine_transition(
            root,
            source["assembly_project_root"],
            test_name,
            history_ref,
            type_history_cache,
            historical_source_cache,
            historical_content_cache,
            stop_commit=type_history_stop,
        ))
        transitions.append(assembly_quarantine_transition(
            root,
            source["assembly_project_root"],
            test_name,
            history_ref,
            assembly_history_cache,
            historical_source_cache,
            historical_content_cache,
        ))
        if any(item["status"] == "ambiguous" for item in transitions):
            transition = {"status": "ambiguous"}
        else:
            changed_transitions = [
                item for item in transitions
                if item["status"] in ("added", "removed") and item.get("utc")
            ]
            transition = newest_history_item(
                changed_transitions,
                history_order,
            ) if changed_transitions else {"status": "none"}
        receipt["latest_quarantine_transition"] = transition["status"]
        if transition["status"] == "ambiguous":
            reasons.append("quarantine-history-ambiguous")
            continue
        if quarantined:
            receipt["status"] = "ineligible"
            receipt["originating_case"] = "already-quarantined"
            reasons.append("currently-quarantined")
            continue
        case_b = transition["status"] == "removed"
        if case_b:
            receipt["case_b_issue"] = transition.get("issue")
            if not isinstance(receipt["case_b_issue"], int):
                receipt["status"] = "ineligible"
                reasons.append("original-quarantine-issue-unproven")
                continue
            receipt["originating_case"] = "case-b"
            reasons.append("latest-quarantine-transition-removed")
        elif transition["status"] != "none":
            reasons.append(f"quarantine-history-{transition['status']}")
            continue
        else:
            receipt["originating_case"] = "case-a"
        history_cutoffs = []
        freshness_locations = []
        for location in source["freshness_locations"]:
            cutoff = latest_target_change(root, location, history_ref)
            if cutoff is not None:
                history_cutoffs.append(cutoff)
                freshness_locations.append(location)
        source["freshness_locations"] = freshness_locations
        if case_b:
            history_cutoffs.insert(0, {
                "utc": transition["utc"],
                "reason": "latest-quarantine-transition",
                "commit": transition["commit"],
            })
        history_cutoff = newest_history_item(history_cutoffs, history_order)

        cutoffs = [history_cutoff]
        prior_attempt = latest_closed_attempt(closed_prs, test_name)
        if prior_attempt:
            cutoffs.append(prior_attempt)
        receipt["cutoff"] = max(cutoffs, key=lambda item: parse_utc(item["utc"]))
        cutoff_utc = parse_utc(receipt["cutoff"]["utc"])
        required_ancestor = history_cutoff["commit"]
        receipt["required_ancestor"] = required_ancestor

        included = set()
        for build_id in raw_builds:
            metadata = builds.get(str(build_id))
            if not metadata or not parse_utc(metadata.get("startedUtc")):
                receipt["excluded_builds"].append({
                    "build": build_id,
                    "reason": "missing-build-metadata",
                })
                continue
            if parse_utc(metadata["startedUtc"]) <= cutoff_utc:
                receipt["excluded_builds"].append({
                    "build": build_id,
                    "reason": "not-after-cutoff",
                })
                continue
            source_version = metadata.get("sourceVersion")
            if not source_version:
                receipt["excluded_builds"].append({
                    "build": build_id,
                    "reason": "missing-source-version",
                })
                continue
            ancestry_key = (required_ancestor, source_version)
            if ancestry_key not in ancestry_cache:
                try:
                    ancestry_cache[ancestry_key] = commit_contains_provider(
                        required_ancestor,
                        source_version,
                    )
                except Exception:
                    ancestry_cache[ancestry_key] = None
            contains_cutoff = ancestry_cache[ancestry_key]
            if contains_cutoff is None:
                receipt["excluded_builds"].append({
                    "build": build_id,
                    "reason": "source-version-ancestry-unavailable",
                })
                continue
            if contains_cutoff is not True:
                receipt["excluded_builds"].append({
                    "build": build_id,
                    "reason": "source-version-before-cutoff",
                })
                continue
            receipt["ancestry_verified_builds"].append(build_id)
            pr_number = metadata.get("pr")
            if (
                record_b
                and build_id in record_b.get("builds", [])
                and not isinstance(pr_number, int)
            ):
                receipt["excluded_builds"].append({
                    "build": build_id,
                    "reason": "source-b-pr-unavailable",
                })
                continue
            if isinstance(pr_number, int):
                if pr_number not in pr_files_cache:
                    try:
                        pr_files_cache[pr_number] = pr_files_provider(pr_number)
                    except Exception:
                        pr_files_cache[pr_number] = None
                changed_files = pr_files_cache[pr_number]
                if changed_files is None:
                    receipt["excluded_builds"].append({
                        "build": build_id,
                        "reason": "source-b-files-unavailable",
                    })
                    continue
                if any(
                    location["path"] in changed_files
                    for location in source["freshness_locations"]
                ):
                    receipt["excluded_builds"].append({
                        "build": build_id,
                        "reason": "source-b-pr-changed-test-file",
                    })
                    continue
            included.add(build_id)

        receipt["eligible_failure_builds"] = sorted(included)
        receipt["quarantine_operating_systems"] = quarantine_operating_systems(
            record_a,
            record_b,
            record_c,
            included,
        )
        if case_b:
            receipt["status"] = "ineligible"
            if included:
                issue = receipt["case_b_issue"]
                if issue not in issue_cache:
                    issue_cache[issue] = issue_exists_provider(issue) is True
                receipt["case_b_issue_verified"] = issue_cache[issue]
                if receipt["case_b_issue_verified"]:
                    receipt["case_b_eligible"] = True
                    # Older issues that tracked an earlier quarantine of this
                    # exact target remain acceptable for reuse.
                    verified_issues = {issue}
                    for history_issue in sorted(target_history_issues - {issue}):
                        if history_issue in issue_cache:
                            verified = issue_cache[history_issue]
                        elif history_issue in optional_issue_cache:
                            verified = optional_issue_cache[history_issue]
                        else:
                            # Optional lookups only widen the allowlist, so a
                            # lookup error drops the issue instead of aborting.
                            try:
                                verified = (
                                    issue_exists_provider(history_issue) is True
                                )
                            except Exception:
                                verified = False
                            optional_issue_cache[history_issue] = verified
                        if verified:
                            verified_issues.add(history_issue)
                    receipt["case_b_verified_issues"] = sorted(verified_issues)
                else:
                    reasons.append("original-quarantine-issue-unverified")
            else:
                reasons.append("no-post-cutoff-failures")
            continue
        if record_a is not None and record_a.get("is_consistent_regression") is not False:
            receipt["status"] = "ineligible"
            reasons.append("consistent-regression-or-unproven")
            continue
        if len(included) < 2:
            receipt["status"] = "ineligible"
            reasons.append("fewer-than-two-post-cutoff-failures")
            continue

        receipt["status"] = "eligible"
        evidence_records = [record for record in (record_a, record_b) if record]
        evidence_candidates = []
        for record in evidence_records:
            build_id = record.get("evidence_build")
            if (
                build_id in included
                and isinstance(record.get("run_id"), int)
                and isinstance(record.get("result_id"), int)
            ):
                evidence_candidates.append({
                    "build": build_id,
                    "run_id": record["run_id"],
                    "result_id": record["result_id"],
                    "started": parse_utc(builds[str(build_id)]["startedUtc"]),
                })
        if not evidence_candidates:
            reasons.append("eligible-evidence-identity-unavailable")
            continue
        evidence = max(evidence_candidates, key=lambda item: item["started"])
        evidence.pop("started")
        receipt["evidence"] = evidence

    return {
        "schema_version": 1,
        "part1_sha256": hashlib.sha256(part1_bytes).hexdigest(),
        "repository": repository,
        "ref": ref,
        "commit": commit,
        "history_ref": history_ref,
        "history_commit": history_commit,
        "tests": receipts,
    }


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--part1", required=True)
    parser.add_argument("--closed-prs", required=True)
    parser.add_argument("--output", required=True)
    parser.add_argument("--repo-root", default=".")
    parser.add_argument("--repository", required=True)
    parser.add_argument("--ref", required=True)
    parser.add_argument("--commit", required=True)
    parser.add_argument(
        "--history-ref",
        default="refs/remotes/origin/main",
    )
    args = parser.parse_args()

    part1_bytes = pathlib.Path(args.part1).read_bytes()
    part1 = json.loads(part1_bytes)
    closed_prs = json.loads(pathlib.Path(args.closed_prs).read_text(encoding="utf-8"))
    receipt = collect(
        part1,
        part1_bytes,
        args.repo_root,
        closed_prs,
        args.repository,
        args.ref,
        args.commit,
        history_ref=args.history_ref,
    )
    pathlib.Path(args.output).write_text(
        json.dumps(receipt, separators=(",", ":"), sort_keys=True),
        encoding="utf-8",
    )
    counts = {}
    exclusion_counts = {}
    for record in receipt["tests"].values():
        counts[record["status"]] = counts.get(record["status"], 0) + 1
        for excluded in record.get("excluded_builds", []):
            reason = excluded["reason"]
            exclusion_counts[reason] = exclusion_counts.get(reason, 0) + 1
    print(f"Quarantine eligibility receipts: {counts}")
    print(f"Quarantine evidence exclusions: {exclusion_counts}")


if __name__ == "__main__":
    main()

# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

"""Fetch bounded excerpts from public Build Insights log links."""

import json
import re
from urllib.error import URLError
from urllib.parse import parse_qs, urlsplit
from urllib.request import HTTPRedirectHandler, Request, build_opener


LOG_LINES = 150
LOG_BYTES = 64 * 1024
COMMENT_CHARS = 10000
MAX_LOGS = 3
PROJECT = r"(?:public|cbb18261-c48f-4abb-8651-8cdcb5474649)"
UUID = r"[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}"
AZDO_PATH = re.compile(rf"/dnceng-public/({PROJECT})/_build/results")
HELIX_HOST = re.compile(r"helix[a-z0-9]+\.blob\.core\.windows\.net")
HELIX_PATH = re.compile(r"/(?:[a-zA-Z0-9_.()-]+/)+console\.[a-zA-Z0-9.-]+\.log")


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def identify(url):
    if not url or re.search(r"[\x00-\x20\\]", url):
        return None
    parts = urlsplit(url)
    if parts.scheme != "https" or parts.fragment:
        return None
    if HELIX_HOST.fullmatch(parts.netloc) and HELIX_PATH.fullmatch(parts.path):
        if parts.query not in ("", "helixlogtype=result"):
            return None
        if any(segment in (".", "..") for segment in parts.path.split("/")):
            return None
        return "helix", url
    if parts.netloc == "dev.azure.com" and (path := AZDO_PATH.fullmatch(parts.path)):
        query = parse_qs(parts.query, max_num_fields=16)
        builds, tasks = query.get("buildId", []), query.get("t", [])
        if query.get("view") != ["logs"] or len(builds) != 1 or len(tasks) != 1:
            return None
        build, task = builds[0], tasks[0]
        if re.fullmatch(r"[1-9][0-9]{0,9}", build) and re.fullmatch(UUID, task):
            return "azdo", f"https://dev.azure.com/dnceng-public/{path[1]}/_apis/build/builds/{build}", task
    return None


def request(url, *, method="GET", headers=None, limit=LOG_BYTES):
    req = Request(url, method=method, headers=headers or {})
    with build_opener(NoRedirect()).open(req, timeout=5) as response:
        if response.headers.get("Content-Encoding", "identity") != "identity":
            raise ValueError("Unexpected content encoding.")
        return response.status, response.headers, response.read(limit + 1)


def azure_json(url):
    _, headers, payload = request(url, headers={"Accept": "application/json"}, limit=2 * 1024 * 1024)
    if headers.get_content_type() != "application/json" or len(payload) > 2 * 1024 * 1024:
        raise ValueError("Unexpected Azure DevOps metadata response.")
    return json.loads(payload)


def fetch_excerpt(source):
    if source[0] == "helix":
        _, url = source
        _, headers, _ = request(url, method="HEAD")
        length = int(headers["Content-Length"])
        if length == 0:
            return ""
        start = max(length - LOG_BYTES, 0)
        status, headers, payload = request(url, headers={"Range": f"bytes={start}-{length - 1}"})
        if start and (status != 206 or headers.get("Content-Range") != f"bytes {start}-{length - 1}/{length}"):
            raise ValueError("Helix did not return the requested tail.")
        if start and b"\n" in payload:
            payload = payload.split(b"\n", 1)[1]
    else:
        _, build, task = source
        timeline = azure_json(f"{build}/timeline?api-version=7.1")
        log = next(record["log"]["id"] for record in timeline["records"] if record["id"] == task and record.get("log"))
        index = azure_json(f"{build}/logs?api-version=7.1")
        lines = next(item["lineCount"] for item in index["value"] if item["id"] == log)
        if type(log) is not int or log < 1 or type(lines) is not int or lines < 0:
            raise ValueError("Invalid Azure DevOps log metadata.")
        if lines == 0:
            return ""
        start = max(lines - LOG_LINES + 1, 1)
        _, headers, payload = request(
            f"{build}/logs/{log}?api-version=7.1&startLine={start}&endLine={lines}",
            headers={"Accept": "text/plain"},
        )
    if headers.get_content_type() != "text/plain" or len(payload) > LOG_BYTES:
        raise ValueError("Unexpected or oversized public log response.")
    lines = payload.decode("utf-8", errors="replace").splitlines()[-LOG_LINES:]
    return "\n".join(lines)[-COMMENT_CHARS:]


def enrich(failures):
    seen = set()
    for failure in failures:
        if failure["known_issues"]:
            continue
        url = failure["console_url"] if failure["kind"] == "test" else failure["details_url"]
        try:
            source = identify(url)
        except ValueError:
            continue
        if source is None or source in seen:
            continue
        seen.add(source)
        try:
            failure["log_excerpt"] = fetch_excerpt(source)
        except (URLError, OSError, ValueError, KeyError, TypeError, StopIteration) as error:
            failure["log_excerpt_status"] = f"Public log excerpt unavailable ({type(error).__name__})."
        if len(seen) == MAX_LOGS:
            break

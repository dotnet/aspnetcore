# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

from email.message import Message
import unittest
from unittest.mock import patch
from urllib.error import URLError

from log_excerpt import LOG_BYTES, enrich, fetch_excerpt, identify


HELIX = "https://helixr1107v0xdeko0k025g8.blob.core.windows.net/results/batch_3--net12.0/1/console.536d13b8.log?helixlogtype=result"
AZDO = ("https://dev.azure.com/dnceng-public/cbb18261-c48f-4abb-8651-8cdcb5474649/_build/results"
        "?buildId=1738212&view=logs&j=d0082055-a47f-5735-5994-0c3152e9e0ed&t=e5a1e940-0250-5165-df2f-62a73ad7c721&l=2525")


def headers(**entries):
    message = Message()
    message["Content-Type"] = "text/plain; charset=UTF-8"
    for key, value in entries.items():
        message[key.replace("_", "-")] = value
    return message


class ExcerptTests(unittest.TestCase):
    def test_only_accepts_public_log_provider_paths(self):
        self.assertEqual(identify(HELIX), ("helix", HELIX))
        self.assertEqual(identify(AZDO), (
            "azdo", "https://dev.azure.com/dnceng-public/cbb18261-c48f-4abb-8651-8cdcb5474649/_apis/build/builds/1738212",
            "e5a1e940-0250-5165-df2f-62a73ad7c721",
        ))
        for url in (
            HELIX.replace("https:", "http:"),
            HELIX.replace("blob.core.windows.net", "blob.core.windows.net.example.com"),
            HELIX.replace("helixr", "storage"),
            HELIX.replace("/results/", "/%2e%2e/"),
            HELIX.replace("?helixlogtype=result", "?sig=not-anonymous"),
            HELIX.replace("console.", "artifact."),
            AZDO.replace("dnceng-public", "dnceng"),
            AZDO.replace("dev.azure.com", "dev.azure.com@other.example"),
        ):
            with self.subTest(url=url):
                self.assertIsNone(identify(url))

    def test_helix_fetches_only_the_final_byte_range_and_preserves_150_lines(self):
        size = 4 * LOG_BYTES
        start = size - LOG_BYTES
        lines = "\n".join(f"line {number}" for number in range(200))
        with patch("log_excerpt.request", side_effect=[
            (200, headers(Content_Length=str(size)), b""),
            (206, headers(Content_Range=f"bytes {start}-{size - 1}/{size}"), lines.encode()),
        ]) as request:
            excerpt = fetch_excerpt(identify(HELIX)).splitlines()
        request.assert_called_with(HELIX, headers={"Range": f"bytes={start}-{size - 1}"})
        self.assertEqual((len(excerpt), excerpt[0], excerpt[-1]), (150, "line 50", "line 199"))

    def test_azure_resolves_task_id_and_requests_only_final_lines(self):
        source = identify(AZDO)
        _, build, task = source
        with patch("log_excerpt.azure_json", side_effect=[
            {"records": [{"id": task, "log": {"id": 183, "url": "https://not-used.example/"}}]},
            {"value": [{"id": 183, "lineCount": 3598}]},
        ]), patch("log_excerpt.request", return_value=(200, headers(), b"task failed")) as request:
            self.assertEqual(fetch_excerpt(source), "task failed")
        request.assert_called_once_with(
            f"{build}/logs/183?api-version=7.1&startLine=3449&endLine=3598", headers={"Accept": "text/plain"},
        )

    def test_enrichment_reports_unavailable_logs_and_skips_known_failures(self):
        known = dict(kind="test", console_url=HELIX, known_issues=["known"])
        unmatched = dict(kind="test", console_url=HELIX, known_issues=[])
        with patch("log_excerpt.fetch_excerpt", side_effect=URLError("unavailable")) as fetch:
            enrich([known, unmatched])
        fetch.assert_called_once_with(("helix", HELIX))
        self.assertNotIn("log_excerpt_status", known)
        self.assertIn("unavailable", unmatched["log_excerpt_status"])


if __name__ == "__main__":
    unittest.main()

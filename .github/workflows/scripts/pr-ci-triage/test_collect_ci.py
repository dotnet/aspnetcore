# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

import unittest
from unittest.mock import patch

from collect_ci import CHECK_OUTPUT_NEAR_LIMIT, build_evidence, collect, parse_report


PR = {"number": 7, "state": "open", "head": {"sha": "a" * 40}, "base": {"sha": "b" * 40}}


def check(text, conclusion="failure"):
    return {"app": {"slug": "build-insights"}, "id": 1, "status": "completed", "conclusion": conclusion,
            "output": {"text": text}, "html_url": "https://github.com/dotnet/aspnetcore/runs/1"}


def evidence(report):
    return build_evidence(PR, check(report), parse_report(report))


class ParseReportTests(unittest.TestCase):
    def test_matched_errors_are_deduplicated_by_failure_and_issue(self):
        error = """<ul>
        :x:<a href="https://dev.azure.com/example">Test&#95;Name</a> -
        <a href="https://github.com/dotnet/aspnetcore/issues/123">Existing tracker</a>
        </ul>"""
        result = parse_report(f"<summary><h2>Known test errors</h2></summary>{error}{error}")

        self.assertEqual(result["known"], [{
            "kind": "test",
            "name": "Test_Name",
            "details_url": "https://dev.azure.com/example",
            "issues": [{"title": "Existing tracker", "url": "https://github.com/dotnet/aspnetcore/issues/123"}],
        }])
        self.assertEqual(result["tests"], [])

    def test_extracts_parameterized_failures_without_mixing_history_or_kbe_links(self):
        report = """
        <summary><h2>Test Failures (4 tests failed)</h2></summary>
        :small_blue_diamond: <a href="https://dev.azure.com/example"><b>[All failing tests from aspnetcore-ci]</b></a>
        <ul><p> :warning: 2 failing tests not displayed for this pipeline due to space limitations </p>
        <summary>:x: <b>First&#95;Test</b>
        <a href="https://dev.azure.com/example?buildId=1&amp;paneView=history">[2.647% failure rate]</a></summary>
        <a href="https://build-insights.dot.net/known-issues/new?build-leg=First_Test">[Report issue]</a>
        <dt>Data Driven SubResults</dt><ul>
          :x: <b>First&#95;Test(x: 1)</b>
          <dt>Exception Message</dt><dd><pre>Expected: 1</pre></dd>
          <dt>CallStack</dt><dd><pre>at First_Test</pre></dd>
          :x: <b>First&#95;Test(x: 2)</b>
          <dt>Exception Message</dt><dd><pre>Expected: 2</pre></dd>
        </ul>
        <summary>:x: <b>SecondTest</b></summary>
        <blockquote>This is a helix work item crash with status: BadExit.</blockquote>
        """
        result = parse_report(report)
        first, second = result["tests"]

        self.assertEqual((result["reported_tests"], result["hidden_tests"]), (4, 2))
        self.assertEqual(first["pipeline"], "aspnetcore-ci")
        self.assertEqual(first["rate"], ("2.647", "https://dev.azure.com/example?buildId=1&paneView=history"))
        self.assertEqual(first["subresults"], [
            {"name": "First_Test(x: 1)", "exception": "Expected: 1", "stack": "at First_Test"},
            {"name": "First_Test(x: 2)", "exception": "Expected: 2", "stack": None},
        ])
        self.assertNotIn("known-issues/new", repr(result))
        self.assertEqual(second["exception"], "This is a helix work item crash with status: BadExit.")
        self.assertIsNone(second["rate"])

    def test_extracts_build_errors_without_treating_them_as_test_failures(self):
        result = parse_report("""
        <h2>Build Failures</h2><h4><a href="https://dev.azure.com/example">aspnetcore-ci</a> / Build</h4>
        <ul>:x:Exit code 137</ul>
        <h2>Test Failures (0 tests failed)</h2>
        """)
        self.assertEqual(result["builds"], [{"name": "aspnetcore-ci / Build", "details_url": "https://dev.azure.com/example", "errors": ["Exit code 137"]}])
        self.assertEqual(result["tests"], [])


class BuildEvidenceTests(unittest.TestCase):
    def test_joins_known_issues_and_records_missing_history_without_verdicts(self):
        result = evidence("""
        <h2>Known test errors</h2><ul>:x:<a href="https://dev.azure.com/k">KnownTest</a> -
        <a href="https://github.com/dotnet/aspnetcore/issues/1">Tracker</a></ul>
        <h2>Test Failures (1 tests failed)</h2>
        <summary>:x: <b>NewTest</b></summary><dt>Exception Message</dt><dd><pre>boom</pre></dd>
        """)
        new, known = result["failures"]

        self.assertEqual(result["schema_version"], 1)
        self.assertEqual(result["pr"], {"number": 7, "head_sha": "a" * 40, "base_sha": "b" * 40})
        self.assertEqual((new["name"], new["known_issues"], new["error"]), ("NewTest", [], "boom"))
        self.assertEqual(new["history"], {"status": "not_reported"})
        self.assertEqual(known["known_issues"], [{"title": "Tracker", "url": "https://github.com/dotnet/aspnetcore/issues/1"}])
        self.assertEqual(result["completeness"]["history_not_reported"], 2)
        self.assertNotIn("verdict", repr(result).lower())
        self.assertNotIn("flaky", repr(result).lower())

    def test_flags_unlisted_tests_and_output_near_the_check_limit(self):
        report = "<h2>Test Failures (3 tests failed)</h2><summary>:x: <b>OnlyTest</b></summary>"
        result = evidence(report + " " * CHECK_OUTPUT_NEAR_LIMIT)

        self.assertEqual(result["completeness"]["unlisted_test_failures"], 2)
        self.assertTrue(result["completeness"]["check_output_possibly_truncated"])
        self.assertFalse(evidence(report)["completeness"]["check_output_possibly_truncated"])


class CollectTests(unittest.TestCase):
    def test_skips_green_and_unparseable_reports(self):
        for check_run in (check("<h2>Test Failures (1 tests failed)</h2>", conclusion="success"), check("No analyzable details")):
            with patch("collect_ci.github", side_effect=[PR, [{"check_runs": [check_run]}]]):
                result, reason = collect("7")
            self.assertIsNone(result)
            self.assertTrue(reason)

    def test_rejects_non_numeric_pr_numbers(self):
        with self.assertRaises(ValueError):
            collect("7; echo")


if __name__ == "__main__":
    unittest.main()

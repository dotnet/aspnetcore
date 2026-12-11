# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

from pathlib import Path
import unittest
from unittest.mock import patch

from collect_ci import collect, parse_report


class ParseReportTests(unittest.TestCase):
    def test_matched_errors_are_deduplicated_by_failure_and_issue(self):
        error = """<ul>
        :x:<a href="https://dev.azure.com/example">Test&#95;Name</a> -
        <a href="https://github.com/dotnet/aspnetcore/issues/123">Existing tracker</a>
        </ul>"""
        report = f"<summary><h2>Known test errors</h2></summary>{error}{error}"
        result = parse_report(report)

        self.assertEqual(result["known"], [{
            "name": "Test_Name",
            "details": "https://dev.azure.com/example",
            "issue_title": "Existing tracker",
            "issue_url": "https://github.com/dotnet/aspnetcore/issues/123",
        }])
        self.assertEqual(result["tests"], [])

    def test_extracts_parameterized_failures_without_mixing_history_or_kbe_links(self):
        report = """
        <summary><h2>Test Failures (3 tests failed)</h2></summary>
        <summary>:x: <b>First&#95;Test</b>
        <a href="https://dev.azure.com/example?buildId=1&amp;paneView=history">[2.647% failure rate]</a></summary>
        <a href="https://build-insights.dot.net/known-issues/new?build-leg=First_Test">[Report issue]</a>
        <dt>Data Driven SubResults</dt><ul>
          :x: <b>First&#95;Test(x: 1)</b>
          <dt>Exception Message</dt><dd><pre>Expected: 1</pre></dd>
          <dt>Stack Trace</dt><dd><pre>at First_Test</pre></dd>
          :x: <b>First&#95;Test(x: 2)</b>
          <dt>Exception Message</dt><dd><pre>Expected: 2</pre></dd>
        </ul>
        <summary>:x: <b>SecondTest</b></summary>
        <blockquote>This is a helix work item crash with status: BadExit.</blockquote>
        """
        result = parse_report(report)
        first, second = result["tests"]

        self.assertTrue(result["report_truncated"])
        self.assertEqual(first["history"], {"rate": "2.647", "url": "https://dev.azure.com/example?buildId=1&paneView=history"})
        self.assertEqual(first["subresults"], [
            {"name": "First_Test(x: 1)", "exception": "Expected: 1", "stack": "at First_Test"},
            {"name": "First_Test(x: 2)", "exception": "Expected: 2", "stack": None},
        ])
        self.assertIn("build-leg=First_Test", first["prefilled_kbe"]["[Report issue]"])
        self.assertEqual(second["exception"], "This is a helix work item crash with status: BadExit.")
        self.assertIsNone(second["history"])
        self.assertEqual(second["prefilled_kbe"], {})

    def test_extracts_build_errors_without_treating_them_as_test_failures(self):
        result = parse_report("""
        <h2>Build Failures</h2><h4><a href="https://dev.azure.com/example">aspnetcore-ci</a> / Build</h4>
        <ul>:x:Exit code 137</ul>
        <h2>Test Failures (0 tests failed)</h2>
        """)
        self.assertEqual(result["builds"][0]["name"], "aspnetcore-ci / Build")
        self.assertEqual(result["builds"][0]["errors"], ["Exit code 137"])
        self.assertEqual(result["tests"], [])

    def test_completed_check_without_failure_rows_does_not_prepare_agent_input(self):
        pr = {"state": "open", "head": {"sha": "a" * 40}, "base": {"sha": "b" * 40}}
        check = {"app": {"slug": "build-insights"}, "id": 1, "status": "completed", "conclusion": "failure",
                 "output": {"text": "No analyzable details"}, "html_url": "https://github.com/example/runs/1"}
        with patch("collect_ci.github", side_effect=[pr, [{"check_runs": [check]}]]) as github:
            with patch("collect_ci.subprocess.run") as git:
                collect("1", Path("unused"))
        self.assertEqual(github.call_count, 2)
        git.assert_not_called()


if __name__ == "__main__":
    unittest.main()

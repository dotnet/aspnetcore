# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

import unittest
from unittest.mock import patch

from collect_ci import CHECK_OUTPUT_NEAR_LIMIT, build_evidence, collect, parse_report


REPO = {"id": 17620347, "fork": False}
PR = {"number": 7, "state": "open", "head": {"sha": "a" * 40, "repo": REPO},
      "base": {"sha": "b" * 40, "repo": REPO}}


def check(text, conclusion="failure"):
    return {"app": {"slug": "build-insights"}, "name": "Build Insights", "head_sha": PR["head"]["sha"],
            "id": 1, "status": "completed", "conclusion": conclusion,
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
    report = """
    </details>
    <details open>
    <summary><h2>Build Failures</h2></summary>
    <h4><a href="https://dev.azure.com/dnceng-public/project/_build/results?buildId=1738212">aspnetcore-ci</a> / <a href="https://dev.azure.com/dnceng-public/project/_build/results?buildId=1738212&amp;view=logs&amp;l=2525">Platform tests / Test: macOS / Run build.sh</a></h4>
    <ul>
    :x:eng/targets/Java.Common.targets&#40;74,5&#41;: error : Exec FAILED: exit code 1 &#40;attempt 2/2&#41;
    </ul>
    </details>
    """

    def test_reads_report_in_summary_when_text_has_no_failure_rows(self):
        run = check("> [!TIP] No details here")
        run["output"]["summary"] = self.report
        with patch("collect_ci.github", side_effect=[PR, [{"check_runs": [run]}]]):
            result, reason = collect("7")
        self.assertIsNone(reason)
        failure, = result["failures"]
        self.assertEqual(failure["name"], "aspnetcore-ci / Platform tests / Test: macOS / Run build.sh")
        self.assertEqual(failure["error"], "eng/targets/Java.Common.targets(74,5): error : Exec FAILED: exit code 1 (attempt 2/2)")
        self.assertTrue(failure["details_url"].endswith("&view=logs&l=2525"))

    def test_skips_when_pr_head_no_longer_matches_the_selected_check(self):
        with patch("collect_ci.github", return_value=PR) as github:
            result, reason = collect("7", "c" * 40)
        self.assertIsNone(result)
        self.assertIn("different head", reason)
        github.assert_called_once_with("pulls/7")

    def test_ignores_checks_without_current_head_and_build_insights_identity(self):
        real = check(self.report)
        unrelated = [
            dict(real, id=2, head_sha="c" * 40, conclusion="success"),
            dict(real, id=3, name="Helix Queue Insights (preview)", conclusion="success"),
            dict(real, id=4, app={"slug": "github-actions"}, conclusion="success"),
        ]
        with patch("collect_ci.github", side_effect=[PR, [{"check_runs": [real, *unrelated]}]]):
            result, reason = collect("7")
        self.assertIsNone(reason)
        self.assertEqual(len(result["failures"]), 1)

    def test_skips_latest_non_failure_even_if_earlier_check_failed(self):
        for conclusion in ("neutral", "cancelled"):
            with self.subTest(conclusion=conclusion):
                runs = [check(self.report), dict(check(self.report, conclusion), id=2)]
                with patch("collect_ci.github", side_effect=[PR, [{"check_runs": runs}]]):
                    result, reason = collect("7")
                self.assertIsNone(result)
                self.assertIn("failure", reason)

    def test_rejects_an_independent_head_repository_before_reading_checks(self):
        pr = dict(PR, head=dict(PR["head"], repo={"id": 123, "fork": False}))
        with patch("collect_ci.github", side_effect=[pr, [{"check_runs": [check(self.report)]}]]) as github:
            result, reason = collect("7")
        self.assertIsNone(result)
        self.assertIn("same repository", reason)
        github.assert_called_once_with("pulls/7")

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

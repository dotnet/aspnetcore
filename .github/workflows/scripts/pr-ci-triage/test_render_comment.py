# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

import unittest

from render_comment import MARKER, MAX_ROWS, render, wake_marker


def failure(name, **overrides):
    value = dict(kind="test", name=name, pipeline="aspnetcore-ci", known_issues=[], error="Expected: 1",
                 errors=["Expected: 1"], stack=None, subresults=[], details_url="https://dev.azure.com/d",
                 console_url=None, history={"status": "not_reported"})
    return value | overrides


def evidence(failures, **completeness):
    return dict(
        schema_version=1,
        pr=dict(number=7, head_sha="0123456789" + "a" * 30, base_sha="b" * 40),
        source=dict(name="Build Insights check run", url="https://github.com/dotnet/aspnetcore/runs/1", status="completed", conclusion="failure"),
        failures=failures,
        completeness=dict(reported_test_failures=len(failures), listed_test_failures=len(failures), hidden_test_failures=0,
                          unlisted_test_failures=0, history_not_reported=0, check_output_length=100,
                          check_output_possibly_truncated=False, field_character_limit=2000) | completeness,
    )


class RenderTests(unittest.TestCase):
    def test_separates_matched_failures_and_reports_rates_only_when_present(self):
        body = render(evidence([
            failure("New|Test", history={"status": "reported", "failure_rate_percent": "2.9", "url": "https://dev.azure.com/h"}),
            failure("KnownTest", known_issues=[{"title": "Tracker", "url": "https://github.com/dotnet/aspnetcore/issues/1"}]),
        ]))

        self.assertTrue(body.startswith(f"{MARKER}\n{wake_marker(evidence([])['pr']['head_sha'])}\n### CI triage\n"))
        self.assertIn("for `0123456`: 1 without a matched issue, 1 matched to a known issue.", body)
        self.assertIn("| `New\\|Test` (aspnetcore-ci) | Test | `Expected: 1` | [2.9%](https://dev.azure.com/h) |", body)
        self.assertIn("[Tracker](https://github.com/dotnet/aspnetcore/issues/1)", body)
        self.assertNotIn("#### Data limits", body)
        self.assertNotIn("Likely", body)

    def test_excludes_wake_marker_if_all_failures_match_known_issues(self):
        body = render(evidence([failure("KnownTest", known_issues=[
            {"title": "Tracker", "url": "https://github.com/dotnet/aspnetcore/issues/1"},
        ])]))
        self.assertTrue(body.startswith(MARKER + "\n### CI triage\n"))

    def test_discloses_missing_and_truncated_data(self):
        failures = [failure(f"Test{index}") for index in range(MAX_ROWS + 2)]
        body = render(evidence(failures, reported_test_failures=40, unlisted_test_failures=8, check_output_possibly_truncated=True, check_output_length=65000))

        self.assertIn("#### Data limits", body)
        self.assertIn("reported 40 failed tests but listed only 32", body)
        self.assertIn("near GitHub's limit", body)
        self.assertIn(f"did not report a failure rate for {MAX_ROWS + 2} test failure(s). A missing rate is not a 0% rate.", body)
        self.assertIn(f"at most {MAX_ROWS} rows per table; 2 more", body)
        self.assertNotIn("`Test31`", body)

    def test_includes_unmatched_stack_and_tail_in_the_sticky_comment(self):
        body = render(evidence([failure("NewTest", stack="at NewTest", log_excerpt="first line\nlast line")]))
        self.assertIn("    at NewTest", body)
        self.assertIn("Public log tail:\n\n    first line\n    last line", body)

    def test_output_is_deterministic_and_rejects_unknown_schema(self):
        data = evidence([failure("A", errors=["one", "two"], error="one")])
        self.assertIn("`Missing D:\\h\\w`", render(evidence([failure("B", error="Missing D:\\h\\w")])))
        self.assertEqual(render(data), render(data))
        self.assertIn("`one` (+1 more)", render(data))
        with self.assertRaises(ValueError):
            render(data | {"schema_version": 2})


if __name__ == "__main__":
    unittest.main()

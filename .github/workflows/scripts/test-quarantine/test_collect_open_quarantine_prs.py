import unittest
from unittest.mock import Mock

from collect_open_quarantine_prs import candidate_paths, collect_open_quarantine_prs


TEST = "src/Example.Tests/Test.cs"
OTHER = "src/Example.Tests/Other.cs"


def pr(number, path=TEST, *, base="main", change_type="MODIFIED", more=False, count=1):
    return {
        "number": number, "baseRefName": base, "changedFiles": count,
        "files": {"pageInfo": {"hasNextPage": more}, "nodes": [{"path": path, "changeType": change_type}]},
    }


def page(*prs, more=False):
    return {"data": {"repository": {"pullRequests": {
        "pageInfo": {"hasNextPage": more}, "nodes": prs,
    }}}}


def change(patch=None, *, adds=0, deletes=0, **fields):
    return {"filename": TEST, "status": "modified", "patch": patch,
            "additions": adds, "deletions": deletes} | fields


class CollectOpenQuarantinePrsTests(unittest.TestCase):
    def test_candidate_paths_include_eligible_quarantine_and_unquarantine(self):
        cases = {"tests": {
            "a": {"originating_case": "case-a", "status": "eligible", "source_resolution": {"path": TEST}},
            "b": {"originating_case": "case-b", "case_b_eligible": True, "source_resolution": {"path": OTHER}},
            "ineligible": {"originating_case": "case-a", "status": "ineligible"},
        }}
        self.assertEqual(candidate_paths(cases, {"targets": [{"path": "src/Third.cs"}]}),
                         {TEST, OTHER, "src/Third.cs"})

    def test_filters_release_and_unrelated_pull_requests_without_rest_calls(self):
        api = Mock(return_value=[page(pr(70725, base="release/11.0"), pr(42, OTHER))])
        self.assertEqual(collect_open_quarantine_prs({TEST}, api), {})
        self.assertEqual(api.call_count, 1)
        self.assertIn('baseRefName: "main"', api.call_args.args[-1])

    def test_only_added_and_deleted_patch_lines_are_checked(self):
        for file, expected in (
            (change("+[QuarantinedTest]", adds=1), {TEST: [42]}),
            (change("-[QuarantinedTestDataAttribute(42)]", deletes=1), {TEST: [42]}),
            (change(" [QuarantinedTest]\n-old\n+new", adds=1, deletes=1), {}),
            (change("--- QuarantinedTest\n+++ QuarantinedTestData\n+unrelated", adds=1), {}),
            (change(None), {}),
        ):
            with self.subTest(file=file):
                api = Mock(side_effect=[[page(pr(42))], [[file]]])
                self.assertEqual(collect_open_quarantine_prs({TEST}, api), expected)

    def test_removal_rename_missing_and_truncated_patch_defer(self):
        for listing, file in (
            (pr(42, change_type="DELETED"), change(status="removed")),
            (pr(42, OTHER, change_type="RENAMED"),
             change(filename=OTHER, previous_filename=TEST, status="renamed")),
            (pr(42), change(adds=1)),
            (pr(42), change("+first", adds=2)),
            (pr(42), change("-first", deletes=2)),
        ):
            with self.subTest(file=file):
                api = Mock(side_effect=[[page(listing)], [[file]]])
                self.assertEqual(collect_open_quarantine_prs({TEST}, api), {TEST: [42]})

    def test_partial_graphql_file_list_uses_all_rest_pages(self):
        for more in (True, False):
            with self.subTest(more=more):
                api = Mock(side_effect=[
                    [page(pr(42, OTHER, more=more, count=2))],
                    [[change(filename=OTHER)], [change("+[QuarantinedTest]", adds=1)]],
                ])
                self.assertEqual(collect_open_quarantine_prs({TEST}, api), {TEST: [42]})

    def test_incomplete_listing_or_invalid_pr_number_fails_closed(self):
        for response, message in (
            ([[page(more=True)]], "Incomplete open pull request listing"),
            ([[page(pr(True))]], "Invalid pull request number"),
            ([[page(pr(42, more=True, count=2))], [[change()], [change()]]], "Incomplete or changed file listing"),
        ):
            with self.subTest(message=message):
                with self.assertRaisesRegex(ValueError, message):
                    collect_open_quarantine_prs({TEST}, Mock(side_effect=response))


if __name__ == "__main__":
    unittest.main()

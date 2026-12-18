# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

import unittest
from unittest.mock import patch

from select_prs import select


SHA = "a" * 40
REPO = {"id": 123, "fork": False}
PR = {"number": 7, "state": "open", "head": {"sha": SHA, "repo": REPO}, "base": {"repo": REPO}}


class SelectTests(unittest.TestCase):
    def test_event_finds_open_same_repository_pr_on_exact_sha(self):
        event = {"check_run": {"head_sha": SHA, "app": {"slug": "build-insights"},
                               "name": "Build Insights", "conclusion": "failure"}}
        moved = PR | {"number": 8, "head": PR["head"] | {"sha": "b" * 40}}
        fork = PR | {"number": 9, "head": PR["head"] | {"repo": {"id": 456, "fork": True}}}
        closed = PR | {"number": 10, "state": "closed"}
        with patch("select_prs.github", return_value=[[moved, fork], [PR, closed]]) as github:
            self.assertEqual(select("check_run", event), [{"number": 7, "sha": SHA}])
        github.assert_called_once_with(f"commits/{SHA}/pulls?per_page=100", "--paginate", "--slurp")

    def test_manual_uses_entered_pr_without_resolving_a_check_event(self):
        self.assertEqual(select("workflow_dispatch", {"inputs": {"pr_number": "7"}}), [{"number": 7, "sha": ""}])

    def test_schedule_limits_scan_and_excludes_forks(self):
        fork = PR | {"number": 8, "head": PR["head"] | {"repo": {"id": 456, "fork": True}}}
        with patch("select_prs.github", return_value=[fork, PR]) as github:
            self.assertEqual(select("schedule", {}), [{"number": 7, "sha": SHA}])
        github.assert_called_once_with("pulls?state=open&sort=updated&direction=desc&per_page=12")


if __name__ == "__main__":
    unittest.main()

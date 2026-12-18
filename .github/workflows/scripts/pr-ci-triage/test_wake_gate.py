# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

import contextlib
import io
import unittest
from unittest.mock import patch

from render_comment import MARKER, wake_marker
from wake_gate import run, WAKE


SHA = "a" * 40
REPO = {"id": 123, "fork": False}
PR = {"number": 7, "state": "open", "head": {"sha": SHA, "repo": REPO},
      "base": {"repo": REPO}, "labels": [{"name": "bi-ci-failure"}]}


def event(action="labeled"):
    return {"pull_request": PR, "action": action, "label": {"name": "bi-ci-failure"}}


def comment(sha=SHA, login="github-actions[bot]"):
    return {"user": {"login": login}, "body": f"{MARKER}\n{wake_marker(sha)}\n::error::from log\n"}


class WakeGateTests(unittest.TestCase):
    def test_wakes_for_current_bot_bundle_and_prints_log_as_data(self):
        output = io.StringIO()
        with patch("wake_gate.github", side_effect=[PR, [[], [comment()]], PR]), \
                patch("wake_gate.latest_check", return_value={"status": "completed", "conclusion": "failure"}), \
                contextlib.redirect_stdout(output):
            self.assertEqual(run(event()), WAKE)
        self.assertIn("  | ::error::from log\n", output.getvalue())
        self.assertIn("./eng/build.sh --restore --build --test", output.getvalue())

    def test_does_not_wake_for_stale_or_non_bot_marker(self):
        comments = [comment(sha="b" * 40), comment(login="maintainer")]
        with patch("wake_gate.github", side_effect=[PR, [comments], PR]):
            self.assertEqual(run(event()), 0)

    def test_does_not_wake_if_head_changes_while_reading_comments(self):
        updated = dict(PR, head=dict(PR["head"], sha="b" * 40))
        with patch("wake_gate.github", side_effect=[PR, [[comment()]], updated]):
            self.assertEqual(run(event()), 0)

    def test_does_not_wake_if_build_insights_turned_green_since_the_comment(self):
        with patch("wake_gate.github", side_effect=[PR, [[comment()]], PR]), \
                patch("wake_gate.latest_check", return_value={"status": "completed", "conclusion": "success"}):
            self.assertEqual(run(event()), 0)

    @patch.dict("os.environ", {"GITHUB_REPOSITORY": "dotnet/aspnetcore"})
    def test_synchronize_removes_stale_label_without_signaling_failure(self):
        with patch("wake_gate.github", side_effect=[PR, [[comment(sha="b" * 40)]], PR]):
            with patch("wake_gate.subprocess.run") as subprocess:
                subprocess.return_value.returncode = 0
                self.assertEqual(run(event("synchronize")), 0)
        subprocess.assert_called_once_with([
            "gh", "api", "--method", "DELETE", "repos/dotnet/aspnetcore/issues/7/labels/bi-ci-failure",
        ], check=False)


if __name__ == "__main__":
    unittest.main()

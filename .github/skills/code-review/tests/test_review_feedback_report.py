#!/usr/bin/env python3
"""Offline tests for review_feedback_report.py. Run: python3 tests/test_review_feedback_report.py"""

from __future__ import annotations

import sys
import tempfile
import unittest
from datetime import datetime, timezone
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "scripts"))

import review_feedback_report as report  # noqa: E402

HUMAN = {"login": "dev", "type": "User"}
BOT = {"login": "some-bot[bot]", "type": "Bot"}
HOSTED_BODY = "<!-- gh-aw-agentic-workflow: ASP.NET Core Pull Request Review, workflow_id: pull-request-review, run: x -->"


def comment(id, user, body, created="2026-11-10T00:00:00Z", reply_to=None, review=None, up=0, down=0):
    return {
        "id": id, "user": user, "body": body, "created_at": created, "in_reply_to_id": reply_to,
        "pull_request_review_id": review, "pull_request_url": "https://api.github.com/repos/o/r/pulls/7",
        "html_url": f"https://github.com/o/r/pull/7#discussion_r{id}", "path": "a.cs", "original_commit_id": "abc",
        "reactions": {"+1": up, "-1": down}, "author_association": "MEMBER",
    }


class PhraseTests(unittest.TestCase):
    def test_agree_and_wrong_phrases(self):
        self.assertEqual(report.match_phrases("Good catch, fixed.", report.AGREE), ["good catch", "fixed"])
        self.assertEqual(report.match_phrases("This is a false positive.", report.WRONG), ["false positive"])
        self.assertEqual(report.match_phrases("yes this is intentional", report.WRONG), ["this is intentional"])
        self.assertEqual(report.match_phrases("That's not an issue here", report.WRONG), ["that's not an issue"])

    def test_decline_and_defer_phrases(self):
        for text in ["I investigated this and could not reproduce the claimed deadlock.",
                     "I checked this against main and the premise doesn't hold.",
                     "I don't think this needs a change.", "No synchronization change is needed.",
                     "This is intended.", "I'd like to keep this as it is."]:
            self.assertNotEqual(report.match_phrases(text, report.WRONG), [], text)
        for text in ["SDK issue, tracked separately.", "I'll handle it in a follow-up to keep this PR scoped.",
                     "Deferred", "The reviewer suite moved to the follow-up PR #70555."]:
            self.assertNotEqual(report.match_phrases(text, report.DEFER), [], text)
        self.assertEqual(report.match_phrases("Fixed; the repro now passes.", report.WRONG), [])
        self.assertEqual(report.match_phrases("Guarded the deferred cleanup.", report.DEFER), [])

    def test_technical_wording_in_fix_replies_is_not_wrong(self):
        self.assertEqual(report.match_phrases("Addressed. Avoids invalid null checks.", report.WRONG), [])
        self.assertEqual(report.match_phrases("Warnings that were intentionally suppressed", report.WRONG), [])
        self.assertEqual(report.match_phrases("Tests verify incorrect alignment fails", report.WRONG), [])

    def test_negation_and_quotes_are_ignored(self):
        self.assertEqual(report.match_phrases("This is not fixed yet", report.AGREE), [])
        self.assertEqual(report.match_phrases("I don't agree", report.AGREE), [])
        self.assertEqual(report.match_phrases("> fixed\nlooking", report.AGREE), [])
        self.assertEqual(report.match_phrases("Not wrong. Fixed", report.AGREE), ["fixed"])
        self.assertEqual(report.match_phrases("I disagree", report.AGREE), [])


class CollectTests(unittest.TestCase):
    def run_collect(self, comments, reactions=None, review_body=HOSTED_BODY):
        reactions = reactions or {}

        def pages(path):
            if "/reactions" in path:
                return reactions.get(int(path.split("/")[-2]), [])
            return comments

        return report.collect(
            "o/r", datetime(2026, 11, 1, tzinfo=timezone.utc), datetime(2026, 12, 1, tzinfo=timezone.utc),
            api=lambda path: {"body": review_body}, pages=pages)

    def test_labels_from_people_only(self):
        ccr = {"login": "Copilot", "type": "Bot"}
        findings = self.run_collect([
            comment(1, ccr, "a", up=1),
            comment(2, ccr, "b", down=1),
            comment(3, ccr, "c"),
            comment(30, HUMAN, "Good catch, thanks", reply_to=3),
            comment(4, ccr, "d"),
            comment(40, BOT, "Fixed", reply_to=4),
            comment(41, HUMAN, "Will look later", reply_to=4),
            comment(5, ccr, "e", up=1),
            comment(50, HUMAN, "This is by design", reply_to=5),
            comment(6, ccr, "outside window", created="2026-12-01T00:00:00Z"),
            comment(7, ccr, "f"),
            comment(70, HUMAN, "Fixed.\n\n**🤖 Posted by Perf 2 (AI Agent)**", reply_to=7),
            comment(8, ccr, "g"),
            comment(80, HUMAN, "Valid, will fix in a follow-up PR.", reply_to=8),
        ], reactions={
            1: [{"content": "+1", "user": HUMAN}],
            2: [{"content": "-1", "user": HUMAN}],
            5: [{"content": "+1", "user": BOT}, {"content": "+1", "user": HUMAN}],
        })
        labels = {f["id"]: (f["label"], f["conflicting_signals"]) for f in findings}
        self.assertEqual(labels, {
            1: ("correct", False), 2: ("wrong", False), 3: ("correct", False),
            4: ("no_signal", False), 5: ("wrong", True), 7: ("no_signal", False), 8: ("deferred", False),
        })
        self.assertEqual(next(f for f in findings if f["id"] == 4)["unmatched_reply_urls"],
                         ["https://github.com/o/r/pull/7#discussion_r41"])
        self.assertEqual(next(f for f in findings if f["id"] == 7)["agent_replies_excluded"], 1)
        self.assertEqual([f["id"] for f in report.needs_labels(findings)], [4, 5])

    def test_hand_labels_override_phrase_labels(self):
        ccr = {"login": "Copilot", "type": "Bot"}
        findings = self.run_collect([comment(1, ccr, "a"), comment(10, HUMAN, "Hmm, see the docs.", reply_to=1)])
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "labels.csv"
            path.write_text("comment_id,label,note\n1,wrong,docs contradict the claim\n2,,\n", encoding="utf-8")
            report.apply_labels(findings, report.load_labels(path))
            self.assertEqual((findings[0]["label"], findings[0]["label_source"]), ("wrong", "manual"))
            self.assertEqual(report.needs_labels(findings), [])
            path.write_text("comment_id,label,note\n1,maybe,\n", encoding="utf-8")
            with self.assertRaises(ValueError):
                report.load_labels(path)

    def test_hosted_requires_workflow_marker_and_tracks_discards(self):
        actions = {"login": "github-actions[bot]", "type": "Bot"}
        rows = [comment(1, actions, "**P1 real**", review=10), comment(2, actions, "**[DISCARDED] x**", review=10)]
        findings = self.run_collect(rows)
        self.assertEqual([(f["reviewer"], f["label"]) for f in findings],
                         [("hosted", "no_signal"), ("hosted", "discarded_by_reviewer")])
        self.assertEqual(self.run_collect(rows, review_body="Some other workflow"), [])
        call_id = '[gh-aw-workflow-call-id]: # "dotnet%2Faspnetcore%2Fpull-request-review"'
        self.assertEqual(len(self.run_collect(rows, review_body=call_id)), 2)


if __name__ == "__main__":
    unittest.main()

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


def comment(id, user, body, created="2026-11-10T00:00:00Z", reply_to=None, review=None, up=0, down=0, pr=7, path="a.cs",
            assoc="MEMBER"):
    return {
        "id": id, "user": user, "body": body, "created_at": created, "in_reply_to_id": reply_to,
        "pull_request_review_id": review, "pull_request_url": f"https://api.github.com/repos/o/r/pulls/{pr}",
        "html_url": f"https://github.com/o/r/pull/{pr}#discussion_r{id}", "path": path, "original_commit_id": "abc",
        "reactions": {"+1": up, "-1": down}, "author_association": assoc,
    }


def thread(root_id, resolved=False, outdated=False, resolved_by=None, reply_to=None):
    return {"isResolved": resolved, "isOutdated": outdated, "resolvedBy": {"login": resolved_by} if resolved_by else None,
            "comments": {"nodes": [{"fullDatabaseId": str(root_id), "replyTo": reply_to}]}}


def threads_graphql(pages_by_pr, author="author", histories=None):
    """pages_by_pr maps PR number to a list of thread pages; a page that is an Exception is raised.

    histories maps PR number to the state, mergedAt, reviews, and commits fields; the default is an open PR
    with no commits.
    """
    def graphql(query, variables):
        pull = {"author": {"login": author} if author else None, "state": "OPEN", "mergedAt": None}
        if variables["withHistory"]:
            pull.update({"reviews": {"nodes": []}, "commits": {"pageInfo": {"hasNextPage": False, "endCursor": None}, "nodes": []}})
            pull.update((histories or {}).get(variables["number"], {}))
        if variables["withThreads"]:
            pages = pages_by_pr.get(variables["number"], [[]])
            index = 0 if variables["threadsCursor"] is None else int(variables["threadsCursor"])
            page = pages[index]
            if isinstance(page, Exception):
                raise page
            more = index + 1 < len(pages)
            pull["reviewThreads"] = {"pageInfo": {"hasNextPage": more, "endCursor": str(index + 1) if more else None}, "nodes": page}
        return {"repository": {"pullRequest": pull}}
    return graphql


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

    def test_hosted_severity_tags(self):
        cases = {
            "**P1 \u2014 Crash on empty input**": "high",
            "**P2 question \u2014 Is this intended?**": "medium",
            "**[P2][UNRESOLVED] Input may escape**": "medium",
            "**[UNRESOLVED] P3 \u00b7 unresolved \u00b7 Test can stop early**": "low",
            "**Medium \u2014 Disposal can run early.** Details": "medium",
            "**[UNRESOLVED] Timeout may cut off startup** (P2)": "medium",
            "**Title without a tag**\n\n`a.cs:10` \u00b7 **P3**\n\nMinimal repro: x": "low",
            "**Title without a tag**\n\n**Severity:** P2 \u00b7 **Confidence:** unresolved": "medium",
            "High allocation in this loop\n\n> Severity: P1 quoted from elsewhere": "unrated",
            "Low-level detail is wrong": "unrated",
        }
        for body, expected in cases.items():
            self.assertEqual(report.finding_severity("hosted", body), expected, body)
        self.assertIsNone(report.finding_severity("ccr", "**P1 \u2014 x**"))


class CollectTests(unittest.TestCase):
    def run_collect(self, comments, reactions=None, review_body=HOSTED_BODY, graphql=None):
        reactions = reactions or {}

        def pages(path):
            if "/reactions" in path:
                return reactions.get(int(path.split("/")[-2]), [])
            return comments

        findings, _ = report.collect(
            "o/r", datetime(2026, 11, 1, tzinfo=timezone.utc), datetime(2026, 12, 1, tzinfo=timezone.utc),
            api=lambda path: {"body": review_body}, pages=pages, graphql=graphql or threads_graphql({}))
        return findings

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
        self.assertEqual(next(f for f in findings if f["id"] == 7)["agent_disposition"], "correct")
        self.assertEqual([f["id"] for f in report.needs_labels(findings)], [4, 5])

    def test_agent_replies_are_recorded_separately_from_people(self):
        ccr = {"login": "Copilot", "type": "Bot"}
        footer = "\n\n🤖 Posted by Perf 2 (AI Agent)"
        findings = self.run_collect([
            comment(1, ccr, "a"),
            comment(10, HUMAN, "I don't think this allocation can happen." + footer, reply_to=1),
            comment(2, ccr, "b"),
            comment(20, HUMAN, "This is a false positive." + footer, reply_to=2),
            comment(21, HUMAN, "Hmm, let me look.", reply_to=2),
            comment(3, ccr, "c"),
            comment(30, HUMAN, "> 🤖 Posted by Perf 2 (AI Agent)\nGood catch, fixed.", reply_to=3),
            comment(4, ccr, "d"),
            comment(40, HUMAN, "Out of scope for this PR.", reply_to=4),
            comment(41, HUMAN, "Also this is wrong.", reply_to=4),
        ])
        by_id = {f["id"]: f for f in findings}
        self.assertEqual((by_id[1]["label"], by_id[1]["agent_disposition"]), ("no_signal", "unmatched"))
        self.assertEqual((by_id[2]["label"], by_id[2]["agent_disposition"]), ("no_signal", "wrong"))
        self.assertEqual((by_id[3]["label"], by_id[3]["agent_disposition"]), ("correct", None))
        self.assertEqual((by_id[4]["label"], by_id[4]["conflicting_signals"]), ("wrong", True))
        self.assertEqual([f["id"] for f in report.needs_labels(findings)], [1, 2, 4])
        self.assertEqual([report.no_signal_bucket(by_id[i]) for i in (1, 2)], ["agent_reply_unmatched", "unmatched_human_reply"])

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

    def test_thread_state_splits_no_signal_findings(self):
        ccr = {"login": "Copilot", "type": "Bot"}
        big = 5_000_000_000
        rows = [comment(i, ccr, str(i)) for i in (1, 2, 3, 4, 5, big)]
        rows += [comment(8, ccr, "other pr", pr=8), comment(9, ccr, "missing pr", pr=9)]
        graphql = threads_graphql({
            7: [[thread(1, resolved=True, outdated=True, resolved_by="author"), thread(2, resolved=True, resolved_by="maint")],
                [thread(3, outdated=True), thread(4), thread(5, reply_to={"id": "x"}), thread(big, resolved=True)]],
            8: [[thread(8)], RuntimeError("page 2 failed")],
            9: [LookupError("PR #9 not found")],
        })
        findings = self.run_collect(rows, graphql=graphql)
        buckets = {f["id"]: report.no_signal_bucket(f) for f in findings}
        self.assertEqual(buckets, {
            1: "resolved_by_pr_author", 2: "resolved_by_other", 3: "outdated_only", 4: "silent",
            5: "thread_unknown", big: "resolved_by_unknown", 8: "thread_unknown", 9: "thread_unknown",
        })
        _, errors = report.collect("o/r", datetime(2026, 11, 1, tzinfo=timezone.utc), datetime(2026, 12, 1, tzinfo=timezone.utc),
                                   api=lambda path: {}, pages=lambda path: rows, graphql=graphql)
        self.assertEqual(sorted(errors), [8, 9])
        summary = report.summarize(findings)["ccr"]
        self.assertEqual(sum(summary["no_signal_breakdown"].values()), summary["no_signal"])
        self.assertEqual(summary["thread_state_unknown"], 3)

    def test_label_role_records_who_gave_the_label(self):
        ccr = {"login": "Copilot", "type": "Bot"}
        author = {"login": "author", "type": "User"}
        rows = [
            comment(1, ccr, "a"), comment(10, author, "Fixed.", reply_to=1, assoc="CONTRIBUTOR"),
            comment(2, ccr, "b"), comment(20, author, "Fixed.", reply_to=2, assoc="MEMBER"),
            comment(3, ccr, "c"), comment(30, author, "Fixed.", reply_to=3, assoc="NONE"),
            comment(31, HUMAN, "Good catch.", reply_to=3, assoc="COLLABORATOR"),
            comment(4, ccr, "d"), comment(40, HUMAN, "Good catch.", reply_to=4, assoc="MEMBER"),
            comment(41, author, "This is by design.", reply_to=4, assoc="CONTRIBUTOR"),
            comment(5, ccr, "e", up=1),
            comment(6, ccr, "f"), comment(60, HUMAN, "Hmm.", reply_to=6),
        ]
        findings = self.run_collect(rows, reactions={5: [{"content": "+1", "user": HUMAN}]})
        self.assertEqual({f["id"]: (f["label"], report.label_role(f)) for f in findings}, {
            1: ("correct", "pr_author"), 2: ("correct", "pr_author_maintainer"), 3: ("correct", "maintainer"),
            4: ("wrong", "pr_author"), 5: ("correct", "reaction"), 6: ("no_signal", None),
        })
        roles = report.summarize(findings)["ccr"]["label_roles"]
        self.assertEqual((roles["correct"]["pr_author"], roles["correct"]["maintainer"], roles["wrong"]["pr_author"]), (1, 1, 1))
        unknown = self.run_collect(rows[:2], graphql=threads_graphql({}, author=None))
        self.assertEqual(report.label_role(unknown[0]), "unknown")
        unknown[0].update(label="wrong", label_source="manual")
        self.assertEqual(report.label_role(unknown[0]), "hand_label")

    def test_unknown_pr_author_is_not_resolved_by_other(self):
        ccr = {"login": "Copilot", "type": "Bot"}
        findings = self.run_collect([comment(1, ccr, "a")],
                                    graphql=threads_graphql({7: [[thread(1, resolved=True, resolved_by="dev")]]}, author=None))
        self.assertEqual(report.no_signal_bucket(findings[0]), "resolved_by_unknown")

    def test_follow_up_marks_findings_worth_investigating(self):
        actions = {"login": "github-actions[bot]", "type": "Bot"}
        ccr = {"login": "Copilot", "type": "Bot"}
        t = "2026-11-10T12:00:00Z"
        rows = [
            comment(1, actions, "**P2 \u2014 a**", created=t, review=10),
            comment(5, actions, "**P3 \u2014 e**", created=t, review=10, path="e.cs"),
            comment(2, ccr, "b", created=t, path="b.cs"),
            comment(3, ccr, "c", created=t),
            comment(30, HUMAN, "Hmm, see the docs.", reply_to=3),
            comment(4, ccr, "d", created=t, pr=8),
        ]
        issue_comments = [
            {"user": {"login": "early", "type": "User"}, "body": "/review", "created_at": "2026-11-09T00:00:00Z"},
            {"user": {"login": "trigger", "type": "User"}, "body": " /review please", "created_at": "2026-11-10T11:00:00Z"},
            {"user": {"login": "late", "type": "User"}, "body": "/review", "created_at": "2026-11-10T13:00:00Z"},
        ]

        def commit(oid, authored, parents=1):
            return {"commit": {"oid": oid, "authoredDate": authored, "parents": {"totalCount": parents}}}

        histories = {
            7: {"state": "MERGED", "mergedAt": "2026-11-10T18:00:00Z",
                "reviews": {"nodes": [{"submittedAt": "2026-11-10T11:30:00Z"}]},
                "commits": {"pageInfo": {"hasNextPage": False, "endCursor": None}, "nodes": [
                    commit("rebased", "2026-11-10T10:00:00Z"),
                    commit("merge", "2026-11-10T14:00:00Z", parents=2),
                    commit("fix", "2026-11-10T15:00:00Z")]}},
            8: {"state": "OPEN", "mergedAt": None, "reviews": {"nodes": []},
                "commits": {"pageInfo": {"hasNextPage": False, "endCursor": None}, "nodes": [commit("other", "2026-11-11T00:00:00Z")]}},
        }
        files = {"rebased": ["a.cs"], "merge": ["a.cs"], "fix": ["c.cs", "b.cs"], "other": ["z.cs"]}
        graphql = threads_graphql({7: [[thread(1), thread(2), thread(3)]], 8: [[thread(4)]]}, histories=histories)

        def api(path):
            if "/commits/" in path:
                return {"files": [{"filename": name} for name in files[path.split("/commits/")[1].split("?")[0]]]}
            return {"body": HOSTED_BODY}

        def pages(path):
            return issue_comments if "/issues/" in path else rows

        findings, _ = report.collect("o/r", datetime(2026, 11, 1, tzinfo=timezone.utc), datetime(2026, 12, 1, tzinfo=timezone.utc),
                                     api=api, pages=pages, graphql=graphql)
        by_id = {f["id"]: f for f in findings}
        self.assertEqual({i: report.worth_investigating(f) for i, f in by_id.items()},
                         {1: "merged_unaddressed", 5: "merged_unaddressed", 2: "possibly_fixed_silently", 3: None, 4: None})
        self.assertEqual({i: report.needs_follow_up(f) for i, f in by_id.items()}, {1: True, 5: False, 2: False, 3: False, 4: False})
        hosted = by_id[1]["follow_up"]
        self.assertEqual((hosted["later_commits_touching_path"], hosted["approved_before_finding"], hosted["hours_from_finding_to_merge"]),
                         ([], True, 6.0))
        self.assertEqual((hosted["review_triggered_by"], by_id[2]["follow_up"]["review_triggered_by"]), ("trigger", None))
        self.assertEqual(by_id[2]["follow_up"]["later_commits_touching_path"], ["fix"])
        summary = report.summarize(findings)
        self.assertEqual((summary["hosted"]["worth_investigating"], summary["ccr"]["worth_investigating"]),
                         ({"merged_unaddressed": 2, "possibly_fixed_silently": 0}, {"merged_unaddressed": 0, "possibly_fixed_silently": 1}))
        self.assertEqual(summary["hosted"]["worth_investigating_by_severity"]["merged_unaddressed"],
                         {"high": 0, "medium": 1, "low": 1, "unrated": 0})
        self.assertEqual((summary["hosted"]["needs_follow_up"], summary["ccr"]["needs_follow_up"]), (1, 0))
        self.assertIn("merged 6.0h after the finding; approved before the finding; /review by trigger", report.follow_up_note(by_id[1]))

    def test_area_and_file_kind(self):
        cases = {
            "src/Components/Components/src/BindConverter.cs": ("Components", "prod"),
            "src/Components/Web.JS/src/Boot.Web.ts": ("Components", "js_ts"),
            "src/Mvc/Mvc.Core/test/Formatters/FooTest.cs": ("Mvc", "test"),
            ".github/workflows/pull-request-review.md": (".github/workflows", "build_ci"),
            ".github/workflows/tests/preflight.test.mjs": (".github/workflows", "test"),
            ".github/copilot-instructions.md": (".github", "build_ci"),
            "eng/skill-evals/outcomes.mjs": ("eng/skill-evals", "build_ci"),
            "docs/BuildFromSource.md": ("docs", "docs"),
            "global.json": ("root", "build_ci"),
            None: ("unknown", "unknown"),
        }
        for path, expected in cases.items():
            self.assertEqual((report.path_area(path), report.path_file_kind(path)), expected, str(path))

    def test_repeated_failure_tagging_and_distinct_prs(self):
        actions = {"login": report.HOSTED_LOGIN, "type": "Bot"}
        rows = [
            comment(1, actions, "**P2 — a**", review=10, pr=101, path="src/Components/src/A.cs"),
            comment(10, HUMAN, "This is intentional.", reply_to=1, pr=101),
            comment(2, actions, "**[DISCARDED] b**", review=10, pr=101, path="src/Components/src/B.cs"),
            comment(3, actions, "**P2 — c**", review=11, pr=102, path="src/Components/test/ATest.cs"),
            comment(30, HUMAN, "False positive.", reply_to=3, pr=102),
            comment(4, actions, "**P2 — d**", review=12, pr=103, path="src/Components/src/C.cs"),
            comment(40, HUMAN, "Fixed.", reply_to=4, pr=103),
        ]
        findings = self.run_collect(rows)
        self.assertEqual([f["id"] for f in report.needs_failure_tags(findings)], [1, 2, 3])
        with tempfile.TemporaryDirectory() as tmp:
            csv_path = Path(tmp) / "failure-tags.csv"
            csv_path.write_text(
                "comment_id,failure_mode,claim_type,owner,note\n"
                "1,missed-caller-check,behavior,repo_guidance,didn't read caller\n"
                "2,missed-caller-check,behavior,repo_guidance,same PR as #1\n"
                "3,Missed-Caller-Check,test,reviewer_product,different PR\n",
                encoding="utf-8",
            )
            report.apply_failure_tags(findings, report.load_failure_tags(csv_path))
            bad_path = Path(tmp) / "bad.csv"
            bad_path.write_text("comment_id,failure_mode,claim_type,owner,note\n1,x,y,bogus,\n", encoding="utf-8")
            with self.assertRaises(ValueError):
                report.load_failure_tags(bad_path)
        self.assertEqual(report.needs_failure_tags(findings), [])
        summary = report.summarize(findings)
        failures = summary["hosted"]["failures"]
        self.assertEqual((failures["total"], failures["wrong"], failures["discarded_by_reviewer"], failures["prs"]), (3, 2, 1, 2))
        self.assertEqual(failures["by_area"]["Components"],
                         {"findings": 4, "failures": 3, "failure_prs": 2, "wrong": 2, "discarded": 1})
        self.assertEqual(failures["by_file_kind"]["prod"], {"findings": 3, "failures": 2, "failure_prs": 1})
        self.assertEqual(failures["by_file_kind"]["test"], {"findings": 1, "failures": 1, "failure_prs": 1})
        self.assertEqual(failures["by_failure_mode"]["missed-caller-check"],
                         {"count": 3, "prs": 2, "owners": {"repo_guidance": 2, "reviewer_product": 1}})
        self.assertEqual(failures["repeated_modes"], ["missed-caller-check"])
        md = report.render_markdown({"repo": "o/r", "since": "s", "until": "u", "collected_at": "c"}, summary, findings)
        self.assertIn("## Repeated failures", md)
        self.assertIn("`missed-caller-check` | hosted | 3 | 2 | yes | repo_guidance (2), reviewer_product (1)", md)


if __name__ == "__main__":    unittest.main()

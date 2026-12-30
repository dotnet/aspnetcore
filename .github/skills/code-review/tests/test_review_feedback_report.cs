#!/usr/bin/env dotnet
#:include ../scripts/review_feedback_report.cs
#:property StartupObject=ReviewFeedback.ReviewFeedbackReportTests

// Offline tests for review_feedback_report.cs.
// Run: dotnet run .github/skills/code-review/tests/test_review_feedback_report.cs

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace ReviewFeedback;

public static class ReviewFeedbackReportTests
{
    private const string HostedBody =
        "<!-- gh-aw-agentic-workflow: ASP.NET Core Pull Request Review, workflow_id: pull-request-review, run: x -->";

    private static JsonObject Human() => new() { ["login"] = "dev", ["type"] = "User" };
    private static JsonObject Bot() => new() { ["login"] = "some-bot[bot]", ["type"] = "Bot" };
    private static JsonObject Ccr() => new() { ["login"] = "Copilot", ["type"] = "Bot" };
    private static JsonObject Actions() => new() { ["login"] = ReviewFeedbackReport.HostedLogin, ["type"] = "Bot" };

    private static JsonObject Comment(
        long id,
        JsonObject user,
        string body,
        string created = "2026-11-10T00:00:00Z",
        long? replyTo = null,
        long? review = null,
        int up = 0,
        int down = 0,
        int pr = 7,
        string path = "a.cs",
        string assoc = "MEMBER")
    {
        return new JsonObject
        {
            ["id"] = id,
            ["user"] = user.DeepClone(),
            ["body"] = body,
            ["created_at"] = created,
            ["in_reply_to_id"] = replyTo,
            ["pull_request_review_id"] = review,
            ["pull_request_url"] = $"https://api.github.com/repos/o/r/pulls/{pr}",
            ["html_url"] = $"https://github.com/o/r/pull/{pr}#discussion_r{id}",
            ["path"] = path,
            ["original_commit_id"] = "abc",
            ["reactions"] = new JsonObject { ["+1"] = up, ["-1"] = down },
            ["author_association"] = assoc,
        };
    }

    private static JsonObject ThreadNode(
        long rootId,
        bool resolved = false,
        bool outdated = false,
        string? resolvedBy = null,
        JsonObject? replyTo = null)
    {
        return new JsonObject
        {
            ["isResolved"] = resolved,
            ["isOutdated"] = outdated,
            ["resolvedBy"] = resolvedBy is not null ? new JsonObject { ["login"] = resolvedBy } : null,
            ["comments"] = new JsonObject
            {
                ["nodes"] = new JsonArray(
                    new JsonObject
                    {
                        ["fullDatabaseId"] = rootId.ToString(CultureInfo.InvariantCulture),
                        ["replyTo"] = replyTo?.DeepClone(),
                    }),
            },
        };
    }

    private static GraphQlFetcher ThreadsGraphQl(
        Dictionary<int, List<object>> pagesByPr,
        string? author = "author",
        Dictionary<int, JsonObject>? histories = null)
    {
        return (_, variables) =>
        {
            var number = (int)variables["number"]!;
            var pull = new JsonObject
            {
                ["author"] = author is not null ? new JsonObject { ["login"] = author } : null,
                ["state"] = "OPEN",
                ["mergedAt"] = null,
            };

            if ((bool)variables["withHistory"]!)
            {
                pull["reviews"] = new JsonObject { ["nodes"] = new JsonArray() };
                pull["commits"] = new JsonObject
                {
                    ["pageInfo"] = new JsonObject { ["hasNextPage"] = false, ["endCursor"] = null },
                    ["nodes"] = new JsonArray(),
                };
                if (histories is not null && histories.TryGetValue(number, out var historyOverride))
                {
                    foreach (var kv in historyOverride)
                    {
                        pull[kv.Key] = kv.Value?.DeepClone();
                    }
                }
            }

            if ((bool)variables["withThreads"]!)
            {
                var pages = pagesByPr.TryGetValue(number, out var configured) ? configured : [new List<JsonObject>()];
                var cursor = variables["threadsCursor"] as string;
                var index = cursor is null ? 0 : int.Parse(cursor, CultureInfo.InvariantCulture);
                var page = pages[index];
                if (page is Exception ex)
                {
                    throw ex;
                }

                var nodes = new JsonArray();
                foreach (var item in (List<JsonObject>)page)
                {
                    nodes.Add(item.DeepClone());
                }

                var more = index + 1 < pages.Count;
                pull["reviewThreads"] = new JsonObject
                {
                    ["pageInfo"] = new JsonObject
                    {
                        ["hasNextPage"] = more,
                        ["endCursor"] = more ? (index + 1).ToString(CultureInfo.InvariantCulture) : null,
                    },
                    ["nodes"] = nodes,
                };
            }

            return Task.FromResult(new JsonObject
            {
                ["repository"] = new JsonObject { ["pullRequest"] = pull },
            });
        };
    }

    private static async Task<List<Finding>> RunCollectAsync(
        List<JsonObject> comments,
        Dictionary<long, List<JsonObject>>? reactions = null,
        string reviewBody = HostedBody,
        GraphQlFetcher? graphql = null,
        Dictionary<long, ManualLabel>? manualLabels = null)
    {
        reactions ??= [];
        PagesFetcher pages = path =>
        {
            if (path.Contains("/reactions", StringComparison.Ordinal))
            {
                var parts = path.Split('/');
                var commentId = long.Parse(parts[^2], CultureInfo.InvariantCulture);
                return Task.FromResult(reactions.TryGetValue(commentId, out var list) ? list : []);
            }

            return Task.FromResult(comments);
        };

        var (findings, _) = await ReviewFeedbackReport.CollectAsync(
            "o/r",
            new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero),
            api: _ => Task.FromResult<JsonNode?>(new JsonObject { ["body"] = reviewBody }),
            pages: pages,
            graphql: graphql ?? ThreadsGraphQl([]),
            manualLabels: manualLabels);

        return findings;
    }

    private static void AssertEqual<T>(T actual, T expected, string? message = null)
    {
        if (!EqualityComparer<T>.Default.Equals(actual, expected))
        {
            throw new InvalidOperationException($"{message ?? "Assertion failed"}: expected <{expected}>, actual <{actual}>");
        }
    }

    private static void AssertSequenceEqual<T>(IEnumerable<T> actual, IEnumerable<T> expected, string? message = null)
    {
        var a = actual.ToList();
        var e = expected.ToList();
        if (!a.SequenceEqual(e))
        {
            throw new InvalidOperationException(
                $"{message ?? "Sequence assertion failed"}: expected [{string.Join(", ", e)}], actual [{string.Join(", ", a)}]");
        }
    }

    private static void AssertTrue(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void AssertThrows<TException>(Action action, string message) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new InvalidOperationException($"Expected {typeof(TException).Name}: {message}");
    }

    private static Task TestAgreeAndWrongPhrasesAsync()
    {
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("Good catch, fixed.", ReviewFeedbackReport.Agree), ["good catch", "fixed"]);
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("This is a false positive.", ReviewFeedbackReport.Wrong), ["false positive"]);
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("yes this is intentional", ReviewFeedbackReport.Wrong), ["this is intentional"]);
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("That's not an issue here", ReviewFeedbackReport.Wrong), ["that's not an issue"]);
        return Task.CompletedTask;
    }

    private static Task TestDeclineAndDeferPhrasesAsync()
    {
        string[] wrongTexts =
        [
            "I investigated this and could not reproduce the claimed deadlock.",
            "I checked this against main and the premise doesn't hold.",
            "I don't think this needs a change.",
            "No synchronization change is needed.",
            "This is intended.",
            "I'd like to keep this as it is.",
        ];
        foreach (var text in wrongTexts)
        {
            AssertTrue(ReviewFeedbackReport.MatchPhrases(text, ReviewFeedbackReport.Wrong).Count > 0, text);
        }

        string[] deferTexts =
        [
            "SDK issue, tracked separately.",
            "I'll handle it in a follow-up to keep this PR scoped.",
            "Deferred",
            "The reviewer suite moved to the follow-up PR #70555.",
        ];
        foreach (var text in deferTexts)
        {
            AssertTrue(ReviewFeedbackReport.MatchPhrases(text, ReviewFeedbackReport.Defer).Count > 0, text);
        }

        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("Fixed; the repro now passes.", ReviewFeedbackReport.Wrong), []);
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("Guarded the deferred cleanup.", ReviewFeedbackReport.Defer), []);
        return Task.CompletedTask;
    }

    private static Task TestTechnicalWordingInFixRepliesIsNotWrongAsync()
    {
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("Addressed. Avoids invalid null checks.", ReviewFeedbackReport.Wrong), []);
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("Warnings that were intentionally suppressed", ReviewFeedbackReport.Wrong), []);
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("Tests verify incorrect alignment fails", ReviewFeedbackReport.Wrong), []);
        return Task.CompletedTask;
    }

    private static Task TestNegationAndQuotesAreIgnoredAsync()
    {
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("This is not fixed yet", ReviewFeedbackReport.Agree), []);
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("I don't agree", ReviewFeedbackReport.Agree), []);
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("> fixed\nlooking", ReviewFeedbackReport.Agree), []);
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("Not wrong. Fixed", ReviewFeedbackReport.Agree), ["fixed"]);
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("I disagree", ReviewFeedbackReport.Agree), []);
        return Task.CompletedTask;
    }

    private static Task TestHostedSeverityTagsAsync()
    {
        var cases = new Dictionary<string, string>
        {
            ["**P1 \u2014 Crash on empty input**"] = "high",
            ["**P2 question \u2014 Is this intended?**"] = "medium",
            ["**[P2][UNRESOLVED] Input may escape**"] = "medium",
            ["**[UNRESOLVED] P3 \u00b7 unresolved \u00b7 Test can stop early**"] = "low",
            ["**Medium \u2014 Disposal can run early.** Details"] = "medium",
            ["**[UNRESOLVED] Timeout may cut off startup** (P2)"] = "medium",
            ["**Title without a tag**\n\n`a.cs:10` \u00b7 **P3**\n\nMinimal repro: x"] = "low",
            ["**Title without a tag**\n\n**Severity:** P2 \u00b7 **Confidence:** unresolved"] = "medium",
            ["High allocation in this loop\n\n> Severity: P1 quoted from elsewhere"] = "unrated",
            [@"**\[P2\] Preserve map keys.** Details"] = "medium",
            [@"**\[P1\]\[UNRESOLVED\] Input may escape**"] = "high",
            [@"**\[UNRESOLVED\] P3 - Test can stop early**"] = "low",
            ["Low-level detail is wrong"] = "unrated",
        };
        foreach (var (body, expected) in cases)
        {
            AssertEqual(ReviewFeedbackReport.FindingSeverity("hosted", body), expected, body);
        }

        AssertEqual(ReviewFeedbackReport.FindingSeverity("ccr", "**P1 \u2014 x**"), null);
        return Task.CompletedTask;
    }

    private static async Task TestLabelsFromPeopleOnlyAsync()
    {
        var findings = await RunCollectAsync(
            [
                Comment(1, Ccr(), "a", up: 1),
                Comment(2, Ccr(), "b", down: 1),
                Comment(3, Ccr(), "c"),
                Comment(30, Human(), "Good catch, thanks", replyTo: 3),
                Comment(4, Ccr(), "d"),
                Comment(40, Bot(), "Fixed", replyTo: 4),
                Comment(41, Human(), "Will look later", replyTo: 4),
                Comment(5, Ccr(), "e", up: 1),
                Comment(50, Human(), "This is by design", replyTo: 5),
                Comment(6, Ccr(), "outside window", created: "2026-12-01T00:00:00Z"),
                Comment(7, Ccr(), "f"),
                Comment(70, Human(), "Fixed.\n\n**🤖 Posted by Perf 2 (AI Agent)**", replyTo: 7),
                Comment(8, Ccr(), "g"),
                Comment(80, Human(), "Valid, will fix in a follow-up PR.", replyTo: 8),
            ],
            reactions: new Dictionary<long, List<JsonObject>>
            {
                [1] = [new JsonObject { ["content"] = "+1", ["user"] = Human() }],
                [2] = [new JsonObject { ["content"] = "-1", ["user"] = Human() }],
                [5] = [new JsonObject { ["content"] = "+1", ["user"] = Bot() }, new JsonObject { ["content"] = "+1", ["user"] = Human() }],
            });

        var labels = findings.ToDictionary(f => f.Id, f => (f.Label, f.ConflictingSignals));
        AssertEqual(labels.Count, 7);
        AssertEqual(labels[1], ("correct", false));
        AssertEqual(labels[2], ("wrong", false));
        AssertEqual(labels[3], ("correct", false));
        AssertEqual(labels[4], ("no_signal", false));
        AssertEqual(labels[5], ("wrong", true));
        AssertEqual(labels[7], ("no_signal", false));
        AssertEqual(labels[8], ("deferred", false));

        AssertSequenceEqual(findings.Single(f => f.Id == 4).UnmatchedReplyUrls, ["https://github.com/o/r/pull/7#discussion_r41"]);
        AssertEqual(findings.Single(f => f.Id == 7).AgentDisposition, "correct");
        AssertSequenceEqual(ReviewFeedbackReport.NeedsLabels(findings).Select(f => f.Id), [4L, 5L]);
    }

    private static async Task TestAgentRepliesAreRecordedSeparatelyFromPeopleAsync()
    {
        const string footer = "\n\n🤖 Posted by Perf 2 (AI Agent)";
        var findings = await RunCollectAsync(
        [
            Comment(1, Ccr(), "a"),
            Comment(10, Human(), "I don't think this allocation can happen." + footer, replyTo: 1),
            Comment(2, Ccr(), "b"),
            Comment(20, Human(), "This is a false positive." + footer, replyTo: 2),
            Comment(21, Human(), "Hmm, let me look.", replyTo: 2),
            Comment(3, Ccr(), "c"),
            Comment(30, Human(), "> 🤖 Posted by Perf 2 (AI Agent)\nGood catch, fixed.", replyTo: 3),
            Comment(4, Ccr(), "d"),
            Comment(40, Human(), "Out of scope for this PR.", replyTo: 4),
            Comment(41, Human(), "Also this is wrong.", replyTo: 4),
        ]);

        var byId = findings.ToDictionary(f => f.Id);
        AssertEqual((byId[1].Label, byId[1].AgentDisposition), ("no_signal", "unmatched"));
        AssertEqual((byId[2].Label, byId[2].AgentDisposition), ("no_signal", "wrong"));
        AssertEqual((byId[3].Label, byId[3].AgentDisposition), ("correct", (string?)null));
        AssertEqual((byId[4].Label, byId[4].ConflictingSignals), ("wrong", true));
        AssertSequenceEqual(ReviewFeedbackReport.NeedsLabels(findings).Select(f => f.Id), [1L, 2L, 4L]);
        AssertSequenceEqual(
            new[] { 1L, 2L }.Select(id => ReviewFeedbackReport.NoSignalBucket(byId[id])),
            ["agent_reply_unmatched", "unmatched_human_reply"]);
    }

    private static async Task TestHandLabelsOverridePhraseLabelsAsync()
    {
        var findings = await RunCollectAsync([Comment(1, Ccr(), "a"), Comment(10, Human(), "Hmm, see the docs.", replyTo: 1)]);
        var tempDir = Directory.CreateTempSubdirectory("review-feedback-test-");
        try
        {
            var path = Path.Combine(tempDir.FullName, "labels.csv");
            File.WriteAllText(path, "comment_id,label,note\n1,wrong,docs contradict the claim\n2,,\n", Encoding.UTF8);
            ReviewFeedbackReport.ApplyLabels(findings, ReviewFeedbackReport.LoadLabels(path));
            AssertEqual((findings[0].Label, findings[0].LabelSource), ("wrong", "manual"));
            AssertSequenceEqual(ReviewFeedbackReport.NeedsLabels(findings).Select(f => f.Id), Array.Empty<long>());

            File.WriteAllText(path, "comment_id,label,note\n1,maybe,\n", Encoding.UTF8);
            AssertThrows<ArgumentException>(() => ReviewFeedbackReport.LoadLabels(path), "unknown label should throw");
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    private static async Task TestHostedRequiresWorkflowMarkerAndTracksDiscardsAsync()
    {
        List<JsonObject> rows =
        [
            Comment(1, Actions(), "**P1 real**", review: 10),
            Comment(2, Actions(), "**[DISCARDED] x**", review: 10),
            Comment(3, Actions(), @"**\[DISCARDED\] y**", review: 10),
        ];

        var findings = await RunCollectAsync(rows);
        AssertSequenceEqual(
            findings.Select(f => (f.Reviewer, f.Label)),
            [("hosted", "no_signal"), ("hosted", "discarded_by_reviewer"), ("hosted", "discarded_by_reviewer")]);

        AssertEqual((await RunCollectAsync(rows, reviewBody: "Some other workflow")).Count, 0);

        const string callId = "[gh-aw-workflow-call-id]: # \"dotnet%2Faspnetcore%2Fpull-request-review\"";
        AssertEqual((await RunCollectAsync(rows, reviewBody: callId)).Count, 3);
    }

    private static async Task TestThreadStateSplitsNoSignalFindingsAsync()
    {
        const long big = 5_000_000_000L;
        var rows = new long[] { 1, 2, 3, 4, 5, big }.Select(id => Comment(id, Ccr(), id.ToString(CultureInfo.InvariantCulture))).ToList();
        rows.Add(Comment(8, Ccr(), "other pr", pr: 8));
        rows.Add(Comment(9, Ccr(), "missing pr", pr: 9));

        var graphql = ThreadsGraphQl(new Dictionary<int, List<object>>
        {
            [7] =
            [
                new List<JsonObject>
                {
                    ThreadNode(1, resolved: true, outdated: true, resolvedBy: "author"),
                    ThreadNode(2, resolved: true, resolvedBy: "maint"),
                },
                new List<JsonObject>
                {
                    ThreadNode(3, outdated: true),
                    ThreadNode(4),
                    ThreadNode(5, replyTo: new JsonObject { ["id"] = "x" }),
                    ThreadNode(big, resolved: true),
                },
            ],
            [8] = [new List<JsonObject> { ThreadNode(8) }, new InvalidOperationException("page 2 failed")],
            [9] = [new KeyNotFoundException("PR #9 not found")],
        });

        var findings = await RunCollectAsync(rows, graphql: graphql);
        var buckets = findings.ToDictionary(f => f.Id, ReviewFeedbackReport.NoSignalBucket);
        AssertEqual(buckets[1], "resolved_by_pr_author");
        AssertEqual(buckets[2], "resolved_by_other");
        AssertEqual(buckets[3], "outdated_only");
        AssertEqual(buckets[4], "silent");
        AssertEqual(buckets[5], "thread_unknown");
        AssertEqual(buckets[big], "resolved_by_unknown");
        AssertEqual(buckets[8], "thread_unknown");
        AssertEqual(buckets[9], "thread_unknown");

        var (_, errors) = await ReviewFeedbackReport.CollectAsync(
            "o/r",
            new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero),
            api: _ => Task.FromResult<JsonNode?>(new JsonObject()),
            pages: _ => Task.FromResult(rows),
            graphql: graphql);
        AssertSequenceEqual(errors.Keys.Order(), [8, 9]);

        var summary = ReviewFeedbackReport.Summarize(findings)["ccr"];
        AssertEqual(summary.NoSignalBreakdown.Values.Sum(), summary.NoSignal);
        AssertEqual(summary.ThreadStateUnknown, 3);
    }

    private static async Task TestLabelRoleRecordsWhoGaveTheLabelAsync()
    {
        var author = new JsonObject { ["login"] = "author", ["type"] = "User" };
        List<JsonObject> rows =
        [
            Comment(1, Ccr(), "a"), Comment(10, author, "Fixed.", replyTo: 1, assoc: "CONTRIBUTOR"),
            Comment(2, Ccr(), "b"), Comment(20, author, "Fixed.", replyTo: 2, assoc: "MEMBER"),
            Comment(3, Ccr(), "c"), Comment(30, author, "Fixed.", replyTo: 3, assoc: "NONE"),
            Comment(31, Human(), "Good catch.", replyTo: 3, assoc: "COLLABORATOR"),
            Comment(4, Ccr(), "d"), Comment(40, Human(), "Good catch.", replyTo: 4, assoc: "MEMBER"),
            Comment(41, author, "This is by design.", replyTo: 4, assoc: "CONTRIBUTOR"),
            Comment(5, Ccr(), "e", up: 1),
            Comment(6, Ccr(), "f"), Comment(60, Human(), "Hmm.", replyTo: 6),
        ];

        var findings = await RunCollectAsync(
            rows,
            reactions: new Dictionary<long, List<JsonObject>>
            {
                [5] = [new JsonObject { ["content"] = "+1", ["user"] = Human() }],
            });

        var actual = findings.ToDictionary(f => f.Id, f => (f.Label, ReviewFeedbackReport.LabelRole(f)));
        AssertEqual(actual[1], ("correct", "pr_author"));
        AssertEqual(actual[2], ("correct", "pr_author_maintainer"));
        AssertEqual(actual[3], ("correct", "maintainer"));
        AssertEqual(actual[4], ("wrong", "pr_author"));
        AssertEqual(actual[5], ("correct", "reaction"));
        AssertEqual(actual[6], ("no_signal", (string?)null));

        var roles = ReviewFeedbackReport.Summarize(findings)["ccr"].LabelRoles;
        AssertEqual((roles["correct"]["pr_author"], roles["correct"]["maintainer"], roles["wrong"]["pr_author"]), (1, 1, 1));

        var unknown = await RunCollectAsync(rows.Take(2).ToList(), graphql: ThreadsGraphQl([], author: null));
        AssertEqual(ReviewFeedbackReport.LabelRole(unknown[0]), "unknown");
        unknown[0].Label = "wrong";
        unknown[0].LabelSource = "manual";
        AssertEqual(ReviewFeedbackReport.LabelRole(unknown[0]), "hand_label");
    }

    private static async Task TestUnknownPrAuthorIsNotResolvedByOtherAsync()
    {
        var findings = await RunCollectAsync(
            [Comment(1, Ccr(), "a")],
            graphql: ThreadsGraphQl(
                new Dictionary<int, List<object>>
                {
                    [7] = [new List<JsonObject> { ThreadNode(1, resolved: true, resolvedBy: "dev") }],
                },
                author: null));

        AssertEqual(ReviewFeedbackReport.NoSignalBucket(findings[0]), "resolved_by_unknown");
    }

    private static async Task TestFollowUpMarksFindingsWorthInvestigatingAsync()
    {
        const string t = "2026-11-10T12:00:00Z";
        List<JsonObject> rows =
        [
            Comment(1, Actions(), "**P2 \u2014 a**", created: t, review: 10),
            Comment(5, Actions(), "**P3 \u2014 e**", created: t, review: 10, path: "e.cs"),
            Comment(2, Ccr(), "b", created: t, path: "b.cs"),
            Comment(3, Ccr(), "c", created: t),
            Comment(30, Human(), "Hmm, see the docs.", replyTo: 3),
            Comment(4, Ccr(), "d", created: t, pr: 8),
        ];

        List<JsonObject> issueComments =
        [
            new JsonObject { ["user"] = new JsonObject { ["login"] = "early", ["type"] = "User" }, ["body"] = "/review", ["created_at"] = "2026-11-09T00:00:00Z" },
            new JsonObject { ["user"] = new JsonObject { ["login"] = "trigger", ["type"] = "User" }, ["body"] = " /review please", ["created_at"] = "2026-11-10T11:00:00Z" },
            new JsonObject { ["user"] = new JsonObject { ["login"] = "late", ["type"] = "User" }, ["body"] = "/review", ["created_at"] = "2026-11-10T13:00:00Z" },
        ];

        static JsonObject CommitNode(string oid, string authored, int parents = 1) => new()
        {
            ["commit"] = new JsonObject
            {
                ["oid"] = oid,
                ["authoredDate"] = authored,
                ["parents"] = new JsonObject { ["totalCount"] = parents },
            },
        };

        var histories = new Dictionary<int, JsonObject>
        {
            [7] = new JsonObject
            {
                ["state"] = "MERGED",
                ["mergedAt"] = "2026-11-10T18:00:00Z",
                ["reviews"] = new JsonObject
                {
                    ["nodes"] = new JsonArray(new JsonObject { ["submittedAt"] = "2026-11-10T11:30:00Z" }),
                },
                ["commits"] = new JsonObject
                {
                    ["pageInfo"] = new JsonObject { ["hasNextPage"] = false, ["endCursor"] = null },
                    ["nodes"] = new JsonArray(
                        CommitNode("rebased", "2026-11-10T10:00:00Z"),
                        CommitNode("merge", "2026-11-10T14:00:00Z", parents: 2),
                        CommitNode("fix", "2026-11-10T15:00:00Z")),
                },
            },
            [8] = new JsonObject
            {
                ["state"] = "OPEN",
                ["mergedAt"] = null,
                ["reviews"] = new JsonObject { ["nodes"] = new JsonArray() },
                ["commits"] = new JsonObject
                {
                    ["pageInfo"] = new JsonObject { ["hasNextPage"] = false, ["endCursor"] = null },
                    ["nodes"] = new JsonArray(CommitNode("other", "2026-11-11T00:00:00Z")),
                },
            },
        };

        var files = new Dictionary<string, string[]>
        {
            ["rebased"] = ["a.cs"],
            ["merge"] = ["a.cs"],
            ["fix"] = ["c.cs", "b.cs"],
            ["other"] = ["z.cs"],
        };

        var graphql = ThreadsGraphQl(
            new Dictionary<int, List<object>>
            {
                [7] = [new List<JsonObject> { ThreadNode(1), ThreadNode(2), ThreadNode(3) }],
                [8] = [new List<JsonObject> { ThreadNode(4) }],
            },
            histories: histories);

        ApiFetcher api = path =>
        {
            if (path.Contains("/commits/", StringComparison.Ordinal))
            {
                var oid = path.Split("/commits/")[1].Split('?')[0];
                var fileArray = new JsonArray();
                foreach (var name in files[oid])
                {
                    fileArray.Add((JsonNode)new JsonObject { ["filename"] = name });
                }

                return Task.FromResult<JsonNode?>(new JsonObject { ["files"] = fileArray });
            }

            return Task.FromResult<JsonNode?>(new JsonObject { ["body"] = HostedBody });
        };

        PagesFetcher pages = path => Task.FromResult(path.Contains("/issues/", StringComparison.Ordinal) ? issueComments : rows);

        var (findings, _) = await ReviewFeedbackReport.CollectAsync(
            "o/r",
            new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero),
            api: api,
            pages: pages,
            graphql: graphql);

        var byId = findings.ToDictionary(f => f.Id);
        AssertEqual(ReviewFeedbackReport.WorthInvestigating(byId[1]), "merged_unaddressed");
        AssertEqual(ReviewFeedbackReport.WorthInvestigating(byId[5]), "merged_unaddressed");
        AssertEqual(ReviewFeedbackReport.WorthInvestigating(byId[2]), "possibly_fixed_silently");
        AssertEqual(ReviewFeedbackReport.WorthInvestigating(byId[3]), null);
        AssertEqual(ReviewFeedbackReport.WorthInvestigating(byId[4]), null);

        AssertEqual(ReviewFeedbackReport.NeedsFollowUp(byId[1]), true);
        AssertEqual(ReviewFeedbackReport.NeedsFollowUp(byId[5]), false);
        AssertEqual(ReviewFeedbackReport.NeedsFollowUp(byId[2]), false);
        AssertEqual(ReviewFeedbackReport.NeedsFollowUp(byId[3]), false);
        AssertEqual(ReviewFeedbackReport.NeedsFollowUp(byId[4]), false);

        var hosted = byId[1].FollowUp!;
        AssertSequenceEqual(hosted.LaterCommitsTouchingPath!, Array.Empty<string>());
        AssertEqual(hosted.ApprovedBeforeFinding, true);
        AssertEqual(hosted.HoursFromFindingToMerge, 6.0);
        AssertEqual(hosted.ReviewTriggeredBy, "trigger");
        AssertEqual(byId[2].FollowUp!.ReviewTriggeredBy, null);
        AssertSequenceEqual(byId[2].FollowUp!.LaterCommitsTouchingPath!, ["fix"]);

        var summary = ReviewFeedbackReport.Summarize(findings);
        AssertEqual(summary["hosted"].WorthInvestigating["merged_unaddressed"], 2);
        AssertEqual(summary["hosted"].WorthInvestigating["possibly_fixed_silently"], 0);
        AssertEqual(summary["ccr"].WorthInvestigating["merged_unaddressed"], 0);
        AssertEqual(summary["ccr"].WorthInvestigating["possibly_fixed_silently"], 1);

        var mergedBySev = summary["hosted"].WorthInvestigatingBySeverity!["merged_unaddressed"];
        AssertEqual((mergedBySev["high"], mergedBySev["medium"], mergedBySev["low"], mergedBySev["unrated"]), (0, 1, 1, 0));
        AssertEqual((summary["hosted"].NeedsFollowUp, summary["ccr"].NeedsFollowUp), (1, 0));
        AssertTrue(
            ReviewFeedbackReport.FollowUpNote(byId[1]).Contains("merged 6.0h after the finding; approved before the finding; /review by trigger", StringComparison.Ordinal),
            "Unexpected follow-up note");
    }

    private static Task TestAreaAndFileKindAsync()
    {
        var cases = new (string? Path, string Area, string Kind)[]
        {
            ("src/Components/Components/src/BindConverter.cs", "Components", "prod"),
            ("src/Components/Web.JS/src/Boot.Web.ts", "Components", "js_ts"),
            ("src/Mvc/Mvc.Core/test/Formatters/FooTest.cs", "Mvc", "test"),
            (".github/workflows/pull-request-review.md", ".github/workflows", "build_ci"),
            (".github/workflows/tests/preflight.test.mjs", ".github/workflows", "test"),
            (".github/copilot-instructions.md", ".github", "build_ci"),
            ("eng/skill-evals/outcomes.mjs", "eng/skill-evals", "build_ci"),
            ("docs/BuildFromSource.md", "docs", "docs"),
            ("global.json", "root", "build_ci"),
            (null, "unknown", "unknown"),
        };

        foreach (var (path, area, kind) in cases)
        {
            AssertEqual((ReviewFeedbackReport.PathArea(path), ReviewFeedbackReport.PathFileKind(path)), (area, kind), path ?? "<null>");
        }

        return Task.CompletedTask;
    }

    private static async Task TestRepeatedFailureTaggingAndDistinctPrsAsync()
    {
        List<JsonObject> rows =
        [
            Comment(1, Actions(), "**P2 — a**", review: 10, pr: 101, path: "src/Components/src/A.cs"),
            Comment(10, Human(), "This is intentional.", replyTo: 1, pr: 101),
            Comment(2, Actions(), "**[DISCARDED] b**", review: 10, pr: 101, path: "src/Components/src/B.cs"),
            Comment(3, Actions(), "**P2 — c**", review: 11, pr: 102, path: "src/Components/test/ATest.cs"),
            Comment(30, Human(), "False positive.", replyTo: 3, pr: 102),
            Comment(4, Actions(), "**P2 — d**", review: 12, pr: 103, path: "src/Components/src/C.cs"),
            Comment(40, Human(), "Fixed.", replyTo: 4, pr: 103),
        ];

        var findings = await RunCollectAsync(rows);
        AssertSequenceEqual(ReviewFeedbackReport.NeedsFailureTags(findings).Select(f => f.Id), [1L, 2L, 3L]);

        var tempDir = Directory.CreateTempSubdirectory("review-feedback-tags-");
        try
        {
            var csvPath = Path.Combine(tempDir.FullName, "failure-tags.csv");
            File.WriteAllText(
                csvPath,
                "comment_id,failure_mode,claim_type,owner,note\n" +
                "1,missed-caller-check,behavior,repo_guidance,didn't read caller\n" +
                "2,missed-caller-check,behavior,repo_guidance,same PR as #1\n" +
                "3,Missed-Caller-Check,test,reviewer_product,different PR\n",
                Encoding.UTF8);
            ReviewFeedbackReport.ApplyFailureTags(findings, ReviewFeedbackReport.LoadFailureTags(csvPath));

            var badPath = Path.Combine(tempDir.FullName, "bad.csv");
            File.WriteAllText(badPath, "comment_id,failure_mode,claim_type,owner,note\n1,x,y,bogus,\n", Encoding.UTF8);
            AssertThrows<ArgumentException>(() => ReviewFeedbackReport.LoadFailureTags(badPath), "unknown owner should throw");
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }

        AssertSequenceEqual(ReviewFeedbackReport.NeedsFailureTags(findings).Select(f => f.Id), Array.Empty<long>());

        var summary = ReviewFeedbackReport.Summarize(findings);
        var failures = summary["hosted"].Failures;
        AssertEqual((failures.Total, failures.Wrong, failures.DiscardedByReviewer, failures.Prs), (3, 2, 1, 2));

        var comp = failures.ByArea["Components"];
        AssertEqual((comp.Findings, comp.Failures, comp.FailurePrs, comp.Wrong, comp.Discarded), (4, 3, 2, 2, 1));

        var prod = failures.ByFileKind["prod"];
        AssertEqual((prod.Findings, prod.Failures, prod.FailurePrs), (3, 2, 1));

        var testKind = failures.ByFileKind["test"];
        AssertEqual((testKind.Findings, testKind.Failures, testKind.FailurePrs), (1, 1, 1));

        var mode = failures.ByFailureMode["missed-caller-check"];
        AssertEqual((mode.Count, mode.Prs), (3, 2));
        AssertEqual(mode.Owners["repo_guidance"], 2);
        AssertEqual(mode.Owners["reviewer_product"], 1);
        AssertSequenceEqual(failures.RepeatedModes, ["missed-caller-check"]);

        var meta = new ReportMeta
        {
            Repo = "o/r",
            Since = "s",
            Until = "u",
            CollectedAt = "c",
            ThreadErrors = [],
            AgreePatterns = ReviewFeedbackReport.AgreePatterns,
            WrongPatterns = ReviewFeedbackReport.WrongPatterns,
            DeferPatterns = ReviewFeedbackReport.DeferPatterns,
        };
        var md = ReviewFeedbackReport.RenderMarkdown(meta, summary, findings);
        AssertTrue(md.Contains("## Repeated failures", StringComparison.Ordinal), "Missing Repeated failures heading");
        AssertTrue(
            md.Contains("`missed-caller-check` | hosted | 3 | 2 | yes | repo_guidance (2), reviewer_product (1)", StringComparison.Ordinal),
            "Missing repeated failure mode row");
    }

    private static async Task TestReportCountsUnclassifiedRepliesAsync()
    {
        var findings = await RunCollectAsync(
            [
                Comment(1, Actions(), "**P2 \u2014 a**", review: 10),
                Comment(10, Human(), "The caller already handles that case.", replyTo: 1),
                Comment(2, Actions(), "**P2 \u2014 b**", review: 10),
            ]);
        var meta = new ReportMeta
        {
            Repo = "o/r",
            Since = "s",
            Until = "u",
            CollectedAt = "c",
            ThreadErrors = [],
            AgreePatterns = ReviewFeedbackReport.AgreePatterns,
            WrongPatterns = ReviewFeedbackReport.WrongPatterns,
            DeferPatterns = ReviewFeedbackReport.DeferPatterns,
        };

        var md = ReviewFeedbackReport.RenderMarkdown(meta, ReviewFeedbackReport.Summarize(findings), findings);

        AssertTrue(md.Contains("| No signal | Unclassified reply |", StringComparison.Ordinal), "Missing unclassified reply column");
        AssertTrue(md.Contains("| hosted | 2 | 0 | 0 | 0 | 2 | 1 | 0 | 0 | 0 |", StringComparison.Ordinal), "Missing unclassified reply count");
    }

    private static Task TestDiscourseNoPrefixHandlingAsync()
    {
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("No, this is intentional.", ReviewFeedbackReport.Wrong), ["this is intentional"]);
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("No, this is wrong.", ReviewFeedbackReport.Wrong), ["this is wrong"]);
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("No, false positive.", ReviewFeedbackReport.Wrong), ["false positive"]);
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("No \u2014 by design.", ReviewFeedbackReport.Wrong), ["by design"]);
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("Thanks for checking. No, this is wrong.", ReviewFeedbackReport.Wrong), ["this is wrong"]);
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("No, out of scope.", ReviewFeedbackReport.Defer), ["out of scope"]);

        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("No, not a false positive.", ReviewFeedbackReport.Wrong), []);
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("No false positive here.", ReviewFeedbackReport.Wrong), []);

        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("No, it's already fixed.", ReviewFeedbackReport.Agree), []);
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("No, fixed.", ReviewFeedbackReport.Agree), []);
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("No, good catch.", ReviewFeedbackReport.Agree), []);
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("No, not fixed.", ReviewFeedbackReport.Agree), []);
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("Not, however, fixed.", ReviewFeedbackReport.Agree), []);

        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("No, that's wrong. Fixed the typo.", ReviewFeedbackReport.Wrong), ["that's wrong"]);
        AssertSequenceEqual(ReviewFeedbackReport.MatchPhrases("No, that's wrong. Fixed the typo.", ReviewFeedbackReport.Agree), ["fixed"]);
        return Task.CompletedTask;
    }

    private static async Task TestAgentOnlyDeclinesAndDefersEnterNeedsLabelsAsync()
    {
        const string footer = "\n\n🤖 Posted by Perf 2 (AI Agent)";
        List<JsonObject> comments =
        [
            Comment(1, Ccr(), "a"),
            Comment(10, Human(), "This is a false positive." + footer, replyTo: 1),
            Comment(2, Ccr(), "b"),
            Comment(20, Human(), "Out of scope for this PR." + footer, replyTo: 2),
            Comment(3, Ccr(), "c"),
            Comment(30, Human(), "Good catch, fixed." + footer, replyTo: 3),
        ];

        var findings = await RunCollectAsync(comments);
        AssertSequenceEqual(ReviewFeedbackReport.NeedsLabels(findings).Select(f => f.Id), [1L, 2L]);

        var tempDir = Directory.CreateTempSubdirectory("review-feedback-agent-queue-");
        try
        {
            var exitCode = await ReviewFeedbackReport.RunAsync(
                ["--repo", "o/r", "--since", "2026-11-01T00:00:00Z", "--until", "2026-12-01T00:00:00Z", "--output-dir", tempDir.FullName],
                api: _ => Task.FromResult<JsonNode?>(new JsonObject { ["body"] = HostedBody }),
                pages: path => Task.FromResult(path.Contains("/pulls/comments", StringComparison.Ordinal) ? comments : []),
                graphql: ThreadsGraphQl([]));

            AssertEqual(exitCode, 0);
            var csvText = File.ReadAllText(Path.Combine(tempDir.FullName, "needs-labels.csv"));
            AssertTrue(csvText.Contains("agent_disposition,matched_agent_replies", StringComparison.Ordinal), "Missing new needs-labels.csv columns");
            AssertTrue(csvText.Contains(",wrong,https://github.com/o/r/pull/7#discussion_r10", StringComparison.Ordinal), "Missing agent-declined row evidence");
            AssertTrue(csvText.Contains(",deferred,https://github.com/o/r/pull/7#discussion_r20", StringComparison.Ordinal), "Missing agent-deferred row evidence");
            AssertTrue(!csvText.Contains("#discussion_r3,", StringComparison.Ordinal), "Agent-accepted finding should not enter needs-labels.csv");
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    private static async Task TestHandLabelOverrideToNoSignalEnrichesFollowUpAsync()
    {
        List<JsonObject> comments =
        [
            Comment(1, Actions(), "**P1 — Crash**", review: 10, up: 1, pr: 42, path: "src/a.cs"),
            Comment(2, Actions(), "**P1 — Leak**", review: 10, pr: 42, path: "src/b.cs"),
            Comment(20, Human(), "Fixed.", replyTo: 2, pr: 42, path: "src/b.cs"),
        ];

        var reactions = new Dictionary<long, List<JsonObject>>
        {
            [1] = [new JsonObject { ["content"] = "+1", ["user"] = Human() }],
        };

        var graphql = ThreadsGraphQl(
            new Dictionary<int, List<object>>
            {
                [42] = [new List<JsonObject> { ThreadNode(1), ThreadNode(2) }],
            },
            author: "author",
            histories: new Dictionary<int, JsonObject>
            {
                [42] = new JsonObject
                {
                    ["state"] = "MERGED",
                    ["mergedAt"] = "2026-11-11T00:00:00Z",
                },
            });

        var manualLabels = new Dictionary<long, ManualLabel>
        {
            [1] = new ManualLabel("no_signal", "accidental thumbs-up"),
            [2] = new ManualLabel("no_signal", "reply was unclear"),
        };

        var findings = await RunCollectAsync(comments, reactions: reactions, graphql: graphql, manualLabels: manualLabels);
        var byId = findings.ToDictionary(f => f.Id);

        AssertEqual(byId[1].Label, "no_signal");
        AssertEqual(byId[1].LabelSource, "manual");
        AssertEqual(ReviewFeedbackReport.LabelRole(byId[1]), null);
        AssertTrue(byId[1].FollowUp is not null, "Overridden reaction-only finding must have FollowUp");
        AssertEqual(byId[1].FollowUp!.PrState, "merged");
        AssertEqual(ReviewFeedbackReport.NoSignalBucket(byId[1]), "silent");
        AssertEqual(ReviewFeedbackReport.WorthInvestigating(byId[1]), "merged_unaddressed");
        AssertTrue(ReviewFeedbackReport.NeedsFollowUp(byId[1]), "High-severity merged finding overridden to no_signal should need follow-up");

        AssertEqual(byId[2].Label, "no_signal");
        AssertEqual(ReviewFeedbackReport.NoSignalBucket(byId[2]), "human_reply_overridden");
        AssertEqual(ReviewFeedbackReport.WorthInvestigating(byId[2]), null);
        AssertTrue(!ReviewFeedbackReport.NeedsFollowUp(byId[2]), "Matched human reply overridden to no_signal must not need follow-up");
    }

    private static async Task TestInputOutputPathCollisionIsRejectedWithoutWritingAsync()
    {
        var tempDir = Directory.CreateTempSubdirectory("review-feedback-collision-");
        try
        {
            var labelsFile = Path.Combine(tempDir.FullName, "needs-labels.csv");
            const string originalLabels = "comment_id,label,note\n1,wrong,saved decision\n";
            File.WriteAllText(labelsFile, originalLabels, Encoding.UTF8);

            var tagsFile = Path.Combine(tempDir.FullName, "needs-failure-tags.csv");
            const string originalTags = "comment_id,failure_mode,claim_type,owner,note\n1,mode,behavior,repo_guidance,saved tag\n";
            File.WriteAllText(tagsFile, originalTags, Encoding.UTF8);

            var apiCalled = false;
            PagesFetcher failIfCalled = _ =>
            {
                apiCalled = true;
                throw new InvalidOperationException("API should not be called on path collision");
            };

            var labelsExit = await ReviewFeedbackReport.RunAsync(
                ["--since", "2026-11-01T00:00:00Z", "--output-dir", tempDir.FullName, "--labels", labelsFile],
                pages: failIfCalled);
            AssertEqual(labelsExit, 2, "Colliding --labels should return exit code 2");
            AssertTrue(!apiCalled, "Colliding --labels must fail before calling API");
            AssertEqual(File.ReadAllText(labelsFile), originalLabels, "Colliding --labels file must remain untouched");

            var tagsExit = await ReviewFeedbackReport.RunAsync(
                ["--since", "2026-11-01T00:00:00Z", "--output-dir", tempDir.FullName, "--failure-tags", tagsFile],
                pages: failIfCalled);
            AssertEqual(tagsExit, 2, "Colliding --failure-tags should return exit code 2");
            AssertTrue(!apiCalled, "Colliding --failure-tags must fail before calling API");
            AssertEqual(File.ReadAllText(tagsFile), originalTags, "Colliding --failure-tags file must remain untouched");

            var findingsCollision = Path.Combine(tempDir.FullName, "findings.json");
            AssertThrows<ArgumentException>(
                () => ReviewFeedbackReport.ValidateInputOutputPaths(tempDir.FullName, findingsCollision, null),
                "Colliding with findings.json should throw");
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    private static async Task TestSourceGeneratedJsonAndGraphQlPayloadAsync()
    {
        var parented = new JsonObject { ["child"] = new JsonObject { ["k"] = "v" } };
        var payload = ReviewFeedbackReport.BuildGraphQlPayload(
            "query($n: Int!) { node(id: $n) { id } }",
            new Dictionary<string, object?>
            {
                ["owner"] = "dotnet",
                ["number"] = 42,
                ["big"] = 99L,
                ["flag"] = true,
                ["cursor"] = null,
                ["nested"] = parented["child"],
            });

        var parsed = JsonNode.Parse(payload)!.AsObject();
        AssertEqual(parsed["query"]!.GetValue<string>(), "query($n: Int!) { node(id: $n) { id } }");
        var vars = parsed["variables"]!.AsObject();
        AssertEqual(vars["owner"]!.GetValue<string>(), "dotnet");
        AssertEqual(vars["number"]!.GetValue<int>(), 42);
        AssertEqual(vars["big"]!.GetValue<long>(), 99L);
        AssertEqual(vars["flag"]!.GetValue<bool>(), true);
        AssertEqual(vars["cursor"], null);
        AssertEqual(vars["nested"]!["k"]!.GetValue<string>(), "v");

        AssertThrows<NotSupportedException>(
            () => ReviewFeedbackReport.BuildGraphQlPayload("q", new Dictionary<string, object?> { ["bad"] = new object() }),
            "Unsupported GraphQL variable type should throw");

        List<JsonObject> comments =
        [
            Comment(1, Actions(), "**P2 — Check**", review: 10, pr: 50, path: "src/x.cs"),
        ];
        var tempDir = Directory.CreateTempSubdirectory("review-feedback-json-");
        try
        {
            var exitCode = await ReviewFeedbackReport.RunAsync(
                ["--repo", "o/r", "--since", "2026-11-01T00:00:00Z", "--until", "2026-12-01T00:00:00Z", "--output-dir", tempDir.FullName],
                api: _ => Task.FromResult<JsonNode?>(new JsonObject { ["body"] = HostedBody }),
                pages: path => Task.FromResult(path.Contains("/pulls/comments", StringComparison.Ordinal) ? comments : []),
                graphql: (_, _) => Task.FromException<JsonObject>(new InvalidOperationException("boom")));

            AssertEqual(exitCode, 0);
            var findingsDoc = JsonNode.Parse(File.ReadAllText(Path.Combine(tempDir.FullName, "findings.json")))!.AsObject();
            AssertTrue(findingsDoc["meta"] is JsonObject, "findings.json must have lowercase 'meta'");
            AssertTrue(findingsDoc["findings"] is JsonArray, "findings.json must have lowercase 'findings'");
            var followUp = findingsDoc["findings"]![0]!["follow_up"]!.AsObject();
            AssertEqual(followUp.Count, 1);
            AssertTrue(followUp["error"]!.GetValue<string>().Contains("boom", StringComparison.Ordinal), "Expected follow_up error");

            var summaryDoc = JsonNode.Parse(File.ReadAllText(Path.Combine(tempDir.FullName, "summary.json")))!.AsObject();
            AssertTrue(summaryDoc["meta"] is JsonObject, "summary.json must have lowercase 'meta'");
            AssertTrue(summaryDoc["summary"] is JsonObject, "summary.json must have lowercase 'summary'");
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    private static Task TestEmptyGhTokenFallsBackToGitHubTokenAsync()
    {
        var cliCalls = 0;
        var token = ReviewFeedbackReport.ResolveGitHubToken(
            name => name switch
            {
                "GH_TOKEN" => "",
                "GITHUB_TOKEN" => "  github-token-from-empty-gh  ",
                _ => null,
            },
            () =>
            {
                cliCalls++;
                return "cli-token";
            });

        AssertEqual(token, "github-token-from-empty-gh", "Empty GH_TOKEN should fall through to GITHUB_TOKEN");
        AssertEqual(cliCalls, 0, "Empty GH_TOKEN with valid GITHUB_TOKEN should not invoke gh");
        return Task.CompletedTask;
    }

    private static Task TestWhitespaceGhTokenFallsBackToGitHubTokenAsync()
    {
        var cliCalls = 0;
        var token = ReviewFeedbackReport.ResolveGitHubToken(
            name => name switch
            {
                "GH_TOKEN" => " \t\r\n ",
                "GITHUB_TOKEN" => "github-token-from-ws-gh",
                _ => null,
            },
            () =>
            {
                cliCalls++;
                return "cli-token";
            });

        AssertEqual(token, "github-token-from-ws-gh", "Whitespace GH_TOKEN should fall through to GITHUB_TOKEN");
        AssertEqual(cliCalls, 0, "Whitespace GH_TOKEN with valid GITHUB_TOKEN should not invoke gh");
        return Task.CompletedTask;
    }

    private static Task TestGitHubTokenPrecedenceAndCliFallbackAsync()
    {
        var cliCalls = 0;
        string ReadCli()
        {
            cliCalls++;
            return "  cli-token\n";
        }

        var primaryGh = ReviewFeedbackReport.ResolveGitHubToken(
            name => name switch
            {
                "GH_TOKEN" => " primary-gh-token ",
                "GITHUB_TOKEN" => "secondary-github-token",
                _ => null,
            },
            ReadCli);
        AssertEqual(primaryGh, "primary-gh-token", "Non-whitespace GH_TOKEN should take precedence over GITHUB_TOKEN");
        AssertEqual(cliCalls, 0, "Valid GH_TOKEN should not invoke gh");

        var bothEmpty = ReviewFeedbackReport.ResolveGitHubToken(
            name => name switch
            {
                "GH_TOKEN" => "",
                "GITHUB_TOKEN" => "   ",
                _ => null,
            },
            ReadCli);
        AssertEqual(bothEmpty, "cli-token", "Empty/whitespace GH_TOKEN and GITHUB_TOKEN should fall back to gh auth token");
        AssertEqual(cliCalls, 1, "Fallback should invoke gh auth token once");

        return Task.CompletedTask;
    }

    public static async Task<int> Main()
    {
        (string Name, Func<Task> Run)[] tests =
        [
            (nameof(TestAgreeAndWrongPhrasesAsync), TestAgreeAndWrongPhrasesAsync),
            (nameof(TestDeclineAndDeferPhrasesAsync), TestDeclineAndDeferPhrasesAsync),
            (nameof(TestTechnicalWordingInFixRepliesIsNotWrongAsync), TestTechnicalWordingInFixRepliesIsNotWrongAsync),
            (nameof(TestNegationAndQuotesAreIgnoredAsync), TestNegationAndQuotesAreIgnoredAsync),
            (nameof(TestHostedSeverityTagsAsync), TestHostedSeverityTagsAsync),
            (nameof(TestLabelsFromPeopleOnlyAsync), TestLabelsFromPeopleOnlyAsync),
            (nameof(TestAgentRepliesAreRecordedSeparatelyFromPeopleAsync), TestAgentRepliesAreRecordedSeparatelyFromPeopleAsync),
            (nameof(TestHandLabelsOverridePhraseLabelsAsync), TestHandLabelsOverridePhraseLabelsAsync),
            (nameof(TestHostedRequiresWorkflowMarkerAndTracksDiscardsAsync), TestHostedRequiresWorkflowMarkerAndTracksDiscardsAsync),
            (nameof(TestThreadStateSplitsNoSignalFindingsAsync), TestThreadStateSplitsNoSignalFindingsAsync),
            (nameof(TestLabelRoleRecordsWhoGaveTheLabelAsync), TestLabelRoleRecordsWhoGaveTheLabelAsync),
            (nameof(TestUnknownPrAuthorIsNotResolvedByOtherAsync), TestUnknownPrAuthorIsNotResolvedByOtherAsync),
            (nameof(TestFollowUpMarksFindingsWorthInvestigatingAsync), TestFollowUpMarksFindingsWorthInvestigatingAsync),
            (nameof(TestAreaAndFileKindAsync), TestAreaAndFileKindAsync),
            (nameof(TestRepeatedFailureTaggingAndDistinctPrsAsync), TestRepeatedFailureTaggingAndDistinctPrsAsync),
            (nameof(TestReportCountsUnclassifiedRepliesAsync), TestReportCountsUnclassifiedRepliesAsync),
            (nameof(TestDiscourseNoPrefixHandlingAsync), TestDiscourseNoPrefixHandlingAsync),
            (nameof(TestAgentOnlyDeclinesAndDefersEnterNeedsLabelsAsync), TestAgentOnlyDeclinesAndDefersEnterNeedsLabelsAsync),
            (nameof(TestHandLabelOverrideToNoSignalEnrichesFollowUpAsync), TestHandLabelOverrideToNoSignalEnrichesFollowUpAsync),
            (nameof(TestInputOutputPathCollisionIsRejectedWithoutWritingAsync), TestInputOutputPathCollisionIsRejectedWithoutWritingAsync),
            (nameof(TestSourceGeneratedJsonAndGraphQlPayloadAsync), TestSourceGeneratedJsonAndGraphQlPayloadAsync),
            (nameof(TestEmptyGhTokenFallsBackToGitHubTokenAsync), TestEmptyGhTokenFallsBackToGitHubTokenAsync),
            (nameof(TestWhitespaceGhTokenFallsBackToGitHubTokenAsync), TestWhitespaceGhTokenFallsBackToGitHubTokenAsync),
            (nameof(TestGitHubTokenPrecedenceAndCliFallbackAsync), TestGitHubTokenPrecedenceAndCliFallbackAsync),
        ];

        var passed = 0;
        var failed = 0;
        foreach (var (name, run) in tests)
        {
            try
            {
                await run();
                Console.WriteLine($"PASS {name}");
                passed++;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"FAIL {name}: {ex}");
                failed++;
            }
        }

        Console.WriteLine($"\nRan {tests.Length} tests: {passed} passed, {failed} failed.");
        return failed == 0 ? 0 : 1;
    }
}

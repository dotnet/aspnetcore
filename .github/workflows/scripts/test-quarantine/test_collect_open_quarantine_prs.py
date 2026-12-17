import base64
from difflib import unified_diff
from pathlib import Path
import tempfile
import unittest
from unittest.mock import Mock

from collect_case_a_eligibility import sanitize_csharp
from collect_open_quarantine_prs import candidate_scopes, collect_open_quarantine_prs


HTTP2_TEST = "src/Servers/Kestrel/test/InMemory.FunctionalTests/Http2/Http2KeepAliveTests.cs"
OTHER_TEST = "src/Example/test/OtherTests.cs"
BLOB_SHA = "1" * 40


def pr(number, paths, *, more=False, change_type="MODIFIED"):
    return {
        "number": number,
        "changedFiles": len(paths) + int(more),
        "files": {
            "pageInfo": {"hasNextPage": more},
            "nodes": [{"path": path, "changeType": change_type} for path in paths],
        },
        "title": "Arbitrary PR text",
    }


def page(*prs, more=False):
    return {"data": {"repository": {"pullRequests": {
        "pageInfo": {"hasNextPage": more},
        "nodes": prs,
    }}}}


def change(path, patch, *, adds=0, deletes=0, status="modified", **metadata):
    return {
        "filename": path,
        "status": status,
        "additions": adds,
        "deletions": deletes,
        "patch": patch,
        "sha": BLOB_SHA,
        **metadata,
    }


def blob(source):
    return {"encoding": "base64", "content": base64.b64encode(source.encode()).decode()}


def source_change(path, base, head, *, context=0):
    patch = list(unified_diff(base.splitlines(), head.splitlines(), n=context, lineterm=""))[2:]
    return change(
        path, "\n".join(patch),
        adds=sum(line.startswith("+") for line in patch),
        deletes=sum(line.startswith("-") for line in patch),
    )


class CollectOpenQuarantinePrsTests(unittest.TestCase):
    def collect_change(self, file, source):
        api = Mock(side_effect=[[page(pr(70275, [HTTP2_TEST]))], [[file]], [blob(source)]])
        return collect_open_quarantine_prs({HTTP2_TEST: set()}, api)

    def test_multiline_argument_change_outside_attribute_name_context(self):
        source = '[QuarantinedTestData(\n    "issue",\n    Linux,\n    42)]\n'
        file = change(HTTP2_TEST, "@@ -4 +4 @@\n-    17)]\n+    42)]", adds=1, deletes=1)
        self.assertEqual(self.collect_change(file, source), {HTTP2_TEST: [70275]})

    def test_conditional_directive_can_disable_unchanged_attribute(self):
        source = '#if false\n[QuarantinedTest("issue")]\nvoid Test() { }\n#endif\n'
        file = change(HTTP2_TEST, "@@ -0,0 +1 @@\n+#if false\n@@ -2,0 +4 @@\n+#endif", adds=2)
        self.assertEqual(self.collect_change(file, source), {HTTP2_TEST: [70275]})

    def test_block_comment_delimiters_change_attribute_visibility(self):
        active = 'class Tests {\n[QuarantinedTest("issue")]\nvoid Test() { }\n}\n'
        masked = active.replace('[QuarantinedTest("issue")]\n', '/*\n[QuarantinedTest("issue")]\n*/\n')
        for base, head in ((active, masked), (masked, active)):
            for context in (0, 3):
                with self.subTest(commenting=head == masked, context=context):
                    file = source_change(HTTP2_TEST, base, head, context=context)
                    self.assertEqual(self.collect_change(file, head), {HTTP2_TEST: [70275]})

    def test_unrelated_block_comment_and_string_do_not_change_attribute_visibility(self):
        base = (
            'class Tests {\n[QuarantinedTest("issue")]\n'
            'void Test() { var text = "/* [QuarantinedTest] */"; }\n}\n'
        )
        head = base.replace('void Test()', '/*\nUnrelated note\n*/\nvoid Test()')
        self.assertEqual(self.collect_change(source_change(HTTP2_TEST, base, head), head), {})

    def test_quarantine_after_verbatim_and_raw_strings(self):
        literals = (
            '@"C:\\"',
            '$@"C:\\"',
            '@$"C:\\"',
            '"""\npath\\\n"""',
            '$$"""\n{"pattern": "/*"}\npath\\\n"""',
            '""""\n""" /*\n""""',
        )
        for literal in literals:
            with self.subTest(literal=literal):
                base = f'class Tests {{\nstring path = {literal};\nvoid Test() {{ }}\n}}\n'
                head = base.replace('void Test()', '[QuarantinedTest("issue")]\nvoid Test()')
                self.assertEqual(len(sanitize_csharp(head)), len(head))
                self.assertEqual(sanitize_csharp(head).count("\n"), head.count("\n"))
                self.assertEqual(
                    self.collect_change(source_change(HTTP2_TEST, base, head), head),
                    {HTTP2_TEST: [70275]},
                )

    def test_raw_string_comment_edit_does_not_change_attribute_visibility(self):
        base = 'class Tests {\nstring json = """\n{"pattern": "x"}\n""";\n[QuarantinedTest("issue")]\nvoid Test() { }\n}\n'
        head = base.replace('"x"', '"/*"')
        self.assertEqual(self.collect_change(source_change(HTTP2_TEST, base, head), head), {})

    def test_verbatim_escaped_quote_does_not_hide_quarantine(self):
        for literal in ('@""""', '@$""""'):
            with self.subTest(literal=literal):
                source = f'string text = {literal};\n[QuarantinedTest]\nvoid Test() {{ }}\n'
                self.assertIn('[QuarantinedTest]', sanitize_csharp(source))

    def test_ordinary_edit_below_multiline_attribute_does_not_conflict(self):
        source = '[QuarantinedTest(\n    "issue")]\nvoid Test() { New(); }\n'
        file = change(HTTP2_TEST, "@@ -3 +3 @@\n-void Test() { Old(); }\n+void Test() { New(); }",
                      adds=1, deletes=1)
        self.assertEqual(self.collect_change(file, source), {})

    def test_blank_line_deleted_immediately_before_unchanged_attribute(self):
        source = '[QuarantinedTest("issue")]\nvoid Test() { }\n'
        file = change(HTTP2_TEST, '@@ -1,2 +1 @@\n-\n [QuarantinedTest("issue")]', deletes=1)
        self.assertEqual(self.collect_change(file, source), {})

    def test_deleted_multiline_argument_is_a_conflict(self):
        source = '[QuarantinedTest(\n    "issue"\n)]\n'
        file = change(HTTP2_TEST, '@@ -3 +2,0 @@\n-    , Linux', deletes=1)
        self.assertEqual(self.collect_change(file, source), {HTTP2_TEST: [70275]})

    def test_unchanged_constructor_is_not_a_quarantine_attribute(self):
        source = (
            'var attribute = new\n'
            '    global::Microsoft.AspNetCore.InternalTesting.QuarantinedTestAttribute("issue");\n'
            'Assert.NotNull(attribute);\n'
        )
        file = change(HTTP2_TEST, '@@ -3 +3 @@\n-Assert.Null(attribute);\n+Assert.NotNull(attribute);',
                      adds=1, deletes=1)
        self.assertEqual(self.collect_change(file, source), {})

    def test_patch_that_does_not_match_the_head_blob_is_a_conflict(self):
        file = change(HTTP2_TEST, "@@ -1 +1 @@\n-old\n+new", adds=1, deletes=1)
        self.assertEqual(self.collect_change(file, "different\n"), {HTTP2_TEST: [70275]})

    def test_candidate_paths_include_all_three_operations(self):
        case_receipt = {"tests": {
            "case-a": {
                "status": "eligible", "originating_case": "case-a",
                "source_resolution": {"path": HTTP2_TEST},
            },
            "case-b": {
                "status": "ineligible", "originating_case": "case-b", "case_b_eligible": True,
                "source_resolution": {"path": OTHER_TEST},
            },
            "unresolved": {"status": "unproven", "originating_case": "unknown"},
        }}
        unquarantine_receipt = {"targets": [{"path": "src/Example/test/ThirdTests.cs"}]}
        self.assertEqual(
            set(candidate_scopes(Path.cwd(), case_receipt, unquarantine_receipt)),
            {HTTP2_TEST, OTHER_TEST, "src/Example/test/ThirdTests.cs"},
        )

    def test_project_scope_conflicts_map_back_to_the_candidate_file(self):
        project = "src/Example/test"
        sibling = f"{project}/OtherTests.Partial.cs"
        assembly = f"{project}/AssemblyInfo.cs"
        outside = "src/Other/test/OtherTests.cs"
        cases = {"tests": {"candidate": {
            "status": "eligible", "originating_case": "case-a",
            "source_resolution": {
                "path": OTHER_TEST, "type": "Example.OtherTests",
                "project_root": project, "assembly_project_root": project,
            },
        }}}
        class_attribute = '[QuarantinedTest("issue")]'
        assembly_attribute = '[assembly: QuarantinedTest("issue")]'
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root / project).mkdir(parents=True)
            (root / project / "Tests.csproj").write_text('<Project Sdk="Microsoft.NET.Sdk" />')
            scopes = candidate_scopes(root, cases, {"targets": []})
            for path, addition, line, source, expected in (
                (sibling, class_attribute, 2,
                 f"namespace Example;\n{class_attribute}\npublic partial class OtherTests {{ }}\n", True),
                (sibling, class_attribute, 2,
                 f"namespace Different;\n{class_attribute}\npublic partial class OtherTests {{ }}\n", False),
                (sibling, class_attribute, 4,
                 f"namespace Example;\npublic partial class OtherTests\n{{\n{class_attribute}\nvoid Unrelated() {{ }}\n}}\n", False),
                (sibling, f"// {class_attribute}", 2,
                 f"namespace Example;\n// {class_attribute}\npublic partial class OtherTests {{ }}\n", False),
                (assembly, assembly_attribute, 1, f"{assembly_attribute}\n", True),
                (outside, class_attribute, 2, "", False),
            ):
                with self.subTest(path=path, source=source):
                    file = change(path, f"@@ -{line - 1},0 +{line} @@\n+{addition}", adds=1)
                    api = Mock(side_effect=[[page(pr(42, [path]))], [[file]], [blob(source)]])
                    self.assertEqual(
                        collect_open_quarantine_prs(scopes, api, root=root),
                        {OTHER_TEST: [42]} if expected else {},
                    )
                    if path == outside:
                        self.assertEqual(api.call_count, 1)

    def test_ordinary_edit_does_not_block_but_quarantine_edits_do(self):
        api = Mock(side_effect=[
            [page(pr(70275, [HTTP2_TEST]), more=True),
             page(pr(71000, [HTTP2_TEST]), pr(71001, [OTHER_TEST]), pr(71002, ["docs/README.md"]))],
            [[change(HTTP2_TEST, "@@ -1 +1 @@\n-old\n+new", adds=1, deletes=1)]],
            [blob("new\n")],
            [[change(HTTP2_TEST, "@@ -0,0 +1 @@\n+    [QuarantinedTest(\"issue\")]", adds=1)]],
            [blob('    [QuarantinedTest("issue")]\n')],
            [[change(OTHER_TEST, "@@ -1 +0,0 @@\n-    [QuarantinedTestData(\"issue\", 42)]", deletes=1)]],
            [blob("")],
        ])
        self.assertEqual(
            collect_open_quarantine_prs({HTTP2_TEST: set(), OTHER_TEST: set()}, api),
            {HTTP2_TEST: [71000], OTHER_TEST: [71001]},
        )
        self.assertEqual(api.call_count, 7)

    def test_incomplete_patches_and_renamed_candidate_are_conflicts(self):
        api = Mock(side_effect=[
            [page(pr(12, ["docs/README.md"], more=True),
                  pr(13, ["src/Example/test/RenamedTests.cs"], change_type="RENAMED"),
                  pr(14, [OTHER_TEST]))],
            [[change("docs/README.md", "+docs", adds=1)],
             [change(HTTP2_TEST, "+one", adds=2)]],
            [[change("src/Example/test/RenamedTests.cs", None, status="renamed",
                      previous_filename=OTHER_TEST)]],
            [[change(OTHER_TEST, None, adds=1)]],
        ])
        self.assertEqual(
            collect_open_quarantine_prs({HTTP2_TEST: set(), OTHER_TEST: set()}, api),
            {HTTP2_TEST: [12], OTHER_TEST: [13, 14]},
        )

    def test_incomplete_listings_fail_closed(self):
        with self.assertRaisesRegex(ValueError, "Incomplete open pull request listing"):
            collect_open_quarantine_prs({HTTP2_TEST: set()}, Mock(return_value=[page(more=True)]))
        api = Mock(side_effect=[[page(pr(12, [HTTP2_TEST], more=True))],
                                [[change(HTTP2_TEST, "+one", adds=1)]]])
        with self.assertRaisesRegex(ValueError, "Incomplete or changed file listing for PR #12"):
            collect_open_quarantine_prs({HTTP2_TEST: set()}, api)

    def test_no_candidates_need_no_api_requests(self):
        api = Mock()
        self.assertEqual(collect_open_quarantine_prs({}, api), {})
        api.assert_not_called()


if __name__ == "__main__":
    unittest.main()

from __future__ import annotations

import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import impact_resolver


class ImpactResolverTests(unittest.TestCase):
    def setUp(self) -> None:
        self.graph = {
            "schemaVersion": 2,
            "projects": [
                {"path": "sources/Library/Library.csproj"},
                {"path": "sources/Consumer/Consumer.csproj"},
                {"path": "tests/Library.Tests/Library.Tests.csproj"},
                {"path": "tests/Integration.Tests/Integration.Tests.csproj"},
            ],
            "edges": [
                {
                    "from": "sources/Consumer/Consumer.csproj",
                    "to": "sources/Library/Library.csproj",
                    "kind": "ProjectReference",
                },
                {
                    "from": "tests/Library.Tests/Library.Tests.csproj",
                    "to": "sources/Library/Library.csproj",
                    "kind": "ProjectReference",
                },
                {
                    "from": "tests/Integration.Tests/Integration.Tests.csproj",
                    "to": "sources/Consumer/Consumer.csproj",
                    "kind": "ProjectReference",
                },
            ],
            "fileOwners": {
                "sources/Library/Service.cs": ["sources/Library/Library.csproj"],
                "tests/Library.Tests/ServiceTests.cs": ["tests/Library.Tests/Library.Tests.csproj"],
            },
            "importedFiles": {
                "shared/Directory.Build.targets": [
                    "sources/Library/Library.csproj",
                    "sources/Consumer/Consumer.csproj",
                ],
            },
            "packageDependencies": [
                {
                    "project": "sources/Library/Library.csproj",
                    "id": "Direct.Package",
                    "direct": True,
                    "requestedVersion": "1.0.0",
                    "resolvedVersions": ["1.0.0"],
                },
                {
                    "project": "sources/Consumer/Consumer.csproj",
                    "id": "Transitive.Package",
                    "direct": False,
                    "requestedVersion": None,
                    "resolvedVersions": ["2.0.0"],
                },
                {
                    "project": "tests/Integration.Tests/Integration.Tests.csproj",
                    "id": "Transitive.Package",
                    "direct": False,
                    "requestedVersion": None,
                    "resolvedVersions": ["2.0.0"],
                },
            ],
        }
        self.manifest = {
            "version": 1,
            "suites": {
                "core": {
                    "projects": ["tests/Library.Tests/Library.Tests.csproj"],
                    "isolatedProjects": [],
                },
                "integration": {
                    "projects": ["tests/Integration.Tests/Integration.Tests.csproj"],
                    "isolatedProjects": [],
                },
            },
        }

    def test_source_change_selects_reverse_dependency_test_closure(self) -> None:
        plan = impact_resolver.resolve_impact(
            self.graph, self.manifest, ["sources/Library/Service.cs"]
        )

        self.assertEqual("selective-candidate", plan["mode"])
        self.assertEqual(
            [
                "tests/Integration.Tests/Integration.Tests.csproj",
                "tests/Library.Tests/Library.Tests.csproj",
            ],
            plan["selectedTestProjects"],
        )
        self.assertEqual(["core", "integration"], plan["selectedSuites"])
        self.assertTrue(plan["runBuild"])

    def test_test_project_only_change_does_not_select_global_build_gate(self) -> None:
        plan = impact_resolver.resolve_impact(
            self.graph, self.manifest, ["tests/Library.Tests/ServiceTests.cs"]
        )

        self.assertFalse(plan["runBuild"])
        self.assertEqual(["core"], plan["selectedSuites"])

    def test_central_package_change_excludes_transitive_restore_consumers(self) -> None:
        plan = impact_resolver.resolve_impact(
            self.graph,
            self.manifest,
            ["Directory.Packages.props"],
            ["Transitive.Package"],
        )

        self.assertEqual("full-fallback", plan["mode"])
        self.assertEqual([], plan["seedProjects"])
        self.assertTrue(
            any("no resolved consumers" in reason for reason in plan["fallbackReasons"])
        )

    def test_central_package_change_selects_direct_head_consumers_only(self) -> None:
        plan = impact_resolver.resolve_impact(
            self.graph,
            self.manifest,
            ["Directory.Packages.props"],
            ["Direct.Package"],
        )

        self.assertEqual("selective-candidate", plan["mode"])
        self.assertEqual(["sources/Library/Library.csproj"], plan["seedProjects"])
        self.assertEqual(["core", "integration"], plan["selectedSuites"])

    def test_central_package_change_unions_base_consumers_when_reference_was_removed(self) -> None:
        plan = impact_resolver.resolve_impact(
            self.graph,
            self.manifest,
            ["Directory.Packages.props"],
            ["Transitive.Package"],
            base_package_owners={
                "transitive.package": {"sources/Consumer/Consumer.csproj"}
            },
        )

        self.assertEqual("selective-candidate", plan["mode"])
        self.assertEqual(["sources/Consumer/Consumer.csproj"], plan["seedProjects"])
        self.assertEqual(["integration"], plan["selectedSuites"])

    def test_global_build_policy_change_falls_back_to_full_validation(self) -> None:
        plan = impact_resolver.resolve_impact(
            self.graph, self.manifest, ["common.targets"]
        )

        self.assertEqual("full-fallback", plan["mode"])
        self.assertEqual(["core", "integration"], plan["selectedSuites"])
        self.assertTrue(plan["fallbackReasons"])

    def test_unknown_file_falls_back_to_full_validation(self) -> None:
        plan = impact_resolver.resolve_impact(
            self.graph, self.manifest, ["unmapped/unknown.py"]
        )

        self.assertEqual("full-fallback", plan["mode"])
        self.assertIn(
            "Changed path has no evaluated project owner: unmapped/unknown.py",
            plan["fallbackReasons"],
        )

    def test_unowned_central_package_change_falls_back_to_full_validation(self) -> None:
        plan = impact_resolver.resolve_impact(
            self.graph,
            self.manifest,
            ["Directory.Packages.props"],
            ["Unused.Package"],
        )

        self.assertEqual("full-fallback", plan["mode"])
        self.assertTrue(any("no resolved consumers" in reason for reason in plan["fallbackReasons"]))

    def test_empty_central_package_catalog_is_valid_baseline(self) -> None:
        self.assertEqual({}, impact_resolver._parse_package_versions(""))

    def test_forced_full_validation_selects_every_suite(self) -> None:
        plan = impact_resolver.resolve_impact(
            self.graph,
            self.manifest,
            [],
            force_full=True,
        )

        self.assertEqual("full-fallback", plan["mode"])
        self.assertEqual("full", plan["executionMode"])
        self.assertEqual(["core", "integration"], plan["selectedSuites"])
        self.assertTrue(any("Full validation is required" in reason for reason in plan["fallbackReasons"]))

    def test_empty_diff_falls_back_to_full_validation(self) -> None:
        plan = impact_resolver.resolve_impact(self.graph, self.manifest, [])

        self.assertEqual("full-fallback", plan["mode"])
        self.assertTrue(plan["fallbackReasons"])


    def _http_impact_fixture(self):
        source_projects = {
            "client": "sources/Franz.Common.Http.Client/Franz.Common.Http.Client.csproj",
            "headers": "sources/Franz.Common.Http.Headers/Franz.Common.Http.Headers.csproj",
            "multitenancy": "sources/Franz.Common.Http.MultiTenancy/Franz.Common.Http.MultiTenancy.csproj",
            "messaging": "sources/Franz.Common.Http.Messaging/Franz.Common.Http.Messaging.csproj",
            "entity_framework": "sources/Franz.Common.Http.EntityFramework/Franz.Common.Http.EntityFramework.csproj",
            "identity": "sources/Franz.Common.Http.Identity/Franz.Common.Http.Identity.csproj",
            "http": "sources/Franz.Common.Http/Franz.Common.Http.csproj",
        }
        test_projects = {
            "http_component": "tests/Franz.Common.Http.Tests/Franz.Common.Http.Tests.csproj",
            "http_pipeline": "tests/Franz.Common.Http.Integration.Tests/Franz.Common.Http.Integration.Tests.csproj",
            "integration": "tests/Franz.Common.Integration.Test/Franz.Common.Integration.Tests.csproj",
            "multitenancy": "tests/Franz.Common.MultiTenancy.Tests/Franz.Common.MultiTenancy.Tests.csproj",
            "messaging": "tests/Franz.Common.Messaging.Tests/Franz.Common.Messaging.Tests.csproj",
        }
        graph = {
            **self.graph,
            "projects": [
                *self.graph["projects"],
                *({"path": path} for path in source_projects.values()),
                *({"path": path} for path in test_projects.values()),
            ],
            "edges": [
                *self.graph["edges"],
                *(
                    {
                        "from": test_projects["http_component"],
                        "to": source_path,
                        "kind": "ProjectReference",
                    }
                    for source_path in source_projects.values()
                ),
                {
                    "from": test_projects["http_pipeline"],
                    "to": source_projects["http"],
                    "kind": "ProjectReference",
                },
                *(
                    {
                        "from": test_projects["integration"],
                        "to": source_projects[name],
                        "kind": "ProjectReference",
                    }
                    for name in ("headers", "multitenancy", "messaging", "entity_framework", "identity", "http")
                ),
                {
                    "from": test_projects["multitenancy"],
                    "to": source_projects["multitenancy"],
                    "kind": "ProjectReference",
                },
                {
                    "from": test_projects["messaging"],
                    "to": source_projects["messaging"],
                    "kind": "ProjectReference",
                },
            ],
            "fileOwners": {
                **self.graph["fileOwners"],
                "sources/Franz.Common.Http.Client/HttpService.cs": [source_projects["client"]],
                "sources/Franz.Common.Http.Headers/ComplexModelBinder.cs": [source_projects["headers"]],
                "sources/Franz.Common.Http.MultiTenancy/Resolvers/HostTenantResolver.cs": [source_projects["multitenancy"]],
                "sources/Franz.Common.Http.Messaging/Transactions/MessagingTransactionFilter.cs": [source_projects["messaging"]],
                "sources/Franz.Common.Http.EntityFramework/Transactions/TransactionFilter.cs": [source_projects["entity_framework"]],
                "sources/Franz.Common.Http.Identity/IdentityContextAccessor.cs": [source_projects["identity"]],
            },
        }
        manifest = {
            **self.manifest,
            "suites": {
                **self.manifest["suites"],
                "http": {
                    "projects": [test_projects["http_component"], test_projects["http_pipeline"]],
                    "isolatedProjects": [],
                },
                "integration": {
                    "projects": [
                        *self.manifest["suites"]["integration"]["projects"],
                        test_projects["integration"],
                    ],
                    "isolatedProjects": [],
                },
                "core": {
                    "projects": [
                        *self.manifest["suites"]["core"]["projects"],
                        test_projects["multitenancy"],
                    ],
                    "isolatedProjects": [],
                },
                "messaging": {
                    "projects": [test_projects["messaging"]],
                    "isolatedProjects": [],
                },
            },
        }
        return graph, manifest, source_projects, test_projects

    def test_http_package_changes_select_complete_cross_suite_consumer_closure(self) -> None:
        graph, manifest, source_projects, test_projects = self._http_impact_fixture()
        cases = (
            (
                "client",
                "sources/Franz.Common.Http.Client/HttpService.cs",
                ["http"],
                [test_projects["http_component"]],
            ),
            (
                "headers",
                "sources/Franz.Common.Http.Headers/ComplexModelBinder.cs",
                ["http", "integration"],
                [test_projects["http_component"], test_projects["integration"]],
            ),
            (
                "multitenancy",
                "sources/Franz.Common.Http.MultiTenancy/Resolvers/HostTenantResolver.cs",
                ["core", "http", "integration"],
                [
                    test_projects["http_component"],
                    test_projects["integration"],
                    test_projects["multitenancy"],
                ],
            ),
            (
                "messaging",
                "sources/Franz.Common.Http.Messaging/Transactions/MessagingTransactionFilter.cs",
                ["http", "integration", "messaging"],
                [
                    test_projects["http_component"],
                    test_projects["integration"],
                    test_projects["messaging"],
                ],
            ),
            (
                "entity_framework",
                "sources/Franz.Common.Http.EntityFramework/Transactions/TransactionFilter.cs",
                ["http", "integration"],
                [test_projects["http_component"], test_projects["integration"]],
            ),
            (
                "identity",
                "sources/Franz.Common.Http.Identity/IdentityContextAccessor.cs",
                ["http", "integration"],
                [test_projects["http_component"], test_projects["integration"]],
            ),
        )

        for package_name, changed_path, expected_suites, expected_projects in cases:
            with self.subTest(package=package_name):
                plan = impact_resolver.resolve_impact(graph, manifest, [changed_path])

                self.assertEqual("selective-candidate", plan["mode"])
                self.assertEqual("selective", plan["executionMode"])
                self.assertEqual(expected_suites, plan["selectedSuites"])
                self.assertEqual(
                    sorted(expected_projects),
                    plan["selectedTestProjects"],
                )


    def test_package_local_readme_is_a_no_op(self) -> None:
        graph, manifest, _, _ = self._http_impact_fixture()
        plan = impact_resolver.resolve_impact(
            graph, manifest,
            ["sources/Franz.Common.Http.Headers/readme.md"],
        )
        self.assertEqual("no-op", plan["mode"])
        self.assertEqual("none", plan["executionMode"])
        self.assertEqual([], plan["seedProjects"])
        self.assertEqual([], plan["selectedTestProjects"])
        self.assertEqual([], plan["selectedSuites"])

    def test_documentation_only_changes_are_no_op_regardless_of_location(self) -> None:
        paths = [
            "Docs/Architecture/system-architecture.md",
            "Docs/governance/impact-driven-ci.md",
            "sources/Franz.Common.AzureCosmosDB/readme.md",
            "README.md",
            "tests/Franz.Common.Tests/README.markdown",
        ]
        for path in paths:
            with self.subTest(path=path):
                plan = impact_resolver.resolve_impact(self.graph, self.manifest, [path])
                self.assertEqual("no-op", plan["mode"])
                self.assertEqual("none", plan["executionMode"])
                self.assertEqual([], plan["selectedSuites"])
                self.assertEqual([], plan["selectedTestProjects"])

    def test_mixed_documentation_and_source_changes_select_only_code_impact(self) -> None:
        plan = impact_resolver.resolve_impact(
            self.graph,
            self.manifest,
            [
                "Docs/Architecture/cosmos-persistence-provider.md",
                "sources/Library/Service.cs",
                "sources/Library/readme.md",
            ],
        )
        self.assertEqual("selective-candidate", plan["mode"])
        self.assertEqual(["sources/Library/Library.csproj"], plan["seedProjects"])
        self.assertEqual(["core", "integration"], plan["selectedSuites"])

    def test_nested_project_directory_is_more_specific_than_parent_directory(self) -> None:
        owners = impact_resolver.project_directory_owners(
            "sources/Franz.Common.Http.Headers/Documentation/readme.md",
            {
                "sources/Franz.Common.Http.Headers/Franz.Common.Http.Headers.csproj",
                "sources/Franz.Common.Http.Headers/Documentation/Documentation.csproj",
            },
        )

        self.assertEqual(
            ["sources/Franz.Common.Http.Headers/Documentation/Documentation.csproj"],
            owners,
        )

    def test_ambiguous_project_directory_ownership_for_non_documentation_file_falls_back(self) -> None:
        graph, manifest, _, _ = self._http_impact_fixture()
        graph["projects"].append({
            "path": (
                "sources/Franz.Common.Http.Headers/"
                "Franz.Common.Http.Headers.Tools.csproj"
            )
        })
        plan = impact_resolver.resolve_impact(
            graph, manifest,
            ["sources/Franz.Common.Http.Headers/settings.json"],
        )
        self.assertEqual("full-fallback", plan["mode"])
        self.assertTrue(any(
            "ambiguous project-directory ownership" in reason
            for reason in plan["fallbackReasons"]
        ))



    def test_rename_aware_diff_preserves_project_directory_moves(self) -> None:
        changes = impact_resolver.parse_name_status_diff(
            "R100\0sources/Old/Old.csproj\0sources/New/New.csproj\0"
            "D\0sources/Old/Removed.cs\0"
            "M\0scripts/test-suites.json\0"
        )

        directory_renames = impact_resolver.directory_renames_from_changes(changes)

        self.assertEqual(
            {"sources/Old": "sources/New"},
            directory_renames,
        )
        self.assertEqual(
            "sources/New/Removed.cs",
            impact_resolver.normalize_renamed_path(
                "sources/Old/Removed.cs",
                directory_renames,
            ),
        )

    def test_ambiguous_project_directory_rename_mapping_is_rejected(self) -> None:
        changes = [
            {
                "status": "R100",
                "previousPath": "sources/Old/Old.csproj",
                "path": "sources/NewA/Old.csproj",
            },
            {
                "status": "R100",
                "previousPath": "sources/Old/Old.csproj",
                "path": "sources/NewB/Old.csproj",
            },
        ]

        with self.assertRaisesRegex(ValueError, "Conflicting project-directory rename"):
            impact_resolver.directory_renames_from_changes(changes)

    def test_suite_manifest_delta_identifies_only_changed_suites(self) -> None:
        before = {
            "version": 1,
            "suites": {
                "messaging": {"projects": ["tests/Old.Tests/Old.Tests.csproj"]},
                "core": {"projects": ["tests/Core.Tests/Core.Tests.csproj"]},
            },
        }
        after = {
            "version": 1,
            "suites": {
                "messaging": {"projects": ["tests/New.Tests/New.Tests.csproj"]},
                "core": {"projects": ["tests/Core.Tests/Core.Tests.csproj"]},
            },
        }

        changed, removed, schema_changed = impact_resolver.suite_manifest_delta(
            before, after
        )

        self.assertEqual(["messaging"], changed)
        self.assertEqual([], removed)
        self.assertFalse(schema_changed)

    def test_removed_suite_is_reported_as_unsafe_to_execute(self) -> None:
        before = {
            "version": 1,
            "suites": {
                "messaging": {"projects": ["tests/Messaging.Tests/Messaging.Tests.csproj"]},
                "core": {"projects": ["tests/Core.Tests/Core.Tests.csproj"]},
            },
        }
        after = {
            "version": 1,
            "suites": {
                "core": {"projects": ["tests/Core.Tests/Core.Tests.csproj"]},
            },
        }

        changed, removed, schema_changed = impact_resolver.suite_manifest_delta(
            before, after
        )

        self.assertEqual(["messaging"], changed)
        self.assertEqual(["messaging"], removed)
        self.assertFalse(schema_changed)

    def test_solution_membership_delta_returns_added_and_removed_projects(self) -> None:
        before = (
            '<Solution><Project Path="sources/Old/Old.csproj" />'
            '<Project Path="sources/Keep/Keep.csproj" /></Solution>'
        )
        after = (
            '<Solution><Project Path="sources/New/New.csproj" />'
            '<Project Path="sources/Keep/Keep.csproj" /></Solution>'
        )

        changed = impact_resolver.solution_membership_delta(before, after)

        self.assertEqual(
            ["sources/New/New.csproj", "sources/Old/Old.csproj"],
            changed,
        )

    def test_suite_manifest_change_selects_only_the_changed_suite(self) -> None:
        plan = impact_resolver.resolve_impact(
            self.graph,
            self.manifest,
            ["scripts/test-suites.json"],
            changed_suites=["core"],
        )

        self.assertEqual("selective-candidate", plan["mode"])
        self.assertEqual("selective", plan["executionMode"])
        self.assertEqual(["core"], plan["selectedSuites"])
        self.assertEqual(
            ["tests/Library.Tests/Library.Tests.csproj"],
            plan["selectedTestProjects"],
        )

    def test_solution_membership_change_selects_project_dependency_closure(self) -> None:
        plan = impact_resolver.resolve_impact(
            self.graph,
            self.manifest,
            ["Franz.Common.slnx"],
            solution_projects=["sources/Library/Library.csproj"],
        )

        self.assertEqual("selective-candidate", plan["mode"])
        self.assertEqual(["core", "integration"], plan["selectedSuites"])
        self.assertEqual(
            [
                "tests/Integration.Tests/Integration.Tests.csproj",
                "tests/Library.Tests/Library.Tests.csproj",
            ],
            plan["selectedTestProjects"],
        )

    def test_deleted_file_inside_renamed_project_directory_maps_to_new_owner(self) -> None:
        plan = impact_resolver.resolve_impact(
            self.graph,
            self.manifest,
            ["sources/Library.Old/Removed.cs"],
            directory_renames={"sources/Library.Old": "sources/Library"},
        )

        self.assertEqual("selective-candidate", plan["mode"])
        self.assertEqual(
            ["sources/Library/Library.csproj"],
            plan["seedProjects"],
        )
        self.assertEqual(["core", "integration"], plan["selectedSuites"])

    def test_ci_implementation_changes_still_force_full_validation(self) -> None:
        for path in (
            "scripts/impact_resolver.py",
            "scripts/project_graph.py",
            ".github/workflows/dependency-validation.yml",
        ):
            with self.subTest(path=path):
                plan = impact_resolver.resolve_impact(
                    self.graph,
                    self.manifest,
                    [path],
                )

                self.assertEqual("full-fallback", plan["mode"])
                self.assertEqual(["core", "integration"], plan["selectedSuites"])

    def test_suite_manifest_without_semantic_delta_falls_back(self) -> None:
        plan = impact_resolver.resolve_impact(
            self.graph,
            self.manifest,
            ["scripts/test-suites.json"],
            changed_suites=[],
        )

        self.assertEqual("full-fallback", plan["mode"])
        self.assertTrue(
            any(
                "without an identifiable suite-level delta" in reason
                for reason in plan["fallbackReasons"]
            )
        )

    def test_removed_suite_forces_full_validation(self) -> None:
        plan = impact_resolver.resolve_impact(
            self.graph,
            self.manifest,
            ["scripts/test-suites.json"],
            changed_suites=["messaging"],
            removed_suites=["messaging"],
        )

        self.assertEqual("full-fallback", plan["mode"])
        self.assertTrue(
            any("removed or renamed" in reason for reason in plan["fallbackReasons"])
        )

    def test_solution_change_without_membership_delta_falls_back(self) -> None:
        plan = impact_resolver.resolve_impact(
            self.graph,
            self.manifest,
            ["Franz.Common.slnx"],
            solution_projects=[],
        )

        self.assertEqual("full-fallback", plan["mode"])
        self.assertTrue(
            any("without a resolvable project-membership delta" in reason
                for reason in plan["fallbackReasons"])
        )

    def test_suite_schema_change_forces_full_validation(self) -> None:
        plan = impact_resolver.resolve_impact(
            self.graph,
            self.manifest,
            ["scripts/test-suites.json"],
            changed_suites=["core"],
            suite_schema_changed=True,
        )

        self.assertEqual("full-fallback", plan["mode"])
        self.assertTrue(
            any("manifest schema changed" in reason for reason in plan["fallbackReasons"])
        )


    def test_solution_membership_maps_renamed_project_identity(self) -> None:
        plan = impact_resolver.resolve_impact(
            self.graph,
            self.manifest,
            ["Franz.Common.slnx"],
            solution_projects=[
                "sources/Library.Old/Library.csproj",
                "sources/Library/Library.csproj",
            ],
            directory_renames={"sources/Library.Old": "sources/Library"},
        )

        self.assertEqual("selective-candidate", plan["mode"])
        self.assertEqual(
            ["sources/Library/Library.csproj"],
            plan["seedProjects"],
        )
        self.assertEqual(["core", "integration"], plan["selectedSuites"])

    def test_unknown_solution_project_identity_forces_full_validation(self) -> None:
        plan = impact_resolver.resolve_impact(
            self.graph,
            self.manifest,
            ["Franz.Common.slnx"],
            solution_projects=["sources/Removed/Removed.csproj"],
        )

        self.assertEqual("full-fallback", plan["mode"])
        self.assertTrue(
            any(
                "without an evaluated identity" in reason
                for reason in plan["fallbackReasons"]
            )
        )


    def test_documentation_preflight_requires_both_sides_of_a_rename_to_be_docs(self) -> None:
        documentation_rename = [{
            "status": "R100",
            "previousPath": "Docs/old-guide.md",
            "path": "Docs/new-guide.md",
        }]
        source_renamed_to_documentation = [{
            "status": "R100",
            "previousPath": "sources/Library/Service.cs",
            "path": "Docs/Service.md",
        }]

        self.assertTrue(
            impact_resolver.is_documentation_only_diff(documentation_rename)
        )
        self.assertFalse(
            impact_resolver.is_documentation_only_diff(source_renamed_to_documentation)
        )
        self.assertFalse(impact_resolver.is_documentation_only_diff([]))

    def test_code_file_under_documentation_directory_is_not_ignored(self) -> None:
        plan = impact_resolver.resolve_impact(
            self.graph,
            self.manifest,
            ["Docs/examples/GeneratedSource.cs"],
        )

        self.assertEqual("full-fallback", plan["mode"])
        self.assertTrue(plan["fallbackReasons"])

if __name__ == "__main__":
    unittest.main()

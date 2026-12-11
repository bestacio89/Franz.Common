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

    def test_central_package_change_selects_all_direct_and_transitive_consumers(self) -> None:
        plan = impact_resolver.resolve_impact(
            self.graph,
            self.manifest,
            ["Directory.Packages.props"],
            ["Transitive.Package"],
        )

        self.assertEqual("selective-candidate", plan["mode"])
        self.assertEqual(
            ["sources/Consumer/Consumer.csproj", "tests/Integration.Tests/Integration.Tests.csproj"],
            plan["seedProjects"],
        )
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
            self.graph, self.manifest, ["docs/unmapped-guide.md"]
        )

        self.assertEqual("full-fallback", plan["mode"])
        self.assertIn(
            "Changed path has no evaluated project owner: docs/unmapped-guide.md",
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

    def test_empty_diff_falls_back_to_full_validation(self) -> None:
        plan = impact_resolver.resolve_impact(self.graph, self.manifest, [])

        self.assertEqual("full-fallback", plan["mode"])
        self.assertTrue(plan["fallbackReasons"])


if __name__ == "__main__":
    unittest.main()

from __future__ import annotations

import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import project_graph


class ProjectGraphTests(unittest.TestCase):
    def setUp(self) -> None:
        self.temporary_directory = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary_directory.cleanup)
        self.root = Path(self.temporary_directory.name).resolve()
        self.consumer = self.root / "tests" / "Consumer" / "Consumer.csproj"
        self.generator = self.root / "sources" / "Generator" / "Generator.csproj"
        self.library = self.root / "sources" / "Library" / "Library.csproj"

    def evaluation(
        self,
        project: Path,
        target: str,
        *,
        references: list[dict] | None = None,
        analyzers: list[dict] | None = None,
        compile: list[dict] | None = None,
        imports: str = "",
    ) -> dict:
        return {
            "project": str(project),
            "properties": {
                "TargetPath": target,
                "MSBuildAllProjects": imports,
            },
            "items": {
                "ProjectReference": references or [],
                "Analyzer": analyzers or [],
                "Compile": compile or [],
                "AdditionalFiles": [],
                "PackageReference": [],
            },
        }

    def test_resolves_project_references_and_direct_analyzer_outputs(self) -> None:
        generator_output = (
            self.root / "sources" / "Generator" / "bin" / "Release"
            / "netstandard2.0" / "Generator.dll"
        )
        consumer = self.evaluation(
            self.consumer,
            "bin/Release/net10.0/Consumer.dll",
            references=[{"Identity": "../../sources/Library/Library.csproj"}],
            analyzers=[{"Identity": "../../sources/Generator/bin/Release/netstandard2.0/Generator.dll"}],
        )
        generator = self.evaluation(
            self.generator,
            "bin/Release/netstandard2.0/Generator.dll",
        )
        library = self.evaluation(
            self.library,
            "bin/Release/net10.0/Library.dll",
        )

        graph = project_graph.build_graph([consumer, generator, library], self.root)

        self.assertIn(
            {
                "from": "tests/Consumer/Consumer.csproj",
                "to": "sources/Library/Library.csproj",
                "kind": "ProjectReference",
                "outputItemType": "",
            },
            graph["edges"],
        )
        self.assertIn(
            {
                "from": "tests/Consumer/Consumer.csproj",
                "to": "sources/Generator/Generator.csproj",
                "kind": "Analyzer",
                "outputItemType": "",
            },
            graph["edges"],
        )
        self.assertEqual([], graph["unresolvedInternalAnalyzers"])

    def test_tracks_compile_files_and_imported_build_files(self) -> None:
        source_file = self.root / "sources" / "Library" / "Service.cs"
        imported_file = self.root / "common.targets"
        library = self.evaluation(
            self.library,
            "bin/Release/net10.0/Library.dll",
            compile=[{"Identity": str(source_file)}],
            imports=f"{imported_file};/usr/share/dotnet/Current/Microsoft.Common.targets",
        )

        graph = project_graph.build_graph([library], self.root)

        self.assertEqual(
            ["sources/Library/Library.csproj"],
            graph["fileOwners"]["sources/Library/Service.cs"],
        )
        self.assertEqual(
            ["sources/Library/Library.csproj"],
            graph["importedFiles"]["common.targets"],
        )

    def test_rejects_unresolved_in_repository_analyzer(self) -> None:
        consumer = self.evaluation(
            self.consumer,
            "bin/Release/net10.0/Consumer.dll",
            analyzers=[{"Identity": "../../sources/Missing/bin/Missing.dll"}],
        )

        with self.assertRaisesRegex(ValueError, "Unresolved in-repository analyzer"):
            project_graph.build_graph([consumer], self.root)

    def test_rejects_unresolved_project_reference(self) -> None:
        consumer = self.evaluation(
            self.consumer,
            "bin/Release/net10.0/Consumer.dll",
            references=[{"Identity": "../../sources/Missing/Missing.csproj"}],
        )

        with self.assertRaisesRegex(ValueError, "Unresolved ProjectReference"):
            project_graph.build_graph([consumer], self.root)

    def test_rejects_dependency_cycles(self) -> None:
        first = self.evaluation(
            self.consumer,
            "bin/Release/net10.0/Consumer.dll",
            references=[{"Identity": "../../sources/Library/Library.csproj"}],
        )
        second = self.evaluation(
            self.library,
            "bin/Release/net10.0/Library.dll",
            references=[{"Identity": "../../tests/Consumer/Consumer.csproj"}],
        )

        with self.assertRaisesRegex(ValueError, "dependency cycle"):
            project_graph.build_graph([first, second], self.root)


    def test_tracks_direct_and_transitive_package_dependencies(self) -> None:
        project = self.consumer
        assets_directory = project.parent / "obj"
        assets_directory.mkdir(parents=True, exist_ok=True)
        assets_path = assets_directory / "project.assets.json"
        assets_path.write_text(
            __import__("json").dumps({
                "project": {
                    "frameworks": {
                        "net10.0": {
                            "dependencies": {
                                "Direct.Package": {"target": "Package", "version": "[1.2.0, )"}
                            }
                        }
                    }
                },
                "targets": {
                    "net10.0": {
                        "Direct.Package/1.2.3": {},
                        "Transitive.Package/4.5.6": {},
                    }
                },
            }),
            encoding="utf-8",
        )
        self.addCleanup(lambda: assets_directory.rmdir() if assets_directory.exists() else None)
        self.addCleanup(lambda: assets_path.unlink(missing_ok=True))

        consumer = self.evaluation(
            project,
            "bin/Release/net10.0/Consumer.dll",
        )
        consumer["items"]["PackageReference"] = [
            {"Identity": "Direct.Package", "Version": "1.2.0"}
        ]

        graph = project_graph.build_graph([consumer], self.root)

        self.assertEqual(
            [
                {
                    "project": "tests/Consumer/Consumer.csproj",
                    "id": "Direct.Package",
                    "direct": True,
                    "requestedVersion": "1.2.0",
                    "resolvedVersions": ["1.2.3"],
                },
                {
                    "project": "tests/Consumer/Consumer.csproj",
                    "id": "Transitive.Package",
                    "direct": False,
                    "requestedVersion": None,
                    "resolvedVersions": ["4.5.6"],
                },
            ],
            graph["packageDependencies"],
        )

    def test_rejects_missing_restore_assets_for_direct_package_reference(self) -> None:
        consumer = self.evaluation(
            self.consumer,
            "bin/Release/net10.0/Consumer.dll",
        )
        consumer["items"]["PackageReference"] = [
            {"Identity": "Missing.Assets.Package", "Version": "1.0.0"}
        ]

        with self.assertRaisesRegex(ValueError, "Restore assets are missing"):
            project_graph.build_graph([consumer], self.root)


if __name__ == "__main__":
    unittest.main()

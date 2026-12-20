from __future__ import annotations

import sys
import tempfile
import unittest
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "scripts"))

from validate_dynamodb_generator_package import (  # noqa: E402
    ANALYZER_ASSET,
    PACKAGE_ID,
    validate_diagnostic_tracking,
    validate_package_archive,
)


class DynamoDbGeneratorPackageValidationTests(unittest.TestCase):
    def setUp(self) -> None:
        self.temporary_directory = tempfile.TemporaryDirectory()
        self.root = Path(self.temporary_directory.name)
        self.generator_directory = self.root / "sources" / "Franz.Common.DynamoDB.Generators"
        self.generator_directory.mkdir(parents=True)
        (self.generator_directory / "DynamoDbDocumentGenerator.cs").write_text(
            'private static readonly DiagnosticDescriptor First = new("FRZDDB001", "title", "message", "category", DiagnosticSeverity.Error, true);\n'
            'private static readonly DiagnosticDescriptor Second = new("FRZDDB002", "title", "message", "category", DiagnosticSeverity.Error, true);\n',
            encoding="utf-8",
        )
        (self.generator_directory / "AnalyzerReleases.Unshipped.md").write_text(
            "## Unshipped\n\n"
            "Rule ID | Category | Severity | Notes\n"
            "--------|----------|----------|-------\n"
            "FRZDDB001 | DynamoDB.Serialization | Error | First rule.\n"
            "FRZDDB002 | DynamoDB.Serialization | Error | Second rule.\n",
            encoding="utf-8",
        )
        self.package = self.root / "generator.nupkg"

    def tearDown(self) -> None:
        self.temporary_directory.cleanup()

    def create_package(self, extra_assets: tuple[str, ...] = (), dependencies: str = "") -> None:
        nuspec = (
            "<package><metadata>"
            f"<id>{PACKAGE_ID}</id><version>3.0.2</version>"
            "<description>Roslyn incremental source generator for DynamoDB.</description>"
            f"{dependencies}"
            "</metadata></package>"
        )
        with zipfile.ZipFile(self.package, "w") as archive:
            archive.writestr(ANALYZER_ASSET, b"generator assembly")
            archive.writestr("readme.md", "# DynamoDB generator")
            archive.writestr(f"{PACKAGE_ID}.nuspec", nuspec)
            for asset in extra_assets:
                archive.writestr(asset, b"unexpected asset")

    def test_accepts_analyzer_only_package_with_complete_diagnostic_tracking(self) -> None:
        self.create_package()

        validate_diagnostic_tracking(self.root)
        validate_package_archive(self.package, "3.0.2")

    def test_rejects_runtime_compile_assets(self) -> None:
        self.create_package(("lib/netstandard2.0/Franz.Common.DynamoDB.Generators.dll",))

        with self.assertRaisesRegex(ValueError, "runtime/build assets"):
            validate_package_archive(self.package, "3.0.2")

    def test_rejects_compiler_dependencies_in_the_nuspec(self) -> None:
        self.create_package(
            dependencies='<dependencies><group targetFramework=".NETStandard2.0">'
            '<dependency id="Microsoft.CodeAnalysis.CSharp" version="4.14.0" />'
            "</group></dependencies>"
        )

        with self.assertRaisesRegex(ValueError, "compiler/runtime dependencies"):
            validate_package_archive(self.package, "3.0.2")

    def test_rejects_missing_diagnostic_tracking(self) -> None:
        (self.generator_directory / "AnalyzerReleases.Unshipped.md").write_text(
            "## Unshipped\n\nRule ID | Category | Severity | Notes\n"
            "--------|----------|----------|-------\n"
            "FRZDDB001 | DynamoDB.Serialization | Error | First rule.\n",
            encoding="utf-8",
        )

        with self.assertRaisesRegex(ValueError, "Untracked diagnostic descriptors: FRZDDB002"):
            validate_diagnostic_tracking(self.root)

    def test_rejects_diagnostic_ids_tracked_more_than_once(self) -> None:
        shipped = self.generator_directory / "AnalyzerReleases.Shipped.md"
        shipped.write_text(
            "## Release 3.0.2\n\nRule ID | Category | Severity | Notes\n"
            "--------|----------|----------|-------\n"
            "FRZDDB001 | DynamoDB.Serialization | Error | First rule.\n",
            encoding="utf-8",
        )

        with self.assertRaisesRegex(ValueError, "Duplicate diagnostic"):
            validate_diagnostic_tracking(self.root)


if __name__ == "__main__":
    unittest.main()

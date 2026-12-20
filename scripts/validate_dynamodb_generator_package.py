#!/usr/bin/env python3
"""Validate the DynamoDB source-generator NuGet package and diagnostic release tracking."""

from __future__ import annotations

import argparse
import re
import sys
import zipfile
import xml.etree.ElementTree as ET
from pathlib import Path

PACKAGE_ID = "Franz.Common.DynamoDB.Generators"
ANALYZER_ASSET = "analyzers/dotnet/cs/Franz.Common.DynamoDB.Generators.dll"
EXPECTED_DESCRIPTION = "Roslyn incremental source generator"
GENERATOR_DIRECTORY = Path("sources/Franz.Common.DynamoDB.Generators")


def local_name(tag: str) -> str:
    return tag.rsplit("}", 1)[-1]


def diagnostic_ids_from_source(source: str) -> set[str]:
    return set(re.findall(
        r'DiagnosticDescriptor\s+\w+\s*=\s*new\(\s*"(FRZDDB\d{3})"',
        source,
    ))


def diagnostic_ids_from_tracking(content: str) -> list[str]:
    return re.findall(r"^\s*(FRZDDB\d{3})\s*\|", content, re.MULTILINE)


def validate_diagnostic_tracking(repository_root: Path) -> None:
    generator_source = (
        repository_root / GENERATOR_DIRECTORY / "DynamoDbDocumentGenerator.cs"
    ).read_text(encoding="utf-8")
    declared = diagnostic_ids_from_source(generator_source)
    if not declared:
        raise ValueError("No FRZDDB diagnostic descriptors were found in the generator source.")

    tracking_directory = repository_root / GENERATOR_DIRECTORY
    tracking_files = [
        tracking_directory / "AnalyzerReleases.Unshipped.md",
        tracking_directory / "AnalyzerReleases.Shipped.md",
    ]

    tracked: list[str] = []
    for path in tracking_files:
        if path.is_file():
            tracked.extend(diagnostic_ids_from_tracking(path.read_text(encoding="utf-8")))

    duplicates = sorted({diagnostic_id for diagnostic_id in tracked if tracked.count(diagnostic_id) > 1})
    if duplicates:
        raise ValueError("Duplicate diagnostic release-tracking entries: " + ", ".join(duplicates))

    tracked_set = set(tracked)
    missing = sorted(declared - tracked_set)
    stale = sorted(tracked_set - declared)
    if missing or stale:
        details = []
        if missing:
            details.append("Untracked diagnostic descriptors: " + ", ".join(missing))
        if stale:
            details.append("Release-tracked diagnostics without descriptors: " + ", ".join(stale))
        raise ValueError("; ".join(details))


def validate_package_archive(package_path: Path, expected_version: str) -> None:
    if not package_path.is_file():
        raise ValueError(f"NuGet package does not exist: {package_path}")

    with zipfile.ZipFile(package_path) as archive:
        names = set(archive.namelist())
        if ANALYZER_ASSET not in names:
            raise ValueError(f"Analyzer package asset is missing: {ANALYZER_ASSET}")
        if "readme.md" not in names:
            raise ValueError("The analyzer NuGet package must include its root readme.md.")

        forbidden_roots = ("lib/", "ref/", "build/", "buildTransitive/", "contentFiles/")
        unexpected_assets = sorted(
            name for name in names
            if name.startswith(forbidden_roots)
        )
        if unexpected_assets:
            raise ValueError(
                "Analyzer-only package contains runtime/build assets: "
                + ", ".join(unexpected_assets)
            )

        analyzer_assets = sorted(
            name for name in names
            if name.startswith("analyzers/dotnet/cs/") and not name.endswith("/")
        )
        if analyzer_assets != [ANALYZER_ASSET]:
            raise ValueError(
                "Expected exactly one C# analyzer asset, found: "
                + (", ".join(analyzer_assets) if analyzer_assets else "(none)")
            )

        nuspecs = [name for name in names if name.lower().endswith(".nuspec")]
        if len(nuspecs) != 1:
            raise ValueError(f"Expected exactly one .nuspec, found {len(nuspecs)}.")

        root = ET.fromstring(archive.read(nuspecs[0]))
        metadata = next(
            (element for element in root if local_name(element.tag) == "metadata"),
            None,
        )
        if metadata is None:
            raise ValueError("The generator package .nuspec has no metadata element.")

        values = {
            local_name(element.tag): (element.text or "").strip()
            for element in metadata
        }
        if values.get("id") != PACKAGE_ID:
            raise ValueError(f"Expected package id '{PACKAGE_ID}', found '{values.get('id')}'.")
        if values.get("version") != expected_version:
            raise ValueError(
                f"Expected package version '{expected_version}', found '{values.get('version')}'."
            )
        if EXPECTED_DESCRIPTION not in values.get("description", ""):
            raise ValueError("The analyzer package description is missing its generator-specific identity.")

        dependencies = [
            element for element in metadata.iter()
            if local_name(element.tag) == "dependency"
        ]
        if dependencies:
            dependency_ids = sorted(
                element.attrib.get("id", "(unknown)")
                for element in dependencies
            )
            raise ValueError(
                "The analyzer package must not ship compiler/runtime dependencies: "
                + ", ".join(dependency_ids)
            )


def validate_package(package_path: Path, expected_version: str, repository_root: Path) -> None:
    validate_diagnostic_tracking(repository_root)
    validate_package_archive(package_path, expected_version)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--package", required=True, type=Path)
    parser.add_argument("--version", required=True)
    parser.add_argument(
        "--repository-root",
        type=Path,
        default=Path(__file__).resolve().parents[1],
    )
    args = parser.parse_args()

    try:
        validate_package(args.package, args.version, args.repository_root.resolve())
    except (OSError, ValueError, zipfile.BadZipFile, ET.ParseError) as error:
        print(f"::error::DynamoDB generator package validation failed: {error}", file=sys.stderr)
        return 1

    print(
        f"Validated {PACKAGE_ID} {args.version}: analyzer-only asset, package metadata, "
        "dependency isolation, and diagnostic release tracking."
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

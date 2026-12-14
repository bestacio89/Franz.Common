#!/usr/bin/env python3
"""Resolve changed files to affected test suites using the evaluated project graph."""

from __future__ import annotations

import argparse
import json
import subprocess
import sys
import xml.etree.ElementTree as ET
from pathlib import Path
from typing import Any

ROOT = Path(__file__).resolve().parents[1]
MANIFEST_PATH = ROOT / "scripts" / "test-suites.json"
GRAPH_PATH = ROOT / "artifacts" / "impact-graph" / "project-graph.json"

GLOBAL_INPUTS = {
    "global.json",
    "common.targets",
    "Directory.Build.props",
    "Directory.Build.targets",
    "Directory.Packages.props",
    "NuGet.config",
    "NuGet.Config",
}
GLOBAL_PREFIXES = (
    ".github/",
    "scripts/",
)


def load_json(path: Path) -> dict[str, Any]:
    with path.open(encoding="utf-8") as stream:
        value = json.load(stream)
    if not isinstance(value, dict):
        raise ValueError(f"Expected a JSON object in {path}.")
    return value


def changed_files(base_ref: str, head_ref: str) -> list[str]:
    result = subprocess.run(
        ["git", "diff", "--name-only", "--no-renames", f"{base_ref}...{head_ref}"],
        cwd=ROOT,
        check=False,
        capture_output=True,
        text=True,
        encoding="utf-8",
    )
    if result.returncode != 0:
        raise RuntimeError(
            "Unable to calculate the PR diff: " + (result.stderr or result.stdout).strip()
        )
    return sorted({line.strip().replace("\\", "/") for line in result.stdout.splitlines() if line.strip()})


def _parse_package_versions(xml_content: str) -> dict[str, tuple[str, str]]:
    if not xml_content.strip():
        return {}
    try:
        root = ET.fromstring(xml_content)
    except ET.ParseError as error:
        raise ValueError(f"Unable to parse Directory.Packages.props: {error}") from error

    versions: dict[str, tuple[str, str]] = {}
    for item in root.iter():
        if item.tag.split("}")[-1] != "PackageVersion":
            continue
        package_id = item.attrib.get("Include") or item.attrib.get("Update")
        version = item.attrib.get("Version")
        if not package_id or not version:
            raise ValueError(
                "Every PackageVersion entry must declare Include/Update and Version."
            )
        key = package_id.casefold()
        if key in versions:
            raise ValueError(f"Duplicate central package version entry: {package_id}")
        versions[key] = (package_id, version)
    return versions


def changed_central_package_ids(base_ref: str, head_ref: str) -> list[str]:
    base_result = subprocess.run(
        ["git", "show", f"{base_ref}:Directory.Packages.props"],
        cwd=ROOT,
        check=False,
        capture_output=True,
        text=True,
        encoding="utf-8",
    )
    head_result = subprocess.run(
        ["git", "show", f"{head_ref}:Directory.Packages.props"],
        cwd=ROOT,
        check=False,
        capture_output=True,
        text=True,
        encoding="utf-8",
    )
    # A newly introduced or deleted central catalog is a valid diff state.
    # The PR diff command has already validated both Git refs.
    before = _parse_package_versions(base_result.stdout if base_result.returncode == 0 else "")
    after = _parse_package_versions(head_result.stdout if head_result.returncode == 0 else "")
    changed = {
        key for key in set(before) | set(after)
        if before.get(key) != after.get(key)
    }
    return sorted(
        (after.get(key) or before[key])[0]
        for key in changed
    )



def direct_package_consumers_from_revision(
    revision: str,
    package_ids: set[str],
    project_ids: set[str],
) -> dict[str, set[str]]:
    """Read direct PackageReference declarations from a historical project revision."""
    consumers: dict[str, set[str]] = {package_id: set() for package_id in package_ids}
    for project_id in sorted(project_ids):
        result = subprocess.run(
            ["git", "show", f"{revision}:{project_id}"],
            cwd=ROOT,
            check=False,
            capture_output=True,
            text=True,
            encoding="utf-8",
        )
        if result.returncode != 0:
            continue
        try:
            project_xml = ET.fromstring(result.stdout)
        except ET.ParseError as error:
            raise ValueError(
                f"Unable to parse base-revision project {project_id}: {error}"
            ) from error
        for item in project_xml.iter():
            if item.tag.split("}")[-1] != "PackageReference":
                continue
            package_id = item.attrib.get("Include") or item.attrib.get("Update")
            if not package_id:
                continue
            if "$(" in package_id:
                raise ValueError(
                    f"Dynamic PackageReference identity in {project_id} cannot be "
                    "resolved safely for central-package impact analysis."
                )
            normalized_id = package_id.casefold()
            if normalized_id in consumers:
                consumers[normalized_id].add(project_id)
    return consumers

def reverse_dependency_closure(
    seeds: set[str],
    edges: list[dict[str, Any]],
) -> set[str]:
    reverse: dict[str, set[str]] = {}
    for edge in edges:
        consumer = edge.get("from")
        dependency = edge.get("to")
        if not isinstance(consumer, str) or not isinstance(dependency, str):
            raise ValueError(f"Malformed dependency edge: {edge!r}")
        reverse.setdefault(dependency, set()).add(consumer)

    affected = set(seeds)
    pending = list(sorted(seeds))
    while pending:
        dependency = pending.pop()
        for consumer in sorted(reverse.get(dependency, set())):
            if consumer not in affected:
                affected.add(consumer)
                pending.append(consumer)
    return affected


def project_directory_owners(path: str, project_ids: set[str]) -> list[str]:
    """Infer an owner for an otherwise-unmapped file inside one project directory.

    The most specific project directory wins. Multiple projects sharing that
    directory remain ambiguous and must trigger the conservative fallback.
    """
    matches: list[tuple[int, str]] = []
    for project_id in project_ids:
        project_directory = Path(project_id).parent.as_posix()
        if project_directory == ".":
            continue
        if path.startswith(f"{project_directory}/"):
            matches.append((len(project_directory), project_id))

    if not matches:
        return []

    most_specific_length = max(length for length, _ in matches)
    return sorted(
        project_id
        for length, project_id in matches
        if length == most_specific_length
    )


def resolve_impact(
    graph: dict[str, Any],
    manifest: dict[str, Any],
    files: list[str],
    central_package_ids: list[str] | None = None,
    force_full: bool = False,
    base_package_owners: dict[str, set[str]] | None = None,
) -> dict[str, Any]:
    projects = graph.get("projects")
    edges = graph.get("edges")
    file_owners = graph.get("fileOwners")
    imported_files = graph.get("importedFiles")
    package_dependencies = graph.get("packageDependencies")
    suites = manifest.get("suites")

    if graph.get("schemaVersion") != 2:
        raise ValueError("Unsupported project graph schema; regenerate the evaluated graph.")
    if not all(isinstance(value, list) for value in (projects, edges, package_dependencies)):
        raise ValueError("The project graph is missing required project, edge, or package data.")
    if not all(isinstance(value, dict) for value in (file_owners, imported_files, suites)):
        raise ValueError("The project graph or test-suite manifest is malformed.")

    project_ids = {item.get("path") for item in projects if isinstance(item, dict)}
    if not project_ids or None in project_ids:
        raise ValueError("The project graph contains no valid project identities.")

    fallback_reasons: list[str] = []
    seeds: set[str] = set()
    normalized_files = sorted({path.replace("\\", "/").removeprefix("./") for path in files})

    if force_full:
        fallback_reasons.append("Full validation is required for this workflow event.")
    elif not normalized_files:
        fallback_reasons.append("The PR diff contains no changed files.")

    package_ids = {package_id.casefold() for package_id in (central_package_ids or [])}
    if "Directory.Packages.props" in normalized_files and not package_ids:
        fallback_reasons.append(
            "Directory.Packages.props changed but no changed package identities were resolved."
        )

    for path in normalized_files:
        if path in GLOBAL_INPUTS:
            if path == "Directory.Packages.props" and package_ids:
                continue
            fallback_reasons.append(f"Global build or dependency policy changed: {path}")
            continue
        if any(path.startswith(prefix) for prefix in GLOBAL_PREFIXES):
            fallback_reasons.append(f"CI tooling or workflow changed: {path}")
            continue
        if path == "Directory.Packages.props":
            continue

        if path in project_ids:
            seeds.add(path)
            continue

        owners = file_owners.get(path) or imported_files.get(path)
        if owners is not None:
            if not isinstance(owners, list) or not owners:
                fallback_reasons.append(f"File ownership is incomplete for {path}")
            else:
                seeds.update(owners)
            continue

        inferred_owners = project_directory_owners(path, project_ids)
        if len(inferred_owners) == 1:
            seeds.add(inferred_owners[0])
            continue
        if len(inferred_owners) > 1:
            fallback_reasons.append(
                f"Changed path has ambiguous project-directory ownership: {path} "
                f"({', '.join(inferred_owners)})"
            )
            continue

        fallback_reasons.append(f"Changed path has no evaluated project owner: {path}")

    if package_ids:
        package_owners: dict[str, set[str]] = {}
        for dependency in package_dependencies:
            if not isinstance(dependency, dict):
                raise ValueError(f"Malformed package dependency record: {dependency!r}")
            package_id = dependency.get("id")
            project = dependency.get("project")
            if not isinstance(package_id, str) or project not in project_ids:
                raise ValueError(f"Invalid package dependency ownership: {dependency!r}")
            direct = dependency.get("direct")
            if not isinstance(direct, bool):
                raise ValueError(f"Package dependency is missing a valid direct flag: {dependency!r}")
            if direct:
                package_owners.setdefault(package_id.casefold(), set()).add(project)

        for package_id, owners in (base_package_owners or {}).items():
            normalized_id = package_id.casefold()
            if normalized_id not in package_ids:
                continue
            if not isinstance(owners, set) or not owners.issubset(project_ids):
                raise ValueError(
                    f"Invalid base-revision package ownership for '{package_id}': {owners!r}"
                )
            package_owners.setdefault(normalized_id, set()).update(owners)

        for package_id in sorted(package_ids):
            owners = package_owners.get(package_id)
            if not owners:
                fallback_reasons.append(
                    f"Changed central package has no resolved consumers: {package_id}"
                )
            else:
                seeds.update(owners)

    if fallback_reasons:
        selected_projects = sorted(project_ids)
        selected_test_projects = sorted(
            project for project in project_ids if project.startswith("tests/")
        )
        selected_suites = sorted(suites)
        mode = "full-fallback"
    else:
        affected = reverse_dependency_closure(seeds, edges)
        selected_projects = sorted(affected)
        manifest_owners: dict[str, str] = {}
        for suite_name, suite in suites.items():
            if not isinstance(suite, dict):
                raise ValueError(f"Malformed suite definition: {suite_name}")
            for project in [*suite.get("projects", []), *suite.get("isolatedProjects", [])]:
                if project in manifest_owners:
                    raise ValueError(f"Test project is assigned more than once: {project}")
                manifest_owners[project] = suite_name

        selected_test_projects = sorted(
            project for project in affected
            if project.startswith("tests/") and project in manifest_owners
        )
        if not selected_test_projects:
            fallback_reasons.append(
                "No manifest-owned test project was found in the affected dependency closure."
            )
            selected_projects = sorted(project_ids)
            selected_test_projects = sorted(
                project for project in project_ids if project.startswith("tests/")
            )
            selected_suites = sorted(suites)
            mode = "full-fallback"
        else:
            selected_suites = sorted({
                manifest_owners[project] for project in selected_test_projects
            })
            mode = "selective-candidate"

    suite_plan: dict[str, Any] = {}
    for suite_name in selected_suites:
        suite = suites[suite_name]
        suite_projects = [
            project for project in [*suite.get("projects", []), *suite.get("isolatedProjects", [])]
            if project in selected_test_projects
        ]
        suite_plan[suite_name] = {
            "projects": sorted(suite_projects),
            "status": "Not evaluated",
        }

    return {
        "schemaVersion": 1,
        "mode": mode,
        "executionMode": "full" if mode == "full-fallback" else "selective",
        "fallbackReasons": sorted(set(fallback_reasons)),
        "changedFiles": normalized_files,
        "changedCentralPackages": sorted(central_package_ids or []),
        "seedProjects": sorted(seeds),
        "affectedProjects": selected_projects,
        "selectedTestProjects": selected_test_projects,
        "selectedSuites": selected_suites,
        "suites": suite_plan,
        "resultStates": {
            "passed": "Passed",
            "failed": "Failed",
            "skipped": "Skipped",
            "cancelled": "Cancelled",
            "notEvaluated": "Not evaluated",
        },
    }



def display_path(path: Path) -> str:
    """Format an artifact path without assuming it is already absolute or repository-local."""
    resolved = path.resolve()
    try:
        return resolved.relative_to(ROOT).as_posix()
    except ValueError:
        return str(resolved)

def write_github_outputs(path: Path, plan: dict[str, Any], manifest: dict[str, Any]) -> None:
    selected = set(plan["selectedSuites"])
    lines = [
        f"mode={plan['mode']}",
        f"execution_mode={plan['executionMode']}",
    ]
    for suite_name in sorted(manifest["suites"]):
        output_name = suite_name.replace("-", "_")
        lines.append(f"run_{output_name}={'true' if suite_name in selected else 'false'}")
    with path.open("a", encoding="utf-8") as stream:
        stream.write("\n".join(lines) + "\n")


def main() -> int:
    parser = argparse.ArgumentParser(
        description="Resolve changed files against the evaluated MSBuild dependency graph."
    )
    parser.add_argument("--base-ref")
    parser.add_argument("--head-ref")
    parser.add_argument("--full-validation", action="store_true")
    parser.add_argument("--github-output", type=Path)
    parser.add_argument("--graph", type=Path, default=GRAPH_PATH)
    parser.add_argument("--manifest", type=Path, default=MANIFEST_PATH)
    parser.add_argument("--output", type=Path, default=ROOT / "artifacts" / "impact-graph" / "impact-plan.json")
    args = parser.parse_args()

    try:
        graph = load_json(args.graph)
        manifest = load_json(args.manifest)
        if args.full_validation:
            files = []
            package_ids = []
        else:
            if not args.base_ref or not args.head_ref:
                raise ValueError("--base-ref and --head-ref are required unless --full-validation is set.")
            files = changed_files(args.base_ref, args.head_ref)
            package_ids = (
                changed_central_package_ids(args.base_ref, args.head_ref)
                if "Directory.Packages.props" in files else []
            )
            base_package_owners = (
                direct_package_consumers_from_revision(
                    args.base_ref,
                    {package_id.casefold() for package_id in package_ids},
                    {project["path"] for project in graph["projects"]},
                )
                if package_ids else {}
            )
        if args.full_validation:
            base_package_owners = {}
        plan = resolve_impact(
            graph,
            manifest,
            files,
            package_ids,
            force_full=args.full_validation,
            base_package_owners=base_package_owners,
        )
        args.output.parent.mkdir(parents=True, exist_ok=True)
        args.output.write_text(json.dumps(plan, indent=2, sort_keys=True) + "\n", encoding="utf-8")
        if args.github_output:
            write_github_outputs(args.github_output, plan, manifest)
    except (OSError, json.JSONDecodeError, RuntimeError, ValueError) as error:
        print(f"::error::Impact resolution failed: {error}", file=sys.stderr)
        return 2

    print(
        f"Impact plan ({plan['mode']}): {len(plan['seedProjects'])} seeds, "
        f"{len(plan['affectedProjects'])} affected projects, "
        f"{len(plan['selectedTestProjects'])} test projects, "
        f"{len(plan['selectedSuites'])} suites."
    )
    for reason in plan["fallbackReasons"]:
        print(f"::warning::{reason}")
    print(f"Impact plan artifact: {display_path(args.output)}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

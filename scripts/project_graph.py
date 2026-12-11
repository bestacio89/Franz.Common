#!/usr/bin/env python3
"""Extract and validate the evaluated MSBuild project dependency graph."""

from __future__ import annotations

import argparse
import concurrent.futures
import json
import os
import subprocess
import sys
from pathlib import Path
from typing import Any

ROOT = Path(__file__).resolve().parents[1]
PROJECT_DIRECTORIES = ("sources", "tests", "benchmarks")
EXCLUDED_DIRECTORY_NAMES = {".git", "bin", "obj", ".venv", "node_modules"}
QUERY_PROPERTIES = "MSBuildProjectFullPath,MSBuildAllProjects,TargetPath"
QUERY_ITEMS = "ProjectReference,Analyzer,Compile,AdditionalFiles"


def repo_path(path: Path, root: Path) -> str:
    resolved = path.resolve()
    try:
        return resolved.relative_to(root.resolve()).as_posix()
    except ValueError:
        return str(resolved)


def resolve_item_path(item: dict[str, Any], project_directory: Path) -> Path:
    value = item.get("FullPath") or item.get("Identity") or item.get("Include")
    if not isinstance(value, str) or not value.strip():
        raise ValueError(f"MSBuild item has no usable path: {item!r}")
    path = Path(value)
    return path.resolve() if path.is_absolute() else (project_directory / path).resolve()


def discover_projects(root: Path = ROOT) -> list[Path]:
    projects: list[Path] = []
    for directory in PROJECT_DIRECTORIES:
        search_root = root / directory
        if not search_root.is_dir():
            continue
        for path in search_root.rglob("*.csproj"):
            if not any(part in EXCLUDED_DIRECTORY_NAMES for part in path.parts):
                projects.append(path.resolve())
    return sorted(set(projects))


def evaluate_project(project: Path, configuration: str) -> dict[str, Any]:
    command = [
        "dotnet",
        "msbuild",
        str(project),
        "-nologo",
        f"-property:Configuration={configuration}",
        f"-getProperty:{QUERY_PROPERTIES}",
        f"-getItem:{QUERY_ITEMS}",
    ]
    result = subprocess.run(
        command,
        cwd=ROOT,
        check=False,
        capture_output=True,
        text=True,
        encoding="utf-8",
    )
    if result.returncode != 0:
        details = (result.stdout + "\n" + result.stderr).strip()
        raise RuntimeError(
            f"MSBuild evaluation failed for {repo_path(project, ROOT)} "
            f"(exit {result.returncode}):\n{details}"
        )
    try:
        payload = json.loads(result.stdout)
    except json.JSONDecodeError as error:
        raise RuntimeError(
            f"MSBuild returned invalid JSON for {repo_path(project, ROOT)}: "
            f"{error}\n{result.stdout[:4000]}"
        ) from error

    properties = payload.get("Properties")
    items = payload.get("Items")
    if not isinstance(properties, dict) or not isinstance(items, dict):
        raise RuntimeError(
            f"MSBuild query response for {repo_path(project, ROOT)} "
            "does not contain Properties and Items objects."
        )
    return {
        "project": str(project),
        "properties": properties,
        "items": items,
    }


def _item_list(items: dict[str, Any], name: str) -> list[dict[str, Any]]:
    value = items.get(name, [])
    if not isinstance(value, list):
        raise ValueError(f"MSBuild item collection '{name}' is not an array.")
    return [item for item in value if isinstance(item, dict)]


def _is_inside(path: Path, root: Path) -> bool:
    try:
        path.resolve().relative_to(root.resolve())
        return True
    except ValueError:
        return False


def build_graph(evaluations: list[dict[str, Any]], root: Path = ROOT) -> dict[str, Any]:
    root = root.resolve()
    nodes: dict[str, dict[str, Any]] = {}
    target_owners: dict[str, str] = {}

    for evaluation in evaluations:
        project = Path(evaluation["project"]).resolve()
        project_id = repo_path(project, root)
        properties = evaluation["properties"]
        target_path_value = properties.get("TargetPath")
        target_path = None
        if isinstance(target_path_value, str) and target_path_value.strip():
            target = Path(target_path_value)
            target_path = target.resolve() if target.is_absolute() else (
                project.parent / target
            ).resolve()

        category = project.relative_to(root).parts[0]
        nodes[project_id] = {
            "path": project_id,
            "category": category,
            "targetPath": repo_path(target_path, root) if target_path else None,
        }
        if target_path:
            target_owners[os.path.normcase(str(target_path))] = project_id

    edges: set[tuple[str, str, str, str]] = set()
    file_owners: dict[str, set[str]] = {}
    imported_files: dict[str, set[str]] = {}
    unresolved_references: list[dict[str, str]] = []
    unresolved_analyzers: list[dict[str, str]] = []

    for evaluation in evaluations:
        project = Path(evaluation["project"]).resolve()
        project_id = repo_path(project, root)
        project_directory = project.parent
        properties = evaluation["properties"]
        items = evaluation["items"]

        for item in _item_list(items, "ProjectReference"):
            target = resolve_item_path(item, project_directory)
            target_id = repo_path(target, root)
            if target_id not in nodes:
                unresolved_references.append({
                    "from": project_id,
                    "reference": target_id,
                })
                continue
            metadata = item.get("OutputItemType", "")
            reference_kind = "ProjectReference"
            edges.add((project_id, target_id, reference_kind, str(metadata)))

        for item in _item_list(items, "Analyzer"):
            analyzer = resolve_item_path(item, project_directory)
            if not _is_inside(analyzer, root):
                continue
            owner = target_owners.get(os.path.normcase(str(analyzer)))
            if owner is None:
                unresolved_analyzers.append({
                    "from": project_id,
                    "analyzer": repo_path(analyzer, root),
                })
                continue
            edges.add((project_id, owner, "Analyzer", ""))

        for item_name in ("Compile", "AdditionalFiles"):
            for item in _item_list(items, item_name):
                source = resolve_item_path(item, project_directory)
                if not _is_inside(source, root):
                    continue
                source_id = repo_path(source, root)
                if any(part in {"bin", "obj"} for part in Path(source_id).parts):
                    continue
                file_owners.setdefault(source_id, set()).add(project_id)

        imports = properties.get("MSBuildAllProjects", "")
        if isinstance(imports, str):
            for imported in filter(None, imports.split(";")):
                path = Path(imported)
                if not path.is_absolute():
                    path = project_directory / path
                path = path.resolve()
                if _is_inside(path, root):
                    imported_files.setdefault(repo_path(path, root), set()).add(project_id)

    graph = {
        "schemaVersion": 1,
        "projects": [nodes[key] for key in sorted(nodes)],
        "edges": [
            {
                "from": source,
                "to": target,
                "kind": kind,
                "outputItemType": output_item_type,
            }
            for source, target, kind, output_item_type in sorted(edges)
        ],
        "fileOwners": {
            path: sorted(owners) for path, owners in sorted(file_owners.items())
        },
        "importedFiles": {
            path: sorted(owners) for path, owners in sorted(imported_files.items())
        },
        "unresolvedProjectReferences": sorted(
            unresolved_references, key=lambda item: (item["from"], item["reference"])
        ),
        "unresolvedInternalAnalyzers": sorted(
            unresolved_analyzers, key=lambda item: (item["from"], item["analyzer"])
        ),
    }
    validate_graph(graph)
    return graph


def validate_graph(graph: dict[str, Any]) -> None:
    project_ids = {project["path"] for project in graph["projects"]}
    if len(project_ids) != len(graph["projects"]):
        raise ValueError("Duplicate project paths were found in the evaluated graph.")

    if graph["unresolvedProjectReferences"]:
        details = "; ".join(
            f'{item["from"]} -> {item["reference"]}'
            for item in graph["unresolvedProjectReferences"]
        )
        raise ValueError(f"Unresolved ProjectReference items: {details}")

    if graph["unresolvedInternalAnalyzers"]:
        details = "; ".join(
            f'{item["from"]} -> {item["analyzer"]}'
            for item in graph["unresolvedInternalAnalyzers"]
        )
        raise ValueError(f"Unresolved in-repository analyzer references: {details}")

    adjacency: dict[str, list[str]] = {project: [] for project in project_ids}
    for edge in graph["edges"]:
        source, target = edge["from"], edge["to"]
        if source not in project_ids or target not in project_ids:
            raise ValueError(f"Graph edge points to an unknown project: {edge!r}")
        adjacency[source].append(target)

    visiting: set[str] = set()
    visited: set[str] = set()

    def visit(project: str) -> None:
        if project in visiting:
            raise ValueError(f"Project dependency cycle detected at '{project}'.")
        if project in visited:
            return
        visiting.add(project)
        for dependency in adjacency[project]:
            visit(dependency)
        visiting.remove(project)
        visited.add(project)

    for project in sorted(project_ids):
        visit(project)

    for path, owners in graph["fileOwners"].items():
        if not owners or not set(owners).issubset(project_ids):
            raise ValueError(f"Invalid source ownership for '{path}': {owners!r}")
    for path, owners in graph["importedFiles"].items():
        if not owners or not set(owners).issubset(project_ids):
            raise ValueError(f"Invalid imported-file ownership for '{path}': {owners!r}")


def create_graph(configuration: str, max_workers: int = 4) -> dict[str, Any]:
    projects = discover_projects()
    if not projects:
        raise RuntimeError("No projects were discovered under sources/, tests/, or benchmarks/.")

    failures: list[str] = []
    evaluations: list[dict[str, Any]] = []
    with concurrent.futures.ThreadPoolExecutor(max_workers=max_workers) as executor:
        futures = {
            executor.submit(evaluate_project, project, configuration): project
            for project in projects
        }
        for future in concurrent.futures.as_completed(futures):
            try:
                evaluations.append(future.result())
            except Exception as error:  # Fail closed: partial graphs are never emitted.
                failures.append(str(error))

    if failures:
        raise RuntimeError(
            "Evaluated project graph is incomplete:\n- " + "\n- ".join(sorted(failures))
        )
    return build_graph(evaluations)


def main() -> int:
    parser = argparse.ArgumentParser(
        description="Evaluate MSBuild projects and validate their dependency graph."
    )
    parser.add_argument("--configuration", default="Release")
    parser.add_argument("--max-workers", type=int, default=4)
    parser.add_argument(
        "--output",
        type=Path,
        default=ROOT / "artifacts" / "impact-graph" / "project-graph.json",
    )
    args = parser.parse_args()

    if args.max_workers < 1:
        parser.error("--max-workers must be at least 1")

    try:
        graph = create_graph(args.configuration, args.max_workers)
        args.output.parent.mkdir(parents=True, exist_ok=True)
        args.output.write_text(
            json.dumps(graph, indent=2, sort_keys=True) + "\n",
            encoding="utf-8",
        )
    except (OSError, RuntimeError, ValueError) as error:
        print(f"::error::Project graph validation failed: {error}", file=sys.stderr)
        return 2

    print(
        "Validated evaluated MSBuild graph: "
        f"{len(graph['projects'])} projects, {len(graph['edges'])} dependency edges, "
        f"{len(graph['fileOwners'])} source/additional files, "
        f"{len(graph['importedFiles'])} imported build files."
    )
    print(f"Graph artifact: {args.output.relative_to(ROOT)}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

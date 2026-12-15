#!/usr/bin/env python3
"""Validate selected-suite evidence and full-matrix evidence for impact-driven CI."""

from __future__ import annotations

import argparse
import json
import os
import sys
from pathlib import Path
from typing import Any

STATES = {"Passed", "Failed", "Skipped", "Cancelled", "Not evaluated"}
ENV = {
    "database": "DATABASE_JOB_RESULT",
    "messaging": "MESSAGING_JOB_RESULT",
    "core": "CORE_JOB_RESULT",
    "integration": "INTEGRATION_JOB_RESULT",
    "http": "HTTP_JOB_RESULT",
}
ATTEMPT_ARTIFACTS = {
    "quality": "quality-gate-reports",
    "database": "database-test-reports",
    "messaging": "messaging-test-reports",
    "core": "core-test-reports",
    "integration": "integration-test-reports",
    "http": "http-test-reports",
}


def read_json(path: Path) -> dict[str, Any]:
    with path.open(encoding="utf-8") as stream:
        value = json.load(stream)
    if not isinstance(value, dict):
        raise ValueError(f"Expected a JSON object in {path}.")
    return value


def find_one(root: Path, name: str) -> Path | None:
    matches = sorted(root.rglob(name)) if root.exists() else []
    if len(matches) > 1:
        raise ValueError(f"Expected at most one {name} under {root}; found {len(matches)}.")
    return matches[0] if matches else None


def latest_attempt_artifact(root: Path, suite: str) -> Path | None:
    """Select the newest artifact for a producer, not an arbitrary duplicate name."""
    prefix = ATTEMPT_ARTIFACTS[suite] + "-attempt-"
    matches: list[tuple[int, Path]] = []
    if not root.exists():
        return None
    for candidate in root.iterdir():
        if not candidate.is_dir() or not candidate.name.startswith(prefix):
            continue
        attempt_text = candidate.name.removeprefix(prefix)
        if not attempt_text.isdecimal() or int(attempt_text) < 1:
            raise ValueError(f"Malformed attempt-scoped evidence artifact: {candidate.name}")
        matches.append((int(attempt_text), candidate))
    if not matches:
        # Legacy layout remains useful for deterministic unit fixtures and local runs.
        legacy = root / suite
        return legacy if legacy.is_dir() else None
    newest = max(attempt for attempt, _ in matches)
    selected = [path for attempt, path in matches if attempt == newest]
    if len(selected) != 1:
        raise ValueError(
            f"Ambiguous {suite} evidence: multiple artifacts exist for attempt {newest}."
        )
    return selected[0]


def job_state(value: str | None) -> str:
    return {
        "success": "Passed",
        "failure": "Failed",
        "cancelled": "Cancelled",
        "skipped": "Skipped",
    }.get((value or "").casefold(), "Not evaluated")


def suite_state(
    name: str,
    root: Path,
    job: str | None,
    selected: bool,
    execution_mode: str,
) -> tuple[str, str]:
    workflow = job_state(job)
    if execution_mode == "selective" and not selected and workflow == "Skipped":
        return "Skipped", "Intentionally not executed; excluded by the impact plan."

    # The workflow conclusion is authoritative for whether this producer actually
    # executed. A stale or retained summary artifact must never override a skipped,
    # cancelled, or failed job. Selective, unselected skips are handled above.
    if workflow in {"Failed", "Cancelled", "Skipped"}:
        return workflow, f"Latest workflow job conclusion was {job}."

    artifact = latest_attempt_artifact(root, name)
    if artifact is None:
        return "Not evaluated", "No suite evidence artifact was produced."
    path = find_one(artifact, "summary.json")
    if path is None:
        return "Not evaluated", "Latest attempt artifact contains no suite summary."
    status = str(read_json(path).get("status", "")).casefold()
    attempt = artifact.name.rsplit("-", 1)[-1]
    if status == "passed":
        return "Passed", f"attempt {attempt} suite summary reports passed."
    if status == "failed":
        return "Failed", f"attempt {attempt} suite summary reports failed."
    return "Not evaluated", "Latest attempt suite summary has no recognized terminal status."


def quality_state(
    root: Path,
    quality_job: str | None,
    native_job: str | None,
) -> tuple[str, str]:
    native = job_state(native_job)
    quality = job_state(quality_job)
    if native in {"Failed", "Cancelled", "Skipped"}:
        return native, f"Native AOT matrix concluded {native_job}."
    if quality in {"Cancelled", "Skipped"}:
        return quality, f"Quality workflow concluded {quality_job}."

    artifact = latest_attempt_artifact(root, "quality")
    if artifact is None:
        if quality == "Failed":
            return "Failed", "Quality evidence artifact missing after failed job."
        return "Not evaluated", "No quality evidence artifact was produced."
    marker = find_one(artifact, "quality-validation.json")
    if marker is None:
        if quality == "Failed":
            return "Failed", "Quality validation marker missing after failed job."
        return "Not evaluated", "Latest quality attempt contains no validation marker."
    if str(read_json(marker).get("status", "")).casefold() != "passed":
        return "Failed", "Latest quality validation marker does not report Passed."
    if native != "Passed":
        return "Not evaluated", f"Native AOT matrix state is {native}."
    attempt = artifact.name.rsplit("-", 1)[-1]
    return "Passed", f"Quality validation marker passed in attempt {attempt}; Native AOT passed."


def coverage(items: dict[str, dict[str, str]], allow_skipped: bool = False) -> str:
    states = [item["status"] for item in items.values()]
    if all(state == "Passed" for state in states):
        return "Passed"
    if any(state in {"Failed", "Cancelled"} for state in states):
        return "Failed"
    if any(state == "Not evaluated" for state in states):
        return "Not evaluated"
    if allow_skipped and any(state == "Skipped" for state in states):
        return "Not evaluated"
    return "Failed"


def aggregate(
    plan: dict[str, Any],
    manifest: dict[str, Any],
    root: Path,
    jobs: dict[str, str | None],
) -> dict[str, Any]:
    suites = manifest.get("suites")
    selected = plan.get("selectedSuites")
    execution_mode = plan.get("executionMode", "shadow")
    if execution_mode not in {"full", "selective", "shadow", "none"}:
        raise ValueError(f"Unsupported impact execution mode: {execution_mode}")
    if not isinstance(suites, dict) or not isinstance(selected, list):
        raise ValueError("Impact plan or suite manifest is malformed.")
    if execution_mode == "none":
        if selected or plan.get("mode") != "no-op":
            raise ValueError("No-op execution requires a no-op plan with no selected suites.")
        return {
            "schemaVersion": 1,
            "executionMode": "none",
            "resolverMode": "no-op",
            "selectedSuites": [],
            "suiteResults": {},
            "comparison": {
                "selectedSuiteResults": {},
                "unselectedSuiteResults": {},
                "selectedSuiteCoverage": "Not required",
                "fullMatrixCoverage": "Not required",
            },
            "resultStates": sorted(STATES),
            "workflowJobs": jobs,
        }
    if not selected:
        raise ValueError("Impact plan selects no suites.")
    if any(not isinstance(name, str) or name not in suites for name in selected):
        raise ValueError("Impact plan selects a suite absent from the manifest.")

    selected_set = set(selected)
    evidence_root = root / "evidence"
    if not evidence_root.is_dir():
        evidence_root = root
    states: dict[str, dict[str, str]] = {}
    for name in sorted(suites):
        if name == "quality":
            state, detail = quality_state(evidence_root, jobs.get("quality"), jobs.get("native-aot"))
        else:
            state, detail = suite_state(
                name, evidence_root, jobs.get(name), name in selected_set, execution_mode
            )
        if state not in STATES:
            raise ValueError(f"Invalid state for {name}: {state}")
        states[name] = {"status": state, "detail": detail}

    selected_results = {name: states[name] for name in sorted(selected_set)}
    unselected_results = {
        name: states[name] for name in sorted(set(states) - selected_set)
    }
    selected_coverage = coverage(selected_results)
    full_matrix_coverage = coverage(
        states, allow_skipped=execution_mode == "selective"
    )
    return {
        "schemaVersion": 1,
        "executionMode": execution_mode,
        "resolverMode": plan.get("mode", "unknown"),
        "selectedSuites": sorted(selected_set),
        "suiteResults": states,
        "comparison": {
            "selectedSuiteResults": selected_results,
            "unselectedSuiteResults": unselected_results,
            "selectedSuiteCoverage": selected_coverage,
            "fullMatrixCoverage": full_matrix_coverage,
        },
        "resultStates": sorted(STATES),
        "workflowJobs": jobs,
    }


def markdown(report: dict[str, Any]) -> str:
    if report["executionMode"] == "none":
        return "\n".join([
            "# Impact plan and validation evidence",
            "",
            "Resolver mode: no-op  ",
            "Execution mode: none  ",
            "Selected-suite coverage: Not required  ",
            "Full-matrix coverage: Not required",
            "",
            "Documentation-only change detected. No build, package, test, or Native AOT jobs were scheduled.",
            "",
        ])

    lines = [
        "# Impact plan and validation evidence",
        "",
        f"Resolver mode: {report['resolverMode']}  ",
        f"Execution mode: {report['executionMode']}  ",
        f"Selected-suite coverage: {report['comparison']['selectedSuiteCoverage']}  ",
        f"Full-matrix coverage: {report['comparison']['fullMatrixCoverage']}",
        "",
        "| Suite | Selected | Observed | Evidence |",
        "|---|---:|---|---|",
    ]
    selected = set(report["selectedSuites"])
    for name, item in report["suiteResults"].items():
        lines.append(
            f"| {name} | {'yes' if name in selected else 'no'} | "
            f"{item['status']} | {item['detail']} |"
        )
    if report["executionMode"] == "selective":
        lines.extend([
            "",
            "Only impact-selected suites were executed. Unselected suites are explicitly marked "
            "Skipped; full-matrix coverage is therefore Not evaluated.",
        ])
    else:
        lines.extend(["", "Full validation was requested. Every configured suite must produce passing evidence."])
    lines.extend(["", "Missing evidence is Not evaluated, never Passed."])
    return "\n".join(lines) + "\n"


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--input-root", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--summary-file", type=Path)
    parser.add_argument("--plan", type=Path)
    parser.add_argument("--manifest", type=Path)
    args = parser.parse_args()

    repository_root = Path(__file__).resolve().parents[1]
    plan_path = args.plan or (
        args.input_root / "quality" / "artifacts" / "impact-graph" / "impact-plan.json"
    )
    manifest_path = args.manifest or repository_root / "scripts" / "test-suites.json"
    jobs = {
        "quality": os.environ.get("QUALITY_JOB_RESULT"),
        "native-aot": os.environ.get("NATIVE_AOT_JOB_RESULT"),
        **{name: os.environ.get(variable) for name, variable in ENV.items()},
    }
    try:
        report = aggregate(
            read_json(plan_path), read_json(manifest_path), args.input_root, jobs
        )
        args.output.parent.mkdir(parents=True, exist_ok=True)
        args.output.write_text(
            json.dumps(report, indent=2, sort_keys=True) + "\n", encoding="utf-8"
        )
        rendered = markdown(report)
        if args.summary_file:
            args.summary_file.parent.mkdir(parents=True, exist_ok=True)
            with args.summary_file.open("a", encoding="utf-8") as stream:
                stream.write(rendered)
        print(rendered, end="")
    except (OSError, json.JSONDecodeError, ValueError) as error:
        print(f"::error::Impact result aggregation failed: {error}", file=sys.stderr)
        return 2

    if report["executionMode"] == "none":
        return 0
    if report["comparison"]["selectedSuiteCoverage"] != "Passed":
        print("::error::Selected suites did not produce complete passing evidence.")
        return 1
    if report["executionMode"] != "selective" and report["comparison"]["fullMatrixCoverage"] != "Passed":
        print("::error::Full validation did not produce complete passing evidence.")
        return 1
    if report["executionMode"] == "selective":
        unexpected = {
            name: item["status"]
            for name, item in report["comparison"]["unselectedSuiteResults"].items()
            if item["status"] not in {"Skipped", "Passed"}
        }
        if unexpected:
            print(f"::error::Unselected suites produced incomplete or failing evidence: {unexpected}")
            return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

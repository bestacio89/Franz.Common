# Impact-Driven CI Validation

## 1. Purpose and operating model

The dependency-validation workflow uses an evaluated MSBuild dependency graph to select the smallest complete test-suite scope affected by a pull request.

The impact plan is an execution contract. It is generated before package test and Native AOT fan-out, published as an immutable artifact, and consumed by every downstream validation job. A successful planner result is mandatory; a failed or missing plan blocks execution.

The system optimizes validation scope, not quality requirements. Selective execution must never weaken repository-wide build, package, security, architecture, ownership, or evidence gates.

## 2. Validation topology

```mermaid
flowchart TD
    TRIGGER["Pull request / mainline push / manual run"] --> PLAN["Impact planner"]
    PLAN -->|validated plan| GLOBAL["Global quality gates"]
    PLAN -->|run_database| DB["Database provider suite"]
    PLAN -->|run_messaging| MSG["Messaging and Saga suite"]
    PLAN -->|run_core| CORE["Core framework suite"]
    PLAN -->|run_integration| INT["Cross-cutting integration suite"]
    PLAN -->|run_http| HTTP["HTTP component and integration suite"]
    PLAN -->|run_quality| AOT["Native AOT matrix"]
    GLOBAL --> REPORT["Evidence aggregator"]
    DB --> REPORT
    MSG --> REPORT
    CORE --> REPORT
    INT --> REPORT
    HTTP --> REPORT
    AOT --> REPORT
    PLAN -.->|immutable plan and job result| REPORT
```

### Topology invariants

- The impact planner is the first job in the dependency-validation DAG.
- Every validation job depends directly on a successful planner result.
- Package suites and Native AOT execute in parallel with global quality gates; they do not wait for the global build.
- The evidence aggregator waits for all execution jobs and compares intended selection with observed execution.
- No downstream job infers a full run from missing outputs. Missing plan data blocks execution.
- Full validation remains mandatory for mainline pushes and manual full-validation runs.

## 3. Change classification and execution policy

The resolver classifies changes by their architectural responsibility. A path is never treated as harmless merely because it is outside a project directory.

| Change class | Resolver action | Validation scope |
|---|---|---|
| Source, project, analyzer, imported build input, or project-owned resource | Resolve owner and reverse dependency closure | Owning and dependent test suites |
| Central package catalog | Compare package identities across base and head; resolve direct consumers from both revisions | Suites in the consumer dependency closure |
| `scripts/test-suites.json` | Compare semantic suite definitions and ownership | Every changed suite; ownership validation remains mandatory |
| `Franz.Common.slnx` project membership | Compare project identities across base and head | Added/removed project dependency closure |
| CI implementation, workflow orchestration, graph extraction, resolver, report logic, or global build policy | Require full validation | Every configured suite and Native AOT |
| Unknown, ambiguous, incomplete, or unresolvable ownership | Fail closed to full validation | Every configured suite and Native AOT |

### 3.1 Test-suite ownership manifest

The suite manifest is configuration data, not CI implementation code. A semantic change to a suite's project ownership or execution configuration selects that suite rather than automatically selecting the entire matrix.

- The resolver compares base and head suite definitions, not merely the changed file path.
- A changed suite executes all projects assigned to that suite in the current manifest.
- The normal suite-ownership validator still checks global ownership consistency.
- A suite removed or renamed without an executable current target requires full fallback.
- A manifest schema-version change requires full fallback.
- A manifest file change with no identifiable semantic suite delta requires full fallback.
- Malformed JSON or invalid ownership metadata blocks planning; it must never be interpreted as a successful selective plan.

### 3.2 Solution membership

The project graph is extracted from evaluated MSBuild projects, while the solution file defines explicit solution membership. These are related but distinct inputs.

- The resolver compares the `Project Path` entries in the base and head solution documents.
- Added and removed project identities are mapped to the current evaluated graph.
- A project identity that cannot be resolved triggers full fallback.
- A solution-file edit without a resolvable membership delta triggers full fallback.
- Solution folders and display organization do not create dependency edges.

### 3.3 Rename-aware path ownership

Git rename metadata is part of impact evidence and must not be discarded.

- The resolver uses NUL-delimited, rename-aware Git diff output.
- Renamed project files establish old-to-new project-directory mappings.
- New paths are resolved against the current evaluated graph.
- Deleted companion paths under a recognized old project directory are normalized to the new directory before ownership resolution.
- Conflicting directory mappings are rejected.
- A rename that cannot be mapped safely remains an unknown ownership case and requires full fallback.

This policy avoids treating the deleted side of a recognized directory move as an unrelated unowned path.

### 3.4 Global governance changes

Changes to CI implementation or global build policy require full validation. This includes workflow definitions and executable tooling under `.github/` and `scripts/`, except the suite manifest's explicit semantic-delta policy above.

The exception is intentionally narrow. It does not apply to resolver code, graph extraction, test tooling, workflow topology tests, report generation, or other executable CI behavior.

## 4. Dependency and test ownership

- `scripts/project_graph.py` is the authoritative evaluated project/package graph extractor.
- `scripts/impact_resolver.py` maps changed paths and governance deltas to project seeds, reverse dependency closure, and suite selection.
- `scripts/test-suites.json` is the authoritative test-project ownership and execution-configuration manifest.
- `scripts/run-test-suite.py` validates ownership and executes named suites; the resolver does not construct ad-hoc test-project lists.
- Direct central package consumers are read from evaluated restore metadata and reconciled with base-revision project declarations.
- Specialized benchmark and load-test workflows retain their own execution boundaries.

## 5. Execution modes

| Trigger or condition | Required execution |
|---|---|
| Pull request with fully resolved project impact | Selective dependency closure |
| Pull request changing one or more suite definitions | Changed suite or suites, plus mandatory ownership validation |
| Pull request changing solution project membership | Added/removed project dependency closure |
| Pull request changing CI implementation or global build policy | Full validation |
| Pull request with unknown, ambiguous, incomplete, or unsafe ownership | Full fallback |
| Push to `develop` or `main` | Full validation |
| Manual `workflow_dispatch` | Full validation |

Full fallback is an explicit planner outcome. Planner failure is not a fallback: it blocks all downstream validation jobs.

## 6. Evidence and reporting requirements

- The planner publishes the exact changed paths, project seeds, affected project closure, selected test projects, selected suites, and fallback reasons.
- Every selected suite must produce attempt-scoped evidence for the current workflow attempt.
- The workflow conclusion is authoritative for whether a suite executed; stale artifacts cannot override a failed, cancelled, or skipped job.
- Missing evidence is `Not evaluated`, never `Passed`.
- Selected-suite coverage must be complete and passing.
- Unselected suites in selective mode are recorded as intentionally skipped.
- Full-matrix coverage is reported separately from selected-suite coverage.
- The evidence aggregator fails when selected validation evidence is incomplete or unsuccessful.

## 7. Mandatory quality gates

Selective execution does not suppress:

- solution build and package creation;
- package-content and package-consumer validation;
- NuGet security auditing and vulnerability enforcement;
- architecture-policy tests;
- test-suite ownership validation;
- impact-planning unit tests;
- Native AOT validation when the quality suite is selected or full validation is required.

## 8. Change control and regression requirements

Changes to the project graph extractor, resolver, suite manifest, workflow dependencies, job conditions, or evidence schema are CI-governance changes.

Every such change must include:

1. Unit tests for parsing, ownership, dependency closure, suite selection, and fallback behavior affected by the change.
2. Workflow-topology tests proving planner gating, parallel fan-out, and evidence aggregation invariants.
3. A full-validation run on the pull request that changes the orchestration contract.
4. A subsequent narrow source-only or package-only pull request demonstrating the intended selective execution behavior.

The following conditions are non-negotiable:

- Never suppress a global security, architecture, build, or ownership gate to reduce CI duration.
- Never convert missing or ambiguous evidence into a selective success.
- Never infer ownership from a broad path prefix when multiple project owners are possible.
- Never let suite-manifest changes silently remove test projects from validation.
- Never treat a green planner as proof that downstream test evidence passed.

The optimization target is the smallest *provably complete* validation scope. Correctness takes precedence over execution time.


## Documentation-only changes

Documentation is non-executable and must not seed project ownership or trigger validation. The impact resolver classifies Markdown and supported documentation formats independently of their directory, including package-local READMEs and files under `Docs/`.

For a documentation-only pull request, the planner performs a lightweight Git-diff preflight before .NET restore, dependency-graph evaluation, planner unit tests, build/package checks, test suites, or Native AOT. It publishes a `no-op` plan with execution mode `none`; downstream validation jobs are skipped and the evidence aggregator reports that validation was not required.

When documentation and code are changed together, documentation paths are discarded from impact calculation and only code/configuration changes determine validation. A rename is considered documentation-only only when both the old and new paths are documentation. Unknown non-documentation paths retain the fail-closed full-validation behavior.

# Impact-Driven CI Validation

## Purpose

The dependency-validation workflow uses the evaluated MSBuild dependency graph to select the smallest complete test-suite scope affected by a pull request. Selective execution is permitted only after a dedicated impact-planning job has successfully produced and published a validated plan.

The planner is an execution prerequisite, not a reporting step. It is the mandatory first job in the dependency-validation DAG and the sole prerequisite for downstream validation fan-out. Planning determines *what* must execute; it does not wait for global build and quality work to finish before releasing the selected suites.

## Execution topology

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

    PLAN -.->|plan artifact and job result| REPORT
```

### Why the graph is structured this way

- **Planning precedes execution:** the evaluated dependency graph and impact resolver must finish before any package test or Native AOT work becomes eligible. This prevents uncontrolled test execution before the affected scope is known.
- **The planner is the only fan-out gate:** each selected suite and the Native AOT matrix depends directly on `impact-plan`. A suite does not depend on `quality-gates`; otherwise a slow or unrelated global build would serialize the test fan-out and defeat the planner's orchestration role.
- **Global quality remains mandatory and parallel:** build, pack, package-consumer checks, NuGet auditing and architecture validation start after planning, independently of selected suites. Selective test execution never suppresses these repository-wide quality controls.
- **Selection is explicit:** suite outputs determine which suite jobs run. Native AOT is controlled by the quality-suite selection. Full-validation modes select every configured suite.
- **Aggregation is the convergence point:** the report waits for the planner, global gates and every suite/AOT job. It compares intended selection with observed execution and evidence; it does not control when execution begins.

## Workflow phases

1. **Impact planning**
   - Check out the repository with complete Git history.
   - Install the pinned .NET SDK.
   - Validate test-suite ownership and run the impact-tooling unit tests.
   - Restore the solution and in-repository projects outside the solution that participate in graph ownership.
   - Evaluate and validate the MSBuild dependency graph, including project references, analyzer edges, source/import ownership and direct/transitive NuGet package dependencies.
   - Resolve the pull-request diff against the evaluated graph, map affected test projects to the suite manifest, and publish the immutable `impact-plan` artifact and job outputs.
   - Restore is permitted to obtain MSBuild assets; this phase must not build package outputs or execute package test suites.

2. **Parallel fan-out after successful planning**
   - **Global quality gates:** build and pack the solution, validate package contents and package consumers, run mandatory architecture validation, and enforce NuGet security auditing.
   - **Impact-selected suites:** database, messaging, core, integration and HTTP jobs run only when selected by the planner or when full validation is required.
   - **Native AOT:** the matrix runs only when the quality suite is selected, or when full validation is required.
   - Every execution job depends directly on a successful planner result. Planner failure, cancellation or missing outputs blocks execution; it never triggers an unplanned full run.

3. **Evidence aggregation**
   - The aggregator waits for the planner, global quality gates, suite jobs and Native AOT matrix.
   - It compares the published plan with observed job conclusions and suite summary artifacts.
   - Selected suites require complete passing evidence. Missing evidence is `Not evaluated`, never `Passed`.
   - Unselected suites in selective mode are recorded as intentionally `Skipped`.
   - If planning fails, the workflow emits a failure report stating that downstream validation was blocked.

## Execution modes

| Trigger | Required execution |
|---|---|
| Pull request to `develop` or `main` | Resolve changed files and execute the selected dependency closure. Unsafe or unknown changes fall back to all suites. |
| Push to `develop` or `main` | Full validation. |
| Manual `workflow_dispatch` | Full validation. |

The resolver must fail closed for unknown ownership, incomplete graph/package data, global build or CI policy changes, incomplete suite ownership, missing package consumers, or an empty/unresolvable diff. Full fallback is represented explicitly in the plan.

## Dependency and test ownership

- `scripts/project_graph.py` is the authoritative evaluated project/package graph extractor.
- `scripts/impact_resolver.py` maps changed files and central package changes to the reverse dependency closure and suite selection.
- `scripts/test-suites.json` remains the authoritative ownership manifest for test projects and suite execution configuration. It is not a dependency graph.
- `scripts/run-test-suite.py` executes the named suites and validates ownership; the impact resolver selects suites, not ad-hoc project lists.
- Specialized benchmark and load-test workflows retain their own scopes and triggers.

## Required invariants

1. The planner is the first job in the dependency-validation DAG.
2. Every package test job and the Native AOT matrix has a direct dependency on the planner and requires its successful result.
3. Suite and Native AOT jobs must not depend on global quality gates; global gates and selected execution fan out in parallel after planning.
4. No downstream job infers a full run from missing outputs. Missing outputs or planner failure block execution.
5. Build, package, security-audit and architecture gates remain mandatory.
6. Mainline pushes and manual full runs execute every configured suite.
7. Selected suite evidence must be complete and passing; missing, skipped, cancelled or failed evidence cannot satisfy selected coverage.
8. Full fallback is mandatory whenever the resolver cannot prove a safe selective scope.
9. The workflow report records both intended selection and observed execution state.

## Change and review requirements

Changes to the project graph extractor, resolver, suite manifest, workflow dependencies, job conditions or report schema are CI-governance changes. They require:
- unit tests for graph/resolver/report behavior;
- workflow-topology regression tests proving the planner gates all execution jobs and suite jobs do not wait for global quality gates;
- a full-validation run on the PR that changes the orchestration contract;
- a subsequent narrow source-only or package-only PR to observe a real selective run.

Do not weaken security auditing, architecture gates, suite ownership validation or evidence requirements to improve CI duration.

# Impact-Driven CI Validation

## Purpose

The dependency-validation workflow uses the evaluated MSBuild dependency graph to select the smallest complete test-suite scope affected by a pull request. Selective execution is permitted only after a dedicated impact-planning job has successfully produced and published a validated plan.

The planner is an execution prerequisite, not a reporting step. No package test suite or Native AOT matrix job may start before it succeeds.

## Workflow phases

1. **Impact planning**
   - Check out the repository with complete Git history.
   - Install the pinned .NET SDK.
   - Validate test-suite ownership and run the impact-tooling unit tests.
   - Restore the solution and in-repository projects outside the solution that participate in graph ownership.
   - Evaluate and validate the MSBuild dependency graph, including project references, analyzer edges, source/import ownership and direct/transitive NuGet package dependencies.
   - Resolve the pull-request diff against the evaluated graph, map affected test projects to the suite manifest, and publish the immutable `impact-plan` artifact and job outputs.
   - This phase may restore dependencies to obtain MSBuild assets; it must not build package outputs or execute package test suites.

2. **Global quality gates**
   - Build and pack the solution.
   - Validate package contents and package consumers.
   - Run mandatory architecture validation.
   - Run NuGet security auditing and enforce the vulnerability gate.
   - These repository-wide gates remain mandatory regardless of the selective test plan.

3. **Impact-selected validation**
   - Database, messaging, core, integration and HTTP suite jobs consume only the planner's outputs.
   - The Native AOT matrix runs only when the quality suite is selected, or when full validation is required.
   - Each downstream execution job explicitly requires a successful planner result. A failed, cancelled or missing planner result blocks execution; it never falls back to running all suites without a plan.

4. **Evidence aggregation**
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
2. Every package test job and the Native AOT matrix has a successful planner dependency.
3. No downstream job infers a full run from missing outputs. Missing outputs or planner failure block execution.
4. Build, package, security-audit and architecture gates remain mandatory.
5. Mainline pushes and manual full runs execute every configured suite.
6. Selected suite evidence must be complete and passing; missing, skipped, cancelled or failed evidence cannot satisfy selected coverage.
7. Full fallback is mandatory whenever the resolver cannot prove a safe selective scope.
8. The workflow report records both intended selection and observed execution state.

## Change and review requirements

Changes to the project graph extractor, resolver, suite manifest, workflow dependencies, job conditions or report schema are CI-governance changes. They require:
- unit tests for graph/resolver/report behavior;
- workflow-topology regression tests proving the planner gates all execution jobs;
- a full-validation run on the PR that changes the orchestration contract;
- a subsequent narrow source-only or package-only PR to observe a real selective run.

Do not weaken security auditing, architecture gates, suite ownership validation or evidence requirements to improve CI duration.

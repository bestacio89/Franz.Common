from __future__ import annotations

import re
import unittest
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
WORKFLOW = ROOT / ".github" / "workflows" / "dependency-validation.yml"


class WorkflowTopologyTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        cls.content = WORKFLOW.read_text(encoding="utf-8")

    def jobs_section(self) -> str:
        match = re.search(
            r"(?ms)^jobs:\s*\n(.*?)(?=^[^\s#][^:\n]*:|\Z)",
            self.content,
        )
        self.assertIsNotNone(match, "Workflow 'jobs' section is missing.")
        return match.group(1)

    def job(self, name: str) -> str:
        jobs = self.jobs_section()
        match = re.search(
            rf"(?ms)^  {re.escape(name)}:\n(.*?)(?=^  [a-z0-9-]+:\n|\Z)",
            jobs,
        )
        self.assertIsNotNone(match, f"Workflow job '{name}' is missing.")
        return match.group(1)

    def test_impact_planner_is_the_first_job_and_does_not_execute_tests(self) -> None:
        jobs = re.findall(r"(?m)^  ([a-z0-9-]+):$", self.jobs_section())
        self.assertTrue(jobs)
        self.assertEqual("impact-plan", jobs[0])

        planner = self.job("impact-plan")
        self.assertIn("project_graph.py", planner)
        self.assertIn("impact_resolver.py", planner)
        self.assertIn("name: impact-plan", planner)
        self.assertNotIn("dotnet test", planner)
        self.assertNotIn("run-test-suite.py database", planner)
        self.assertNotIn("run-test-suite.py messaging", planner)
        self.assertNotIn("run-test-suite.py core", planner)
        self.assertNotIn("run-test-suite.py integration", planner)
        self.assertNotIn("run-test-suite.py http", planner)

    def test_documentation_only_preflight_skips_all_validation_work(self) -> None:
        planner = self.job("impact-plan")
        self.assertIn("Detect documentation-only change", planner)
        self.assertIn("--documentation-preflight", planner)
        self.assertIn("documentation_only != 'true'", planner)
        self.assertIn("steps.docs.outputs.documentation_only == 'true'", planner)

        quality = self.job("quality-gates")
        self.assertIn("needs.impact-plan.outputs.execution_mode == 'full'", quality)
        self.assertIn("needs.impact-plan.outputs.run_quality == 'true'", quality)

        for job_name in (
            "native-aot",
            "database-tests",
            "messaging-tests",
            "core-tests",
            "integration-tests",
            "http-tests",
        ):
            with self.subTest(job=job_name):
                job = self.job(job_name)
                self.assertIn("needs.impact-plan.outputs.execution_mode == 'full'", job)

    def test_global_quality_gates_require_a_successful_plan(self) -> None:
        quality = self.job("quality-gates")
        self.assertRegex(quality, r"(?m)^    needs: impact-plan$")
        self.assertIn("dotnet build Franz.Common.slnx", quality)
        self.assertIn("dotnet pack Franz.Common.slnx", quality)
        self.assertIn("Enforce vulnerability gate", quality)
        self.assertIn("architecture-tests.trx", quality)

    def test_every_suite_job_requires_the_planner_and_uses_its_outputs(self) -> None:
        for job_name, suite_name in (
            ("database-tests", "database"),
            ("messaging-tests", "messaging"),
            ("core-tests", "core"),
            ("integration-tests", "integration"),
            ("http-tests", "http"),
        ):
            with self.subTest(job=job_name):
                job = self.job(job_name)
                self.assertRegex(job, r"(?m)^    needs: impact-plan$")
                self.assertNotIn("quality-gates", re.search(r"(?m)^    needs:.*$", job).group(0))
                self.assertIn("needs.impact-plan.result == 'success'", job)
                self.assertIn(
                    f"needs.impact-plan.outputs.run_{suite_name} == 'true'",
                    job,
                )

    def test_suite_jobs_fan_out_from_planner_without_waiting_for_global_quality_gates(self) -> None:
        quality = self.job("quality-gates")
        self.assertRegex(quality, r"(?m)^    needs: impact-plan$")

        for job_name in (
            "database-tests",
            "messaging-tests",
            "core-tests",
            "integration-tests",
            "http-tests",
        ):
            with self.subTest(job=job_name):
                job = self.job(job_name)
                needs = re.search(r"(?m)^    needs:.*$", job)
                self.assertIsNotNone(needs)
                self.assertEqual("    needs: impact-plan", needs.group(0))
                self.assertNotIn("quality-gates", needs.group(0))
                self.assertIn("needs.impact-plan.result == 'success'", job)

    def test_native_aot_matrix_is_planner_gated_by_quality_suite_selection(self) -> None:
        native = self.job("native-aot")
        self.assertRegex(native, r"(?m)^    needs: impact-plan$")
        self.assertIn("needs.impact-plan.result == 'success'", native)
        self.assertIn("needs.impact-plan.outputs.run_quality == 'true'", native)
        self.assertIn("Franz.Common.AotSmokeTest.csproj", native)

    def test_evidence_aggregator_waits_for_all_execution_jobs(self) -> None:
        report = self.job("impact-report")
        for dependency in (
            "impact-plan",
            "quality-gates",
            "native-aot",
            "database-tests",
            "messaging-tests",
            "core-tests",
            "integration-tests",
            "http-tests",
        ):
            self.assertIn(dependency, report)
        self.assertIn("if: always()", report)
        self.assertIn("--plan artifacts/impact-input/impact-plan/impact-plan.json", report)
        planner = self.job("impact-plan")
        upload_step = "      - name: Upload immutable impact plan"
        self.assertIn(upload_step, planner, "Impact-plan artifact upload step is missing.")
        upload_start = planner.index(upload_step)
        next_step = planner.find("      - name:", upload_start + len(upload_step))
        upload = planner[upload_start:next_step if next_step >= 0 else None]
        self.assertIn("path: artifacts/impact-graph/*.json", upload)
        self.assertIn("if-no-files-found: error", upload)
        self.assertNotIn("planner-restore.log", upload)
        self.assertIn("tee planner-restore.log", planner)
        self.assertIn("path: artifacts/impact-input/impact-plan", report)
        self.assertIn("Record planner failure as missing validation evidence", report)

    def test_non_pull_request_triggers_force_full_validation(self) -> None:
        self.assertIn("if [[ \"$GITHUB_EVENT_NAME\" == \"pull_request\" ]]; then", self.content)
        self.assertIn("--full-validation", self.content)


    def test_planner_runs_suite_ownership_and_impact_governance_tests(self) -> None:
        planner = self.job("impact-plan")
        self.assertIn("Validate test-suite ownership", planner)
        self.assertIn("Test impact-planning tooling", planner)
        self.assertIn(
            "python3 -m unittest discover -s scripts/tests -p 'test_*.py'",
            planner,
        )


if __name__ == "__main__":
    unittest.main()

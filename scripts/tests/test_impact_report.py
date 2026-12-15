from __future__ import annotations

import json
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import impact_report


class ImpactReportTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name) / "input"
        self.root.mkdir()
        self.plan = {
            "executionMode": "shadow",
            "mode": "selective-candidate",
            "selectedSuites": ["core", "quality"],
        }
        self.manifest = {
            "suites": {
                name: {}
                for name in ["core", "database", "integration", "messaging", "quality"]
            }
        }
        self.jobs = {
            "quality": "success",
            "native-aot": "success",
            "core": "success",
            "database": "success",
            "integration": "success",
            "messaging": "success",
        }
        for name in ["core", "database", "integration", "messaging"]:
            folder = self.root / name
            folder.mkdir()
            (folder / "summary.json").write_text(
                json.dumps({"status": "passed"}), encoding="utf-8"
            )
        quality = self.root / "quality"
        quality.mkdir()
        (quality / "quality-validation.json").write_text(
            json.dumps({"status": "Passed"}), encoding="utf-8"
        )

    def tearDown(self):
        self.temp.cleanup()

    def test_documentation_only_no_op_requires_no_validation_evidence(self):
        plan = {
            "executionMode": "none",
            "mode": "no-op",
            "selectedSuites": [],
        }
        report = impact_report.aggregate(plan, self.manifest, self.root, self.jobs)
        self.assertEqual("none", report["executionMode"])
        self.assertEqual([], report["selectedSuites"])
        self.assertEqual("Not required", report["comparison"]["selectedSuiteCoverage"])
        self.assertEqual("Not required", report["comparison"]["fullMatrixCoverage"])
        self.assertEqual({}, report["suiteResults"])
        rendered = impact_report.markdown(report)
        self.assertIn("Documentation-only change detected", rendered)
        self.assertIn("No build, package, test, or Native AOT jobs were scheduled", rendered)

    def test_selected_and_unselected_full_run_results(self):
        report = impact_report.aggregate(self.plan, self.manifest, self.root, self.jobs)
        self.assertEqual("Passed", report["comparison"]["selectedSuiteCoverage"])
        self.assertEqual("Passed", report["comparison"]["fullMatrixCoverage"])
        self.assertEqual("Passed", report["suiteResults"]["quality"]["status"])
        self.assertIn("database", report["comparison"]["unselectedSuiteResults"])

    def test_missing_summary_is_not_evaluated(self):
        (self.root / "core" / "summary.json").unlink()
        report = impact_report.aggregate(self.plan, self.manifest, self.root, self.jobs)
        self.assertEqual("Not evaluated", report["suiteResults"]["core"]["status"])

    def test_failed_job_overrides_passing_summary(self):
        self.jobs["core"] = "failure"
        report = impact_report.aggregate(self.plan, self.manifest, self.root, self.jobs)
        self.assertEqual("Failed", report["suiteResults"]["core"]["status"])

    def test_cancelled_and_skipped_states(self):
        self.jobs["database"] = "cancelled"
        self.jobs["messaging"] = "skipped"
        report = impact_report.aggregate(self.plan, self.manifest, self.root, self.jobs)
        self.assertEqual("Cancelled", report["suiteResults"]["database"]["status"])
        self.assertEqual("Skipped", report["suiteResults"]["messaging"]["status"])

    def test_quality_requires_native_aot(self):
        self.jobs["native-aot"] = "failure"
        report = impact_report.aggregate(self.plan, self.manifest, self.root, self.jobs)
        self.assertEqual("Failed", report["suiteResults"]["quality"]["status"])

    def test_unknown_selected_suite_rejected(self):
        self.plan["selectedSuites"] = ["unknown"]
        with self.assertRaises(ValueError):
            impact_report.aggregate(self.plan, self.manifest, self.root, self.jobs)

    def test_selective_execution_accepts_intentional_unselected_skips(self):
        self.plan["executionMode"] = "selective"
        self.jobs["database"] = "skipped"
        self.jobs["integration"] = "skipped"
        self.jobs["messaging"] = "skipped"
        report = impact_report.aggregate(self.plan, self.manifest, self.root, self.jobs)
        self.assertEqual("Passed", report["comparison"]["selectedSuiteCoverage"])
        self.assertEqual("Not evaluated", report["comparison"]["fullMatrixCoverage"])
        self.assertEqual("Skipped", report["suiteResults"]["database"]["status"])
        self.assertIn("Intentionally not executed", report["suiteResults"]["database"]["detail"])

    def test_selected_suite_skip_does_not_count_as_passing_evidence(self):
        self.plan["executionMode"] = "selective"
        self.jobs["core"] = "skipped"
        report = impact_report.aggregate(self.plan, self.manifest, self.root, self.jobs)
        self.assertEqual("Failed", report["comparison"]["selectedSuiteCoverage"])

    def test_unselected_failure_remains_visible_during_selective_execution(self):
        self.plan["executionMode"] = "selective"
        self.jobs["database"] = "failure"
        report = impact_report.aggregate(self.plan, self.manifest, self.root, self.jobs)
        self.assertEqual("Failed", report["comparison"]["fullMatrixCoverage"])
        self.assertEqual("Failed", report["suiteResults"]["database"]["status"])

    def test_latest_attempt_supersedes_stale_failed_attempt(self):
        self.plan["executionMode"] = "full"
        self.plan["selectedSuites"] = ["core", "quality"]
        first = self.root / "core-test-reports-attempt-1"
        second = self.root / "core-test-reports-attempt-2"
        first.mkdir()
        second.mkdir()
        (first / "summary.json").write_text(
            json.dumps({"status": "failed"}), encoding="utf-8"
        )
        (second / "summary.json").write_text(
            json.dumps({"status": "passed"}), encoding="utf-8"
        )
        report = impact_report.aggregate(self.plan, self.manifest, self.root, self.jobs)
        self.assertEqual("Passed", report["suiteResults"]["core"]["status"])
        self.assertIn("attempt 2", report["suiteResults"]["core"]["detail"])

    def test_latest_failed_attempt_is_not_hidden_by_older_success(self):
        first = self.root / "core-test-reports-attempt-1"
        second = self.root / "core-test-reports-attempt-2"
        first.mkdir()
        second.mkdir()
        (first / "summary.json").write_text(
            json.dumps({"status": "passed"}), encoding="utf-8"
        )
        (second / "summary.json").write_text(
            json.dumps({"status": "failed"}), encoding="utf-8"
        )
        report = impact_report.aggregate(self.plan, self.manifest, self.root, self.jobs)
        self.assertEqual("Failed", report["suiteResults"]["core"]["status"])

    def test_malformed_attempt_artifact_is_rejected(self):
        (self.root / "core-test-reports-attempt-three").mkdir()
        with self.assertRaises(ValueError):
            impact_report.latest_attempt_artifact(self.root, "core")

    def test_markdown_uses_actual_line_breaks(self):
        report = impact_report.aggregate(self.plan, self.manifest, self.root, self.jobs)
        rendered = impact_report.markdown(report)
        self.assertIn("\n| Suite |", rendered)
        self.assertNotIn("\\n| Suite |", rendered)


if __name__ == "__main__":
    unittest.main()

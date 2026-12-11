from __future__ import annotations
import json,sys,tempfile,unittest
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
import impact_report

class ImpactReportTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory(); self.root=Path(self.temp.name)/"input"; self.root.mkdir()
        self.plan={"executionMode":"shadow","mode":"selective-candidate","selectedSuites":["core","quality"]}
        self.manifest={"suites":{n:{} for n in ["core","database","integration","messaging","quality"]}}
        self.jobs={"quality":"failure","native-aot":"success","core":"success","database":"success","integration":"success","messaging":"success"}
        for n in ["core","database","integration","messaging"]:
            p=self.root/n/"artifacts"/"test-results"/n; p.mkdir(parents=True)
            (p/"summary.json").write_text(json.dumps({"status":"passed"}),encoding="utf-8")
        p=self.root/"quality"/"artifacts"/"impact-graph"; p.mkdir(parents=True)
        (p/"quality-validation.json").write_text(json.dumps({"status":"Passed"}),encoding="utf-8")
    def tearDown(self): self.temp.cleanup()
    def test_selected_and_unselected_full_run_results(self):
        r=impact_report.aggregate(self.plan,self.manifest,self.root,self.jobs)
        self.assertEqual("Passed",r["comparison"]["selectedSuiteCoverage"])
        self.assertEqual("Passed",r["comparison"]["fullMatrixCoverage"])
        self.assertEqual("Passed",r["suiteResults"]["quality"]["status"])
        self.assertIn("database",r["comparison"]["unselectedButExecutedSuites"])
    def test_missing_summary_is_not_evaluated(self):
        (self.root/"core"/"artifacts"/"test-results"/"core"/"summary.json").unlink()
        r=impact_report.aggregate(self.plan,self.manifest,self.root,self.jobs)
        self.assertEqual("Not evaluated",r["suiteResults"]["core"]["status"])
    def test_failed_job_overrides_passing_summary(self):
        self.jobs["core"]="failure"; r=impact_report.aggregate(self.plan,self.manifest,self.root,self.jobs)
        self.assertEqual("Failed",r["suiteResults"]["core"]["status"])
    def test_cancelled_and_skipped_states(self):
        self.jobs["database"]="cancelled"; self.jobs["messaging"]="skipped"
        r=impact_report.aggregate(self.plan,self.manifest,self.root,self.jobs)
        self.assertEqual("Cancelled",r["suiteResults"]["database"]["status"])
        self.assertEqual("Skipped",r["suiteResults"]["messaging"]["status"])
    def test_quality_requires_native_aot(self):
        self.jobs["native-aot"]="failure"; r=impact_report.aggregate(self.plan,self.manifest,self.root,self.jobs)
        self.assertEqual("Failed",r["suiteResults"]["quality"]["status"])
    def test_unknown_selected_suite_rejected(self):
        self.plan["selectedSuites"]=["unknown"]
        with self.assertRaises(ValueError): impact_report.aggregate(self.plan,self.manifest,self.root,self.jobs)

    def test_selective_execution_accepts_intentional_unselected_skips(self):
        self.plan["executionMode"] = "selective"
        self.jobs["database"] = "skipped"
        self.jobs["integration"] = "skipped"
        self.jobs["messaging"] = "skipped"

        report = impact_report.aggregate(self.plan, self.manifest, self.root, self.jobs)

        self.assertEqual("Passed", report["comparison"]["selectedSuiteCoverage"])
        self.assertEqual("Not evaluated", report["comparison"]["fullMatrixCoverage"])
        self.assertEqual(
            "Skipped",
            report["suiteResults"]["database"]["status"],
        )
        self.assertIn(
            "Intentionally not executed",
            report["suiteResults"]["database"]["detail"],
        )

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

    def test_markdown_uses_actual_line_breaks(self):
        report=impact_report.aggregate(self.plan,self.manifest,self.root,self.jobs)
        rendered=impact_report.markdown(report)
        self.assertIn("\n| Suite |",rendered)
        self.assertNotIn("\\n| Suite |",rendered)

if __name__=="__main__": unittest.main()

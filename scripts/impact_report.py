#!/usr/bin/env python3
"""Compare shadow impact selections with observed full-suite CI results."""
from __future__ import annotations
import argparse, json, os, sys
from pathlib import Path
from typing import Any

STATES={"Passed","Failed","Skipped","Cancelled","Not evaluated"}
ENV={"database":"DATABASE_JOB_RESULT","messaging":"MESSAGING_JOB_RESULT","core":"CORE_JOB_RESULT","integration":"INTEGRATION_JOB_RESULT","http":"HTTP_JOB_RESULT"}

def read_json(path:Path)->dict[str,Any]:
    with path.open(encoding="utf-8") as stream: value=json.load(stream)
    if not isinstance(value,dict): raise ValueError(f"Expected a JSON object in {path}.")
    return value

def find_one(root:Path,name:str)->Path|None:
    matches=sorted(root.rglob(name)) if root.exists() else []
    if len(matches)>1: raise ValueError(f"Expected at most one {name} under {root}; found {len(matches)}.")
    return matches[0] if matches else None

def job_state(value:str|None)->str:
    return {"success":"Passed","failure":"Failed","cancelled":"Cancelled","skipped":"Skipped"}.get((value or "").casefold(),"Not evaluated")

def suite_state(name:str,root:Path,job:str|None)->tuple[str,str]:
    workflow=job_state(job)
    if workflow in {"Failed","Cancelled","Skipped"}: return workflow,f"Workflow job concluded {job}."
    path=find_one(root/name,"summary.json")
    if path is None: return "Not evaluated","No suite summary artifact was produced."
    status=str(read_json(path).get("status","")).casefold()
    if status=="passed": return "Passed","Suite summary reports passed."
    if status=="failed": return "Failed","Suite summary reports failed."
    return "Not evaluated","Suite summary has no recognized terminal status."

def quality_state(root:Path,quality_job:str|None,native_job:str|None)->tuple[str,str]:
    native=job_state(native_job); quality=job_state(quality_job)
    if native in {"Failed","Cancelled","Skipped"}: return native,f"Native AOT matrix concluded {native_job}."
    if quality in {"Cancelled","Skipped"}: return quality,f"Quality workflow concluded {quality_job}."
    marker=find_one(root/"quality","quality-validation.json")
    if marker is None:
        return ("Failed","Quality validation marker missing after failed job.") if quality=="Failed" else ("Not evaluated","Quality validation marker is missing.")
    if str(read_json(marker).get("status","")).casefold()!="passed": return "Failed","Quality validation marker does not report Passed."
    if native!="Passed": return "Not evaluated",f"Native AOT matrix state is {native}."
    return "Passed","Framework/messaging AOT, architecture tests, and Native AOT matrix passed."

def aggregate(plan:dict[str,Any],manifest:dict[str,Any],root:Path,jobs:dict[str,str|None])->dict[str,Any]:
    suites=manifest.get("suites"); selected=plan.get("selectedSuites")
    if not isinstance(suites,dict) or not isinstance(selected,list) or not selected: raise ValueError("Impact plan or suite manifest is malformed or selects no suites.")
    if any(not isinstance(s,str) or s not in suites for s in selected): raise ValueError("Impact plan selects a suite absent from the manifest.")
    states={}
    for name in sorted(suites):
        state,detail=quality_state(root,jobs.get("quality"),jobs.get("native-aot")) if name=="quality" else suite_state(name,root,jobs.get(name))
        if state not in STATES: raise ValueError(f"Invalid state for {name}: {state}")
        states[name]={"status":state,"detail":detail}
    selected_set=set(selected)
    selected_results={n:states[n] for n in sorted(selected_set)}
    unselected={n:states[n] for n in sorted(set(states)-selected_set)}
    def coverage(items:dict[str,dict[str,str]])->str:
        if all(x["status"]=="Passed" for x in items.values()): return "Passed"
        if any(x["status"]=="Not evaluated" for x in items.values()): return "Not evaluated"
        return "Failed"
    return {"schemaVersion":1,"executionMode":plan.get("executionMode","unknown"),"resolverMode":plan.get("mode","unknown"),
      "selectedSuites":sorted(selected_set),"suiteResults":states,"comparison":{
      "selectedSuiteResults":selected_results,"unselectedButExecutedSuites":unselected,
      "selectedSuiteCoverage":coverage(selected_results),"fullMatrixCoverage":coverage(states)},
      "resultStates":sorted(STATES),"workflowJobs":jobs}

def markdown(report:dict[str,Any])->str:
    lines=["# Impact plan vs. observed full-run results","",f"Resolver mode: {report['resolverMode']}  ",f"Execution mode: {report['executionMode']}  ",
      f"Selected-suite coverage: {report['comparison']['selectedSuiteCoverage']}  ",f"Full-matrix coverage: {report['comparison']['fullMatrixCoverage']}","","| Suite | Selected | Observed | Evidence |","|---|---:|---|---|"]
    selected=set(report["selectedSuites"])
    for name,item in report["suiteResults"].items(): lines.append(f"| {name} | {'yes' if name in selected else 'no'} | {item['status']} | {item['detail']} |")
    lines.extend(["","The resolver ran in shadow mode. All configured suites were still executed; unselected suites are retained as full-run observations.","","A missing report is Not evaluated, never Passed."])
    return "\n".join(lines)+"\n"

def main()->int:
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--input-root",type=Path,required=True); parser.add_argument("--output",type=Path,required=True)
    parser.add_argument("--summary-file",type=Path); parser.add_argument("--plan",type=Path); parser.add_argument("--manifest",type=Path)
    args=parser.parse_args(); repo=Path(__file__).resolve().parents[1]
    plan_path=args.plan or args.input_root/"quality"/"artifacts"/"impact-graph"/"impact-plan.json"
    manifest_path=args.manifest or repo/"scripts"/"test-suites.json"
    jobs={"quality":os.environ.get("QUALITY_JOB_RESULT"),"native-aot":os.environ.get("NATIVE_AOT_JOB_RESULT"),
      **{name:os.environ.get(var) for name,var in ENV.items()}}
    try:
        report=aggregate(read_json(plan_path),read_json(manifest_path),args.input_root,jobs)
        args.output.parent.mkdir(parents=True,exist_ok=True)
        args.output.write_text(json.dumps(report,indent=2,sort_keys=True)+"\n",encoding="utf-8")
        rendered=markdown(report)
        if args.summary_file:
            args.summary_file.parent.mkdir(parents=True,exist_ok=True)
            with args.summary_file.open("a",encoding="utf-8") as stream: stream.write(rendered)
        print(rendered,end="")
    except (OSError,json.JSONDecodeError,ValueError) as error:
        print(f"::error::Impact result aggregation failed: {error}",file=sys.stderr); return 2
    if report["comparison"]["selectedSuiteCoverage"]!="Passed" or report["comparison"]["fullMatrixCoverage"]!="Passed":
        print("::error::Selected suites or the full validation matrix did not produce complete passing evidence."); return 1
    return 0

if __name__=="__main__": raise SystemExit(main())

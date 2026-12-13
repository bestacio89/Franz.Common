# Contribution Guidelines – Franz.Common

This document explains how contributors (internal or external) should extend Franz.Common modules.

---

## 1. Principles

- Correctness over convenience  
- Predictability over cleverness  
- Simplicity over abstraction  
- Consistency across all modules  
- Backward-compatible changes preferred  

---

## 2. Adding New Modules

When creating a new module (e.g., `Franz.Common.Grpc`):

- follow naming conventions  
- place abstractions in `.Abstractions` folder  
- place provider-specific implementation in `.Providers.*` folders  
- ensure module has tests covering core behavior  
- document integration in `/docs`  

---

## 3. Extending Existing Modules

- Do not break existing behavior  
- If adding optional behaviors, disable by default  
- Follow mediator pipeline patterns  
- Document new extension methods  

---

## 4. Code Style

- C# 12+ features allowed  
- Avoid static state  
- Avoid highly nested structures  
- Prefer composition over inheritance  
- Async everywhere  

---

## 5. Testing

- All features must include:
  - unit tests  
  - integration tests if touching messaging/HTTP  
- No testing of private methods (test behaviors)  

---

## 6. Documentation

Every PR must include:

- updated changelog  
- updated docs if introducing new concepts  

---

## 7. CI Validation

The dependency-validation workflow is impact-driven. The impact planner is the mandatory first job and the sole prerequisite for selected suite and Native AOT execution. Global build, package, security and architecture gates fan out in parallel after planning; they remain mandatory but do not serialize the selected test suites. Contributors should review the execution diagram, selected suites and fallback reasons in the workflow summary. The orchestration rationale and fail-closed rules are documented in [Impact-Driven CI Validation](impact-driven-ci.md).

Every change to CI graph extraction, impact resolution, suite ownership, workflow dependencies or evidence aggregation must include corresponding regression tests and an updated governance document when the execution contract changes.

---

## 8. Versioning

Follow the defined versioning policy:

- major = breaking  
- minor = features  
- patch = fixes  

---

## 9. Approval

- At least 1 senior reviewer  
- Reviewers validate:
  - architecture alignment  
  - backward compatibility  
  - code clarity  
  - performance considerations  

---

## 10. Summary

Contributions must strengthen the long-term maintainability and reliability of the Franz.Common ecosystem, not just deliver isolated features.

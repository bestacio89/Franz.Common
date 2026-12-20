# Versioning Policy — Franz.Common

Franz.Common uses semantic versioning (SemVer) for its published NuGet packages. This policy separates **framework package versions**, **.NET target/SDK versions**, and **third-party dependency versions**; they are different concerns and must not be conflated.

## Version sources

| Concern | Authoritative source | Rule |
|---|---|---|
| NuGet package version | `common.targets` | All packages importing this file inherit the same release version unless an explicit project-level exception is documented. |
| .NET target framework | `common.targets` and project-specific target settings | Supported library projects target `.NET 10` (`net10.0`). Any multi-target or legacy exception must be intentional and documented. |
| .NET SDK | `global.json` | CI and local builds use the pinned SDK feature band. Azure DevOps must install the same SDK version. |
| Third-party NuGet dependency versions | Root `Directory.Packages.props` | Central Package Management owns each third-party package version. Project files declare consumption through `PackageReference` without inline versions. Compatibility exceptions must be reviewed and represented in the central catalog, not by project-level overrides. |

## Dependency management

The repository's Central Package Management rules are documented in
[`central-package-management.md`](central-package-management.md).

- `common.targets` continues to own the Franz.Common product release version and shared build metadata.
- `Directory.Packages.props` owns third-party package versions.
- Project files retain only the package dependencies they actually consume.
- Do not add inline `Version` attributes or project-level `VersionOverride` values.
- Review resolved transitive dependencies and NuGet security advisories; a direct package pin is not proof that the resolved graph is safe.

## Release version

The next coordinated release target is **3.1.0**. The shared `common.targets` file now sets package version **3.1.0**, file version **3.1.0.0**, and retains assembly version **3.0.0.0** to preserve the established binary identity. Do not update individual package project files. Assembly version and file version must be selected deliberately during that checkpoint; do not infer them from the package version or change assembly identity without compatibility review.

`PackageValidationBaselineVersion` remains **3.0.0**, the latest published stable release at the time of this preparation. Compatibility validation must compare against the latest actually published package. Do not move the baseline beyond the latest published version merely to make validation pass; intentional public API changes must be reviewed and classified according to SemVer. This preparation PR changes central package/file version metadata but does not change publication state.

## Semantic versioning

- **MAJOR** — public API or behavior changes that are incompatible with consumers.
- **MINOR** — backward-compatible public capabilities or modules.
- **PATCH** — compatible fixes, dependency maintenance, and security updates that do not intentionally change the public API.

## Release gates

Before publishing packages:

1. Restore with NuGet auditing enabled and review every advisory.
2. Build Release and run the complete solution test suite.
3. Validate every produced package's identity and version metadata.
4. Verify that optional infrastructure providers remain compatible with the selected EF Core version.
5. Publish only from the approved release branch and only after the validation pipeline passes.

Do not suppress provider compatibility warnings or security advisories to make a build appear clean.

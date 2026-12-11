# Central Package Management

## Ownership

The repository uses NuGet Central Package Management (CPM) through the root
`Directory.Packages.props`.

- `Directory.Packages.props` is the authoritative source for third-party NuGet
  package versions.
- Individual project files retain `PackageReference` declarations to describe
  which packages they consume. They must not declare package versions.
- `common.targets` continues to own the Franz.Common product/package version
  and shared build metadata. It is not a third-party dependency catalog.

## Adding or updating a dependency

1. Add or update the package's single `PackageVersion` entry in
   `Directory.Packages.props`.
2. Add or retain a `PackageReference` in each project that actually consumes
   the package. Do not add a package reference to projects that do not need it.
3. Preserve project-specific package metadata such as `PrivateAssets`,
   `IncludeAssets`, `ExcludeAssets`, aliases and MSBuild conditions.
4. Restore the complete solution and run the validation gates required by the
   changed dependency's impact.
5. Review the resolved direct and transitive package graph, including security
   advisories, before merging.

## Version exceptions and migration convergence

A version belongs in the central catalog even when only one project consumes
the package. Project-level `VersionOverride` values are disabled. If a
dependency genuinely requires a distinct version, model it as a distinct
package identity or resolve the compatibility issue; do not silently bypass
the central catalog.

The migration aligns the following package versions:

- `Microsoft.Extensions.Configuration.Abstractions` and
  `Microsoft.Extensions.DependencyInjection.Abstractions` converge from
  10.0.3 to 10.0.14, matching the repository's existing Microsoft Extensions
  baseline.
- `Testcontainers.Redis` converges on 4.16.0, matching the existing benchmark
  consumer and replacing the older 4.13.0 pin in the caching test project.

Other package versions are retained from the existing project declarations.

## Validation policy

- A package version change is a shared dependency input and must be resolved
  to every consuming project before selecting CI validation.
- A failed or incomplete dependency evaluation must fall back to full
  validation.
- NuGet security auditing remains enabled. CPM is not a mechanism for
  suppressing or weakening vulnerability gates.
- Test and benchmark dependencies are centrally versioned just like runtime
  dependencies; centralization does not make them runtime dependencies.

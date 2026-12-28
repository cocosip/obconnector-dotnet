# CI/CD and package releases

The [workflow](../.github/workflows/ci-cd.yml) follows the shared connector conventions used by
`kbconnector-dotnet` and `opengauss-connector-dotnet`. The version comes only from
`Directory.Build.props`; use a standard `major.minor.patch` version with an optional prerelease suffix
such as `0.6.0-preview.1`. The repository's `global.json` only selects the Microsoft.Testing.Platform
test runner and does not pin an SDK; CI uses the .NET 10 SDK line (tests target `net10.0`) and
installs the .NET 8 and 9 runtimes on Windows for the package consumers.

| Trigger | Validation | Publication |
| --- | --- | --- |
| Push to `master` | Full Windows/Linux matrix; Windows also packs and verifies the packages | None |
| Pull request targeting `master` | Full Windows/Linux matrix, tests only | None |
| Manual workflow dispatch | Full Windows/Linux matrix, tests only (even when dispatched on a tag) | None |
| Push `v<Version>` or `<Version>` tag | Validate tag/version/HEAD and a clean tree, generate notes, then the full matrix | NuGet core and DI packages, then GitHub Release (marked prerelease for a prerelease version) |

Other branches and non-version tags do not trigger the workflow. Concurrent pull-request runs replace
older runs for the same pull request; `master` and tag runs are never cancelled.

## What each job does

`build-and-test` runs on `windows-latest` and `ubuntu-latest`:

1. Resolve the version with `eng/Resolve-Version.ps1` and, on a version tag push, validate the tag and
   generate `artifacts/packages/RELEASE_NOTES.md` with `eng/New-ReleaseNotes.ps1`.
2. Run the release-tooling self-test `eng/Test-ReleaseNotes.ps1`.
3. Set up the .NET 10 SDK (plus .NET 8/9 runtimes on Windows), cache and restore.
4. Build the solution in Release. On `master` pushes and version tags the Windows leg builds every
   package asset; other legs build the `net10.0` targets used by the tests.
5. Run the dependency-injection tests; TRX results go to `artifacts/test-results`.
6. Only on a `master` push or a version tag push, and only on Windows: pack both packages into
   `artifacts/packages` from the existing build output (`--no-build --no-restore`), then run
   `eng/Verify-Packages.ps1` to inspect every asset and dependency range and to build and run throwaway
   package consumers. `eng/Assert-PackageVersions.ps1` checks the packages against the configuration,
   and the checker plus `release.json` are staged into `artifacts/packages`. The `nuget-packages`
   artifact keeps the packages, notes, checker and configuration for 30 days.

Two repository-specific job families run in parallel with `build-and-test` and are required by
`publish`:

- `unit-tests`: four shards (`text`, `retry`, `endpoint`, `rest`) on both operating systems, so a new
  test class always lands in `rest`. `text` selects `TextCommandTests`, `retry` selects
  `ConnectRetryTests`, `endpoint` selects `EndpointHealthTests`, and `rest` is the complement
  (`!TextCommandTests & !ConnectRetryTests & !EndpointHealthTests`) rather than a reset job.
  Each matrix entry is a separate runner, so a push runs 14 jobs: 2 `build-and-test`, 8
  `unit-tests` (4 shards × 2 OS) and 4 `consumer-acceptance`;
- `consumer-acceptance`: four Windows shards, one per representative product asset
  (`netstandard2.0`, `netstandard2.1`, `net10.0`, `shared`).

Both upload TRX results to `artifacts/test-results`. Suites that need a live database
(`IntegrationTests`, `Acceptance`, `SecurityTests`) are not part of CI; see the guides under `tests/`.
CI/CD never connects to a real database or real TLS endpoint; run those opt-in tests only in the
designated local or test environment.

## Publishing

`publish` runs only for a `push` of a version tag, after every test job succeeds. It never checks out,
restores, builds or packs source. It downloads `nuget-packages`, runs the artifact's own
`Assert-PackageVersions.ps1` against the tag, version, repository, license, README, icon and five
assemblies, then:

1. Exchanges the GitHub OIDC token for a NuGet temporary key (`NuGet/login@v1`; no long-lived secret).
2. Pushes both `*.nupkg` files to nuget.org with `--skip-duplicate`; pushing a `.nupkg` also publishes a
   sibling `.snupkg` symbol package if one exists.
3. Creates the GitHub Release from the tag with `RELEASE_NOTES.md` as its notes and the packages as
   assets. Prerelease versions are marked as prereleases.

Only the tag-push `publish` job has `contents: write` and `id-token: write`; every other job is
read-only. Configure a nuget.org trusted publishing policy for GitHub owner `cocosip`, repository
`obconnector-dotnet`, workflow file `ci-cd.yml` and no GitHub Environment. The publisher profile
defaults to `virtual`; override the repository variable `NUGET_USER` if that profile name differs.

## Release notes and shared scripts

`eng/release.json` is the per-repository configuration: product name, repository URL, package list,
license, icon, required package documents and footer lines. `eng/New-ReleaseNotes.ps1` validates the tag
against `Directory.Build.props`, requires the tag to point at HEAD and the tracked tree to be clean,
compares against the previous **final** release (checkpoints and prerelease tags are skipped), excludes
merge commits and writes the install commands, an optional `docs/release-notes/<version>.md`, the commit
list and the footer lines. `eng/Resolve-Version.ps1`, `eng/New-ReleaseNotes.ps1`,
`eng/Test-ReleaseNotes.ps1` and `eng/Assert-PackageVersions.ps1` are the same in the sibling connector
repositories; only `release.json` differs.

## Preparing a release

1. Update `<Version>` in `Directory.Build.props` and, optionally, add `docs/release-notes/<version>.md`.
2. Run `./eng/Test-ReleaseNotes.ps1`, then a Release build, the tests and `./eng/Verify-Packages.ps1`.
3. Commit on `master` and wait for the `master` push workflow to pass; it packs and verifies the packages
   before any tag exists.
4. Create and push an annotated or lightweight tag equal to the version, optionally prefixed with a
   lowercase `v`, at that commit. Publishing the tag runs the workflow; a version with a prerelease
   suffix produces a GitHub prerelease.

## Local checks and limits

```powershell
./eng/Test-ReleaseNotes.ps1
dotnet restore OceanBaseConnector.slnx
dotnet build OceanBaseConnector.slnx -c Release --no-restore
dotnet pack src/OceanBaseConnector/OceanBaseConnector.csproj -c Release --no-build --no-restore -o artifacts/packages
dotnet pack src/OceanBaseConnector.DependencyInjection/OceanBaseConnector.DependencyInjection.csproj -c Release --no-build --no-restore -o artifacts/packages
./eng/Verify-Packages.ps1 -PackageDirectory artifacts/packages
./eng/Assert-PackageVersions.ps1 -PackageDirectory artifacts/packages -Version 0.5.0
```

These checks and the hosted workflow automate engineering verification and publication mechanics; they
do not replace the live-database acceptance recorded in [compatibility](compatibility.md) and the
[progress tracker](obconnector-dotnet-progress.md).

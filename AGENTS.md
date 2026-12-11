# Agent notes for LoadDotNet

What is done, what comes next and what was decided: [PLAN.md](PLAN.md). Read it before starting work, and update it in
the commit that finishes an item.

## Compatibility

LoadDotNet is in alpha and has no users to protect yet. Break public APIs, attributes, report formats and behaviour
whenever that gives a better design: no compatibility overloads, shims or deprecation steps. This holds until the first
release without a prerelease label; then this section changes.

## Follow BenchmarkDotNet's own patterns

LoadDotNet extends BenchmarkDotNet, and using it should feel the same: do not reinvent what BenchmarkDotNet already
has. Every design you propose (an attribute, a setting, an extension point, an output) follows how BenchmarkDotNet does
the same kind of thing: values computed in code named by `nameof` (`[ParamsSource]`, `[ArgumentsSource]`),
configuration through `IConfigSource` attributes, jobs, filters, validators, diagnosers, columns and exporters. Do not
offer options that break this pattern; the owner overrides it when the load engine needs something else.

## Releasing

A release is a version tag whose number matches the package version, which `Directory.Build.props` builds from
`BenchmarkDotNetVersion`, `LoadDotNetRevision` (our own fixes: `0.15.8.1`) and `LoadDotNetPrerelease`
(`0.15.8-alpha.1`; empty for a release). The tag runs `.github/workflows/release.yml`: tests, pack, signing
through gh-release-signing, and a draft GitHub release (a prerelease when the version has a label). Publishing that
draft runs the same workflow again, which pushes the signed package and its symbols to nuget.org.
Never push a release tag or publish a draft without the owner's go.

Steps:

1. Set the version in `Directory.Build.props` and add `.github/release-notes/v<version>.md`; commit and push to
   `master`.
2. Wait for CI on that commit to pass. Its "Release scripts" step checks the package and runs the draft step in
   dry-run mode, so the release-only code is tested before the tag. CI does not run mutation testing on pushes; the
   release run does, before signing, so a surviving mutant stops the release before the owner is asked to approve.
3. Push the tag (`git tag -a v<version> -m "LoadDotNet <version>"`, then `git push origin v<version>`) and start the
   approval for the owner at once (below).
4. When the run has drafted the release, tell the owner; they publish it. Follow the publish run to its end.

### Starting the approval for the owner

<!-- Shared with every repository that signs through gh-release-signing; keep it identical to the
     copy in that repository's README ("Instructions for agents"). -->
As soon as you start a release run (push the tag or start the workflow), also start the approval
script for the owner; don't wait for the build, and don't ask them to run it. It follows the run
and prompts the owner when signing needs them. Open it in its own window, from this repository's
folder:

```powershell
Start-Process powershell.exe -WorkingDirectory (Get-Location) -ArgumentList '-NoExit', '-Command', 'gh release-signing approve -Tag vX.Y.Z'
```

- Pass `-RunId <id>` after a rerun, and `-Workflow <file>` when the calling workflow is not
  `release.yml`.
- If `gh extension list` does not show `release-signing`, run `Approve-ReleaseSigning.ps1` from a
  local clone of gh-release-signing instead (`-NoExit -ExecutionPolicy Bypass -File <path> …`),
  still with this repository's folder as the working directory.
- Never answer its prompts or type the code yourself. Tell the owner the window is open, then wait
  for the run to finish in the background and report its result.

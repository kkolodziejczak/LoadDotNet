# Agent notes for LoadDotNet

## Releasing

A release is a version tag (`v0.15.8`, or `v0.15.8.1` for our own fixes) whose number matches `Version` in
`Directory.Build.props`, with its notes in `.github/release-notes/<tag>.md`. The tag runs `.github/workflows/release.yml`:
tests, pack, signing through gh-release-signing, and a draft GitHub release. Publishing that draft pushes the
signed package to nuget.org. Never push a release tag or publish a draft without the owner's go.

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

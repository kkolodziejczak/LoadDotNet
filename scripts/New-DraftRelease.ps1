# Writes a .sha256 file next to the package and the symbols package in -Folder, then creates the draft GitHub release
# for -Tag with those files and the tag's release notes. A version with a label (0.15.8-alpha.1) becomes a GitHub
# prerelease. If a draft for the tag already exists (a rerun), its files are replaced and its notes updated; a
# published release is never touched.
#
# -DryRun runs everything except GitHub: it prints each gh call as one line, its exact arguments separated by tabs,
# instead of running it, and acts as if no draft exists yet. CI uses it to check the calls on every push.
param(
    [Parameter(Mandatory = $true)] [ValidatePattern('^v\d+\.\d+\.\d+(\.\d+)?(-[0-9A-Za-z.-]+)?$')] [string]$Tag,
    [Parameter(Mandatory = $true)] [string]$Version,
    [Parameter(Mandatory = $true)] [string]$Folder,
    [switch]$DryRun
)
$ErrorActionPreference = 'Stop'
if ($Tag -ne "v$Version") { throw "Tag $Tag does not match version $Version." }

# Calls gh with an array of arguments, so each element stays one argument (never splat a string: PowerShell would
# pass one argument per character).
function Invoke-GitHubCli([string[]]$Arguments) {
    if ($DryRun) {
        (@('gh') + $Arguments) -join "`t"
        $global:LASTEXITCODE = if ($Arguments[1] -eq 'view') { 1 } else { 0 }
        return
    }
    & gh @Arguments
}

foreach ($asset in Get-ChildItem -LiteralPath $Folder -File | Where-Object Extension -in '.nupkg', '.snupkg') {
    $hash = (Get-FileHash -LiteralPath $asset.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $($asset.Name)" | Set-Content -LiteralPath "$($asset.FullName).sha256" -NoNewline -Encoding ascii
}
$assets = @(Get-ChildItem -LiteralPath $Folder -File | Sort-Object Name | ForEach-Object FullName)
$notes = ".github/release-notes/$Tag.md"
if (-not (Test-Path -LiteralPath $notes -PathType Leaf)) { throw "Release notes are missing: $notes" }

$existing = Invoke-GitHubCli @('release', 'view', $Tag, '--json', 'isDraft')
if ($LASTEXITCODE -eq 0) {
    if (-not ($existing | ConvertFrom-Json).isDraft) { throw "Release $Tag is already published." }
    Invoke-GitHubCli (@('release', 'upload', $Tag) + $assets + @('--clobber'))
    if ($LASTEXITCODE -ne 0) { throw "gh release upload failed with exit code $LASTEXITCODE." }
    Invoke-GitHubCli @('release', 'edit', $Tag, '--notes-file', $notes)
}
else {
    $arguments = @('release', 'create', $Tag) + $assets + @('--draft', '--verify-tag', '--title', "LoadDotNet $Tag", '--notes-file', $notes)
    if ($Version.Contains('-')) { $arguments += '--prerelease' }
    Invoke-GitHubCli $arguments
}
if ($LASTEXITCODE -ne 0) { throw "Creating or updating draft release $Tag failed with exit code $LASTEXITCODE." }

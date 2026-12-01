# Runs New-DraftRelease.ps1 in dry-run mode for a release and a prerelease and checks the exact gh calls it would make.
# CI runs it on every push, so the release-only code is exercised before a tag ever needs it.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$failures = 0

function Test-Draft([string]$Version, [bool]$ExpectPrerelease) {
    $folder = Join-Path ([IO.Path]::GetTempPath()) "loaddotnet-draft-test-$([guid]::NewGuid().ToString('N'))"
    $notes = Join-Path $root ".github/release-notes/v$Version.md"
    $createdNotes = -not (Test-Path -LiteralPath $notes)
    New-Item -ItemType Directory -Path $folder | Out-Null
    try {
        'package' | Set-Content -LiteralPath (Join-Path $folder "LoadDotNet.$Version.nupkg")
        'symbols' | Set-Content -LiteralPath (Join-Path $folder "LoadDotNet.$Version.snupkg")
        if ($createdNotes) { 'notes' | Set-Content -LiteralPath $notes }
        Push-Location $root
        try { $calls = @(& (Join-Path $PSScriptRoot 'New-DraftRelease.ps1') -Tag "v$Version" -Version $Version -Folder $folder -DryRun) }
        finally { Pop-Location }
        $create = @($calls | Where-Object { $_ -like "gh`trelease`tcreate`t*" })
        Assert ($create.Count -eq 1) "$Version : one 'gh release create' call"
        $arguments = @($create[0] -split "`t")
        Assert (($arguments -ceq '--prerelease').Count -eq [int]$ExpectPrerelease) "$Version : --prerelease passed $([int]$ExpectPrerelease) time(s), as one argument"
        Assert (-not ($arguments | Where-Object { $_.Length -eq 1 })) "$Version : no one-character arguments"
        foreach ($name in "LoadDotNet.$Version.nupkg", "LoadDotNet.$Version.snupkg", "LoadDotNet.$Version.nupkg.sha256", "LoadDotNet.$Version.snupkg.sha256") {
            Assert (@($arguments | Where-Object { (Split-Path -Leaf $_) -eq $name }).Count -eq 1) "$Version : uploads $name"
        }
        $hashLine = Get-Content -LiteralPath (Join-Path $folder "LoadDotNet.$Version.nupkg.sha256") -Raw
        $expected = (Get-FileHash -LiteralPath (Join-Path $folder "LoadDotNet.$Version.nupkg") -Algorithm SHA256).Hash.ToLowerInvariant()
        Assert ($hashLine.Split(' ')[0] -eq $expected) "$Version : .sha256 holds the package hash in the form the publish job reads"
        Assert ('--draft' -in $arguments -and '--verify-tag' -in $arguments) "$Version : a draft for an existing tag"
    }
    finally {
        if ($createdNotes -and (Test-Path -LiteralPath $notes)) { Remove-Item -LiteralPath $notes }
        Remove-Item -LiteralPath $folder -Recurse -Force
    }
}

function Assert([bool]$Condition, [string]$What) {
    if ($Condition) { Write-Host "PASS  $What" } else { Write-Host "FAIL  $What"; $script:failures++ }
}

Test-Draft '0.15.8' $false
Test-Draft '0.15.8.1' $false
Test-Draft '0.15.8-alpha.2' $true
if ($failures -gt 0) { throw "$failures release script check(s) failed." }

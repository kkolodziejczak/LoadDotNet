# Checks the LoadDotNet package in a folder, before signing and again after it:
#
#   - the folder holds exactly LoadDotNet.<version>.nupkg and its symbols package;
#   - the package is LoadDotNet <version>, depends on exactly BenchmarkDotNet <the X.Y.Z it starts with>, and holds
#     both assemblies with their XML docs, the readme and the licence;
#   - with -ExpectedSignerThumbprint, both assemblies inside the package and the package itself are signed by that
#     certificate, with a timestamp.
param(
    [Parameter(Mandatory = $true)] [ValidatePattern('^\d+\.\d+\.\d+(\.\d+)?(-[0-9A-Za-z.-]+)?$')] [string]$Version,
    [Parameter(Mandatory = $true)] [string]$Folder,
    [string]$ExpectedSignerThumbprint = ''
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
# SignedCms ships with PowerShell 7 as System.Security.Cryptography.Pkcs, and with .NET Framework
# (Windows PowerShell 5.1) inside System.Security.
try { Add-Type -AssemblyName System.Security.Cryptography.Pkcs } catch { Add-Type -AssemblyName System.Security }

$packagePath = Join-Path $Folder "LoadDotNet.$Version.nupkg"
$benchmarkDotNetVersion = ([regex]::Match($Version, '^\d+\.\d+\.\d+')).Value

function Assert-Signed([string]$Path) {
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Thumbprint -ne $ExpectedSignerThumbprint) {
        throw "'$Path' signature is '$($signature.Status)' from '$($signature.SignerCertificate.Subject)'; expected certificate $ExpectedSignerThumbprint."
    }
    if ($null -eq $signature.TimeStamperCertificate) { throw "'$Path' signature has no timestamp." }
    return $signature.SignerCertificate
}

$expected = @("LoadDotNet.$Version.nupkg", "LoadDotNet.$Version.snupkg")
$actual = @(Get-ChildItem -LiteralPath $Folder -File | Where-Object Extension -in '.nupkg', '.snupkg' | ForEach-Object Name)
if (Compare-Object $expected $actual) {
    throw "The folder holds '$($actual -join "', '")'; expected '$($expected -join "', '")'."
}

$unpacked = Join-Path ([IO.Path]::GetTempPath()) "loaddotnet-package-$([guid]::NewGuid().ToString('N'))"
try {
    [IO.Compression.ZipFile]::ExtractToDirectory($packagePath, $unpacked)
    $metadata = ([xml](Get-Content -LiteralPath (Join-Path $unpacked 'LoadDotNet.nuspec') -Raw)).package.metadata
    if ($metadata.id -ne 'LoadDotNet' -or $metadata.version -ne $Version) {
        throw "The package is '$($metadata.id)' $($metadata.version); expected LoadDotNet $Version."
    }
    $dependency = @($metadata.dependencies.group.dependency | Where-Object id -eq 'BenchmarkDotNet')
    if ($dependency.Count -ne 1 -or $dependency[0].version -ne "[$benchmarkDotNetVersion]") {
        throw "The package depends on BenchmarkDotNet '$($dependency.version -join "', '")'; expected exactly [$benchmarkDotNetVersion]."
    }
    $assemblies = 'LoadDotNet.dll', 'LoadDotNet.Core.dll' | ForEach-Object { Join-Path $unpacked "lib\net10.0\$_" }
    $documents = 'LoadDotNet.xml', 'LoadDotNet.Core.xml' | ForEach-Object { Join-Path $unpacked "lib\net10.0\$_" }
    foreach ($required in $assemblies + $documents + (Join-Path $unpacked 'README.md'), (Join-Path $unpacked 'LICENSE')) {
        if (-not (Test-Path -LiteralPath $required)) { throw "The package has no $($required.Substring($unpacked.Length + 1))." }
    }

    if ($ExpectedSignerThumbprint) {
        $certificate = $assemblies | ForEach-Object { Assert-Signed $_ } | Select-Object -Last 1
        $fingerprint = [BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash($certificate.RawData)) -replace '-', ''
        dotnet nuget verify $packagePath --all --certificate-fingerprint $fingerprint
        if ($LASTEXITCODE -ne 0) { throw "dotnet nuget verify failed with exit code $LASTEXITCODE." }
        # dotnet nuget verify only warns (NU3027) when the package signature has no timestamp.
        $cms = New-Object Security.Cryptography.Pkcs.SignedCms
        $cms.Decode([IO.File]::ReadAllBytes((Join-Path $unpacked '.signature.p7s')))
        if (-not ($cms.SignerInfos[0].UnsignedAttributes | Where-Object { $_.Oid.Value -eq '1.2.840.113549.1.9.16.2.14' })) {
            throw 'The package signature has no timestamp.'
        }
    }
}
finally {
    if (Test-Path -LiteralPath $unpacked) { Remove-Item -LiteralPath $unpacked -Recurse -Force }
}
Write-Host "LoadDotNet $Version package is complete$(if ($ExpectedSignerThumbprint) { ' and signed' })."

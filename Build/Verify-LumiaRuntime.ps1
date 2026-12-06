[CmdletBinding()]
param(
    [string]$Package = (Join-Path $PSScriptRoot '../todoRevival/bin/ARM/Debug/todoRevival_1.0.0.0_ARM_Debug.appx'),
    [string]$Dependencies = (Join-Path $PSScriptRoot '../todoRevival/AppPackages/todoRevival_1.0.0.0_Debug_Test/Dependencies/ARM')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
function Read-PackageManifest([string]$file) {
    $archive = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $file).Path)
    try {
        $reader = [IO.StreamReader]::new($archive.GetEntry('AppxManifest.xml').Open())
        try { return [xml]$reader.ReadToEnd() } finally { $reader.Dispose() }
    } finally { $archive.Dispose() }
}
$main = Read-PackageManifest $Package
if ($main.Package.Identity.ProcessorArchitecture -ne 'arm') { throw 'Expected ARM32 application package' }
$required = @('Microsoft.NET.CoreRuntime.1.1', 'Microsoft.VCLibs.140.00.Debug')
foreach ($name in $required) {
    $reference = @($main.Package.Dependencies.PackageDependency | Where-Object { $_.Name -eq $name })
    if ($reference.Count -ne 1) { throw "Application has no unique dependency on $name" }
    $found = $false
    foreach ($file in Get-ChildItem -LiteralPath $Dependencies -Filter '*.appx') {
        $manifest = Read-PackageManifest $file.FullName
        if ($manifest.Package.Identity.Name -ne $name) { continue }
        if ($manifest.Package.Identity.ProcessorArchitecture -ne 'arm') { throw "Wrong architecture: $name" }
        if ([version]$manifest.Package.Identity.Version -lt [version]$reference[0].MinVersion) { throw "Dependency too old: $name" }
        if ([version]$manifest.Package.Dependencies.TargetDeviceFamily.MinVersion -gt [version]'10.0.15063.0') { throw "Dependency requires a newer OS: $name" }
        $archive = [IO.Compression.ZipFile]::OpenRead($file.FullName)
        try {
            $expected = if ($name -like 'Microsoft.VCLibs*') { 'vcruntime140_app.dll' } else { 'UWPHOST.dll' }
            if (!@($archive.Entries | Where-Object { $_.FullName -ieq $expected }).Count) { throw "Missing native runtime DLL: $expected" }
        } finally { $archive.Dispose() }
        $found = $true
    }
    if (!$found) { throw "Dependency package not found: $name" }
}
Write-Output 'PASS: ARM32 app declares both runtimes; matching dependency packages contain the loader DLLs and support Windows 10 Mobile 15063.'

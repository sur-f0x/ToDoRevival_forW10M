[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$destination = Join-Path $PSScriptRoot 'LumiaSdk.local'
$downloads = Join-Path $destination 'Downloads'
$extracted = Join-Path $destination 'Extracted'
New-Item -ItemType Directory -Force -Path $downloads, $extracted | Out-Null
# Microsoft Visual Studio 2017 14.16.27023 UWP CRT SDK, pinned to its installer catalog hashes.
$payloads = @(
    @{ Name = 'VC_CRT.Appx.msi'; Url = 'https://download.visualstudio.microsoft.com/download/pr/ab0cb5d2-9875-4fa0-a63f-b3c7f3312eeb/a95829281158878baa0a57cd51ab6368/vc_crt.appx.msi'; Hash = '1d1e343f542d18633acb978ea4a4f62e714369ad8094f932f7785c8538091e1a' },
    @{ Name = 'cab1.cab'; Url = 'https://download.visualstudio.microsoft.com/download/pr/ab0cb5d2-9875-4fa0-a63f-b3c7f3312eeb/2481e8105df400f7341ff0134dd71a09/cab1.cab'; Hash = 'f4bb9a3a1981c5f60fa267e2f16eb6277e5bd54357a1d3a4a0fc62fd8fb93ba1' }
)
foreach ($payload in $payloads) {
    $file = Join-Path $downloads $payload.Name
    if (!(Test-Path -LiteralPath $file)) { Invoke-WebRequest -UseBasicParsing -Uri $payload.Url -OutFile $file }
    if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ine $payload.Hash) { throw "Invalid SHA256: $file" }
}
# Open the installer database read-only. No installer actions or system SDK changes are performed.
$installer = New-Object -ComObject WindowsInstaller.Installer
$database = $installer.OpenDatabase((Join-Path $downloads 'VC_CRT.Appx.msi'), 0)
$view = $database.OpenView('SELECT `File`, `FileName` FROM `File`')
$view.Execute()
while ($null -ne ($record = $view.Fetch())) {
    $fileId = $record.StringData(1)
    $name = ($record.StringData(2) -split '\|')[-1]
    if ($name -notmatch '^Microsoft\.VCLibs\.ARM(?:\.Debug)?\.14\.00\.appx$') { continue }
    & "$env:SystemRoot/System32/expand.exe" (Join-Path $downloads 'cab1.cab') "-F:$fileId" $extracted | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "CAB extraction failed: $fileId" }
    $configuration = if ($name -match '\.Debug\.') { 'Debug' } else { 'Retail' }
    $folder = Join-Path $destination "ExtensionSDKs/Microsoft.VCLibs/14.0/AppX/$configuration/ARM"
    New-Item -ItemType Directory -Path $folder -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $extracted $fileId) -Destination (Join-Path $folder $name) -Force
}
$view.Close()
Add-Type -AssemblyName System.IO.Compression.FileSystem
$sdk = Join-Path $destination 'ExtensionSDKs/Microsoft.VCLibs/14.0'
$identities = @{}
foreach ($configuration in @('Debug', 'Retail')) {
    $name = if ($configuration -eq 'Debug') { 'Microsoft.VCLibs.ARM.Debug.14.00.appx' } else { 'Microsoft.VCLibs.ARM.14.00.appx' }
    $package = Join-Path $sdk "AppX/$configuration/ARM/$name"
    $archive = [IO.Compression.ZipFile]::OpenRead($package)
    try {
        $reader = [IO.StreamReader]::new($archive.GetEntry('AppxManifest.xml').Open())
        try { $manifest = [xml]$reader.ReadToEnd() } finally { $reader.Dispose() }
        $identity = $manifest.Package.Identity
        if ($identity.ProcessorArchitecture -ne 'arm' -or $identity.Name -notlike 'Microsoft.VCLibs.140.00*' -or $identity.Publisher -ne 'CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US') { throw 'Unexpected CRT package identity' }
        $identities[$configuration] = "Name = $($identity.Name), MinVersion = $($identity.Version), Publisher = '$($identity.Publisher)'"
    } finally { $archive.Dispose() }
}
$sdkManifest = @"
<FileList TargetPlatform="UAP" FrameworkIdentity-Debug="$($identities.Debug)" FrameworkIdentity-Retail="$($identities.Retail)"
  MinVSVersion="14.0" TargetPlatformMinVersion="10.0.0.0" TargetPlatformVersion="10.0.0.0"
  DisplayName="Visual C++ 2017 UWP Runtime (ARM32)" AppliesTo="WindowsAppContainer + (Managed | Javascript)"
  AppX-Debug-ARM=".\AppX\Debug\ARM\Microsoft.VCLibs.ARM.Debug.14.00.appx"
  AppX-Retail-ARM=".\AppX\Retail\ARM\Microsoft.VCLibs.ARM.14.00.appx"
  SupportsMultipleVersions="Error" SupportedArchitectures="ARM" />
"@
[IO.File]::WriteAllText((Join-Path $sdk 'SDKManifest.xml'), $sdkManifest, [Text.UTF8Encoding]::new($false))
Write-Output "Prepared ARM32 UWP CRT SDK: $sdk"

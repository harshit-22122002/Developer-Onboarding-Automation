<#
.SYNOPSIS
Builds the single-file Developer Onboarding Agent installer and places it where the API serves it.
.EXAMPLE
.\installer\Build-AgentInstaller.ps1 -ServerUrl https://onboarding.example.com
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$ServerUrl,
    [string]$OutputFolder = (Join-Path $PSScriptRoot '..\src\DeveloperOnboarding.Api\AgentPackage'),
    [string]$CertificateThumbprint,
    [string]$TimestampServer = 'http://timestamp.digicert.com'
)

$ErrorActionPreference = 'Stop'
$uri = [Uri]$ServerUrl
if (-not $uri.IsAbsoluteUri -or ($uri.Scheme -ne 'https' -and -not ($uri.Scheme -eq 'http' -and $uri.IsLoopback))) {
    throw 'ServerUrl must use HTTPS. Plain HTTP is allowed only for localhost.'
}

$project = Join-Path $PSScriptRoot '..\src\DeveloperOnboarding.Agent\DeveloperOnboarding.Agent.csproj'
$staging = Join-Path ([IO.Path]::GetTempPath()) "doa-installer-$([Guid]::NewGuid().ToString('N'))"
try {
    dotnet publish $project -c Release -r win-x64 --self-contained true -o $staging `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
        -p:DebugType=none "-p:AgentServerUrl=$ServerUrl"
    if ($LASTEXITCODE -ne 0) { throw 'Publishing the agent failed.' }

    New-Item -ItemType Directory -Force -Path $OutputFolder | Out-Null
    $target = Join-Path (Resolve-Path $OutputFolder) 'DevOnboardingAgentSetup.exe'
    Copy-Item (Join-Path $staging 'DeveloperOnboarding.Agent.exe') $target -Force

    if ($CertificateThumbprint) {
        $certificate = Get-Item "Cert:\CurrentUser\My\$CertificateThumbprint"
        $signature = Set-AuthenticodeSignature -FilePath $target -Certificate $certificate -HashAlgorithm SHA256 -TimestampServer $TimestampServer
        if ($signature.Status -ne 'Valid') { throw "Signing failed: $($signature.StatusMessage)" }
    }

    Write-Output "Installer written to $target"
}
finally {
    if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
}

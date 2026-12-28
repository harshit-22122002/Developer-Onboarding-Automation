param(
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9][A-Za-z0-9.+-]*$')][string]$PackageId,
    # Set for "Exact" requirements, e.g. 2.45 installs the newest 2.45.x instead of the newest release.
    [ValidatePattern('^\d+(\.\d+)*$')][string]$ExactVersion
)

# Installers that need administrator rights raise their own Windows (UAC) prompt.
if (-not (Get-Command winget.exe -ErrorAction SilentlyContinue)) {
    [Console]::Error.WriteLine('winget (Windows App Installer) is not available on this computer.')
    exit 1
}

$versionArguments = @()
if ($ExactVersion) {
    # winget lists the newest version first.
    $match = & winget show --id $PackageId --exact --source winget --versions --accept-source-agreements --disable-interactivity |
        ForEach-Object { "$_".Trim() } |
        # Some packages add a build suffix, such as 17.12-4.
        Where-Object { $_ -match '^(\d+(\.\d+)*)(-\d+)?$' -and ($Matches[1] -eq $ExactVersion -or $Matches[1].StartsWith("$ExactVersion.")) } |
        Select-Object -First 1
    if (-not $match) {
        [Console]::Error.WriteLine("The approved source has no version $ExactVersion of $PackageId.")
        exit 1
    }

    $versionArguments = @('--version', $match)
}

# "winget install" also upgrades a package that is already there; "winget upgrade" fails when it is not.
& winget install --id $PackageId @versionArguments --exact --source winget --silent `
    --accept-source-agreements --accept-package-agreements --disable-interactivity
exit $LASTEXITCODE

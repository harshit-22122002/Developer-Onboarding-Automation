param(
    [Parameter(Mandatory)][ValidateSet('Npm', 'DotNet')][string]$Type,
    [Parameter(Mandatory)][string]$Directory
)

Set-Location -LiteralPath $Directory -ErrorAction Stop

if ($Type -eq 'Npm' -and -not (Test-Path -LiteralPath 'package.json')) {
    Write-Output 'No package.json found; there is nothing to install.'
    exit 0
}

# A missing tool leaves $LASTEXITCODE empty, which would otherwise be reported as success.
$tool = if ($Type -eq 'Npm') { 'npm.cmd' } else { 'dotnet.exe' }
if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) {
    [Console]::Error.WriteLine("$tool was not found. Install it, then retry this task.")
    exit 1
}

if ($Type -eq 'Npm') {
    & npm.cmd install --no-fund --no-audit
}
else {
    & dotnet restore --nologo
}

exit $LASTEXITCODE

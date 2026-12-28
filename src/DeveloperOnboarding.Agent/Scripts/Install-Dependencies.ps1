param(
    [Parameter(Mandatory)][ValidateSet('Npm', 'DotNet')][string]$Type,
    [Parameter(Mandatory)][string]$Directory
)

function Stop-WithError($message) {
    [Console]::Error.WriteLine($message)
    exit 1
}

Set-Location -LiteralPath $Directory -ErrorAction Stop

if ($Type -eq 'Npm' -and -not (Test-Path -LiteralPath 'package.json' -PathType Leaf)) {
    Stop-WithError "No package.json found in $Directory. Ask an administrator to set the repository's working folder."
}

if ($Type -eq 'DotNet') {
    $projects = @(Get-ChildItem -LiteralPath $Directory -File | Where-Object { $_.Extension -in '.sln', '.slnx', '.csproj', '.fsproj', '.vbproj' })
    if ($projects.Count -eq 0) {
        Stop-WithError "No .NET project or solution found in $Directory. Ask an administrator to set the repository's working folder."
    }
}

# A missing tool leaves $LASTEXITCODE empty, which would otherwise be reported as success.
$tool = if ($Type -eq 'Npm') { 'npm.cmd' } else { 'dotnet.exe' }
if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) {
    Stop-WithError "$tool was not found. Install it, then retry this task."
}

if ($Type -eq 'Npm') {
    & npm.cmd install --no-fund --no-audit
}
else {
    $solutions = @($projects | Where-Object { $_.Extension -in '.sln', '.slnx' })
    $targets = if ($solutions.Count -gt 0) { $solutions } else { $projects }
    foreach ($target in $targets) {
        & dotnet restore $target.FullName --nologo
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
}

exit $LASTEXITCODE

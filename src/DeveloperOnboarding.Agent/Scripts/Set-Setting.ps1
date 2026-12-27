param(
    [Parameter(Mandatory)][ValidateSet('git.longpaths', 'git.autocrlf', 'dotnet.telemetry-optout')][string]$Key
)

if ($Key -like 'git.*' -and -not (Get-Command git.exe -ErrorAction SilentlyContinue)) {
    [Console]::Error.WriteLine('Git is not installed.')
    exit 1
}

switch ($Key) {
    'git.longpaths' { & git config --global core.longpaths true }
    'git.autocrlf' { & git config --global core.autocrlf true }
    'dotnet.telemetry-optout' { [Environment]::SetEnvironmentVariable('DOTNET_CLI_TELEMETRY_OPTOUT', '1', 'User') }
}

if ($LASTEXITCODE) { exit $LASTEXITCODE }
Write-Output "Applied setting $Key."

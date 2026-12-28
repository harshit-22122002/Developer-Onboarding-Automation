param(
    [Parameter(Mandatory)][string]$Directory
)

if (-not (Get-Command git.exe -ErrorAction SilentlyContinue)) {
    [Console]::Error.WriteLine('Git is not installed, so the agent cannot confirm that .env is untracked.')
    exit 1
}

$tracked = & git -C $Directory ls-files -- .env
if ($LASTEXITCODE -ne 0) {
    [Console]::Error.WriteLine("Could not read the Git repository in $Directory.")
    exit 1
}

if ($tracked) {
    [Console]::Error.WriteLine('.env is tracked by Git in this repository, so secrets would be committed. Ask an administrator to remove it from version control.')
    exit 1
}

Write-Output '.env is not tracked by Git.'
exit 0

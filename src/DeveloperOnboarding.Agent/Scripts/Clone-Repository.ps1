param(
    [Parameter(Mandatory)][string]$Url,
    [Parameter(Mandatory)][string]$Branch,
    [Parameter(Mandatory)][string]$Destination
)

function Stop-WithError($message) {
    [Console]::Error.WriteLine($message)
    exit 1
}

if (-not (Get-Command git.exe -ErrorAction SilentlyContinue)) {
    Stop-WithError 'Git is not installed.'
}

# An existing clone is left exactly as the developer has it; it is only checked.
if (Test-Path -LiteralPath (Join-Path $Destination '.git')) {
    $origin = & git -C $Destination remote get-url origin
    $normalize = { param($value) ("$value".Trim().TrimEnd('/') -replace '\.git$', '') }
    if ((& $normalize $origin) -ne (& $normalize $Url)) { Stop-WithError 'The destination folder already contains a different repository.' }

    $null = & git -C $Destination rev-parse --verify --quiet HEAD
    if ($LASTEXITCODE -ne 0) { Stop-WithError "$Destination holds an unfinished clone. Delete that folder, then retry." }

    $current = & git -C $Destination rev-parse --abbrev-ref HEAD
    $tags = & git -C $Destination tag --points-at HEAD
    if ($current -cne $Branch -and $tags -cnotcontains $Branch) {
        Stop-WithError "$Destination is on branch '$current', not '$Branch'. Switch branches or move the folder, then retry."
    }

    Write-Output 'The repository is already cloned.'
    exit 0
}

if ((Test-Path -LiteralPath $Destination) -and (Get-ChildItem -LiteralPath $Destination -Force | Select-Object -First 1)) {
    Stop-WithError 'The destination folder is not empty.'
}

# Clone beside the destination first, so an interrupted clone is never mistaken for a finished one.
$partial = "$Destination.partial"
if (Test-Path -LiteralPath $partial) { Remove-Item -LiteralPath $partial -Recurse -Force -ErrorAction Stop }

& git clone --branch $Branch --single-branch -- $Url $partial
$code = $LASTEXITCODE
if ($code -ne 0) {
    if (Test-Path -LiteralPath $partial) { Remove-Item -LiteralPath $partial -Recurse -Force -ErrorAction SilentlyContinue }
    exit $code
}

if (Test-Path -LiteralPath $Destination) { Remove-Item -LiteralPath $Destination -Force -ErrorAction Stop }
Move-Item -LiteralPath $partial -Destination $Destination -ErrorAction Stop
Write-Output 'Clone completed.'
exit 0

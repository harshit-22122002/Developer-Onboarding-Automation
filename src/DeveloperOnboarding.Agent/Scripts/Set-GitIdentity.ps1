param(
    [Parameter(Mandatory)][string]$Name,
    [Parameter(Mandatory)][string]$Email
)

function Stop-WithError($message) {
    [Console]::Error.WriteLine($message)
    exit 1
}

if (-not (Get-Command git.exe -ErrorAction SilentlyContinue)) {
    Stop-WithError 'Git is not installed.'
}

# Values the developer already chose are kept.
foreach ($setting in @(@{ Key = 'user.name'; Value = $Name }, @{ Key = 'user.email'; Value = $Email })) {
    $current = & git config --global --get $setting.Key
    if ($LASTEXITCODE -eq 0 -and "$current".Trim()) {
        Write-Output "Kept the existing $($setting.Key): $current"
        continue
    }

    & git config --global -- $setting.Key $setting.Value
    if ($LASTEXITCODE -ne 0) { Stop-WithError "Git could not save $($setting.Key)." }
    Write-Output "Set $($setting.Key) to $($setting.Value)."
}

exit 0

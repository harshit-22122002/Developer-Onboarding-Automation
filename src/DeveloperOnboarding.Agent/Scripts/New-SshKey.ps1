param(
    [Parameter(Mandatory)][string]$Email,
    [Parameter(Mandatory)][string]$Folder
)

function Stop-WithError($message) {
    [Console]::Error.WriteLine($message)
    exit 1
}

function Show-PublicKey($path) {
    Write-Output 'Add this public key to the SSH keys of your Git host account:'
    Write-Output (Get-Content -LiteralPath $path -Raw).Trim()
}

# An existing key is reused and never replaced.
foreach ($name in 'id_ed25519', 'id_ecdsa', 'id_rsa') {
    $private = Join-Path $Folder $name
    if (Test-Path -LiteralPath $private) {
        if (-not (Test-Path -LiteralPath "$private.pub")) {
            Stop-WithError "$private exists without its public key. Create $private.pub with ssh-keygen -y, then retry."
        }

        Write-Output "Using the existing SSH key $private."
        Show-PublicKey "$private.pub"
        exit 0
    }
}

$keygen = Join-Path $env:SystemRoot 'System32\OpenSSH\ssh-keygen.exe'
if (-not (Test-Path -LiteralPath $keygen)) {
    $git = Get-Command git.exe -ErrorAction SilentlyContinue
    $keygen = if ($git) { Join-Path (Split-Path (Split-Path $git.Source)) 'usr\bin\ssh-keygen.exe' } else { '' }
    if (-not $keygen -or -not (Test-Path -LiteralPath $keygen)) {
        Stop-WithError 'ssh-keygen was not found. Install Git for Windows or the Windows OpenSSH client, then retry.'
    }
}

New-Item -ItemType Directory -Path $Folder -Force -ErrorAction Stop | Out-Null
$private = Join-Path $Folder 'id_ed25519'
# Windows PowerShell drops an empty argument unless it is quoted this way.
& $keygen -q -t ed25519 -C $Email -f $private -N '""'
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath "$private.pub")) {
    Stop-WithError 'The SSH key could not be created.'
}

Write-Output "Created the SSH key $private."
Show-PublicKey "$private.pub"
exit 0

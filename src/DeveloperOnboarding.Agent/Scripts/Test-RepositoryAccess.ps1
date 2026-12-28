param(
    [Parameter(Mandatory)][string]$Url,
    [Parameter(Mandatory)][string]$Branch,
    [Parameter(Mandatory)][string]$SshFolder
)

function Stop-WithError($message) {
    [Console]::Error.WriteLine($message)
    exit 1
}

if (-not (Get-Command git.exe -ErrorAction SilentlyContinue)) {
    Stop-WithError 'Git is not installed.'
}

$ssh = $Url.StartsWith('git@')
if ($ssh -and -not $env:GIT_SSH_COMMAND -and -not $env:GIT_SSH -and -not (& git config --get core.sshCommand)) {
    # Fail instead of waiting for a prompt nobody can answer.
    $env:GIT_SSH_COMMAND = 'ssh -o BatchMode=yes'
}

$ErrorActionPreference = 'Continue'
$output = & git ls-remote --exit-code -- $Url "refs/heads/$Branch" "refs/tags/$Branch" 2>&1
$code = $LASTEXITCODE

if ($code -eq 0) {
    Write-Output "Access to $Url (branch $Branch) confirmed."
    exit 0
}

if ($code -eq 2) {
    Stop-WithError "The repository is reachable but has no branch '$Branch'. Ask an administrator to check the branch name."
}

$detail = ($output | ForEach-Object { "$_" }) -join "`n"
if ($ssh) {
    $public = 'id_ed25519.pub', 'id_ecdsa.pub', 'id_rsa.pub' |
        ForEach-Object { Join-Path $SshFolder $_ } |
        Where-Object { Test-Path -LiteralPath $_ } |
        Select-Object -First 1
    $help = if ($public) {
        "Add this SSH public key to your Git host account, connect once with ssh -T $($Url.Split(':')[0]) to trust the host, then retry:`n" +
            (Get-Content -LiteralPath $public -Raw).Trim()
    }
    else {
        'No SSH key was found. Run the "Prepare an SSH key" task or create a key with ssh-keygen, then retry.'
    }
}
else {
    $help = "Sign in to Git by running git ls-remote $Url in a terminal, confirm you have access to the repository, then retry."
}

Stop-WithError "Repository access check failed for $Url.`n$help`n$detail"

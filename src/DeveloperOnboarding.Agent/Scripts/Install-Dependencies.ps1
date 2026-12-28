param(
    [Parameter(Mandatory)][ValidateSet('Npm', 'DotNet', 'Python', 'Yarn', 'Pnpm', 'Maven', 'Gradle')][string]$Type,
    [Parameter(Mandatory)][string]$Directory,
    [string]$RequiredVersion = '',
    [string]$VersionRule = ''
)

function Stop-WithError($message) {
    [Console]::Error.WriteLine($message)
    exit 1
}

function Stop-WithoutFile($file) {
    Stop-WithError "No $file found in $Directory. Ask an administrator to set the repository's working folder."
}

function Test-File($name) {
    Test-Path -LiteralPath (Join-Path $Directory $name) -PathType Leaf
}

# A missing tool leaves $LASTEXITCODE empty, which would otherwise be reported as success.
function Find-Tool([string[]]$names, [string]$help = 'Install it, then retry this task.') {
    foreach ($name in $names) {
        $command = Get-Command $name -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($command) { return $command.Source }
    }

    Stop-WithError "$($names[0]) was not found. $help"
}

function Find-BuildTool($wrapper, $installed, $label) {
    if (Test-File $wrapper) { return Join-Path $Directory $wrapper }
    Find-Tool @($installed) "Add the $label wrapper to the repository or install $label, then retry this task."
}

function Get-VersionParts([string]$version) {
    $parts = @()
    if (-not $version) { return $parts }
    foreach ($part in $version.Trim().Split('.')) {
        $number = 0
        if (-not [int]::TryParse($part, [ref]$number)) { break }
        $parts += $number
    }
    return $parts
}

function Get-ReportedVersion([string]$text, [switch]$Java) {
    $match = [regex]::Match($text, '\d+(\.\d+){0,3}')
    if (-not $match.Success) { return $null }
    $version = $match.Value
    # Older JDKs report 1.8 for Java 8.
    if ($Java -and $version -match '^1\.(\d+)') { return $Matches[1] + $version.Substring($Matches[0].Length) }
    return $version
}

function Test-RequiredVersion([string]$installed) {
    if (-not $RequiredVersion -or $VersionRule -eq 'Latest') { return $true }
    $actual = @(Get-VersionParts $installed)
    $required = @(Get-VersionParts $RequiredVersion)
    if ($actual.Count -eq 0 -or $required.Count -eq 0) { return $false }
    $rule = if ($VersionRule) { $VersionRule } else { 'Minimum' }
    for ($index = 0; $index -lt $required.Count; $index++) {
        $value = if ($index -lt $actual.Count) { $actual[$index] } else { 0 }
        if ($rule -eq 'Exact' -and $value -ne $required[$index]) { return $false }
        if ($rule -eq 'Minimum' -and $value -ne $required[$index]) { return $value -gt $required[$index] }
    }
    return $true
}

function Compare-Version([string]$left, [string]$right) {
    $actual = @(Get-VersionParts $left)
    $required = @(Get-VersionParts $right)
    $length = [Math]::Max($actual.Count, $required.Count)
    for ($index = 0; $index -lt $length; $index++) {
        $leftPart = if ($index -lt $actual.Count) { $actual[$index] } else { 0 }
        $rightPart = if ($index -lt $required.Count) { $required[$index] } else { 0 }
        if ($leftPart -ne $rightPart) { return $leftPart.CompareTo($rightPart) }
    }
    return 0
}

function Use-Java {
    if (-not $RequiredVersion -or $VersionRule -eq 'Latest') {
        if ($env:JAVA_HOME -and (Test-Path -LiteralPath (Join-Path $env:JAVA_HOME 'bin\java.exe'))) { return }
        $javac = Find-Tool @('javac.exe') 'Install a Java JDK, then retry this task.'
        $env:JAVA_HOME = Split-Path (Split-Path $javac)
        return
    }

    $homes = @()
    if ($env:JAVA_HOME) { $homes += $env:JAVA_HOME }
    $homes += Get-ChildItem 'C:\Program Files\Java', 'C:\Program Files\Eclipse Adoptium', 'C:\Program Files\Microsoft' -Directory -ErrorAction SilentlyContinue |
        ForEach-Object { $_.FullName }

    $bestHome = $null
    $bestVersion = $null
    foreach ($javaHome in $homes | Select-Object -Unique) {
        $java = Join-Path $javaHome 'bin\java.exe'
        if (-not (Test-Path -LiteralPath $java)) { continue }
        $version = Get-ReportedVersion ((& $java -version 2>&1 | Out-String)) -Java
        if (-not $version -or -not (Test-RequiredVersion $version)) { continue }
        if (-not $bestVersion -or (Compare-Version $version $bestVersion) -gt 0) {
            $bestHome = $javaHome
            $bestVersion = $version
        }
    }

    if (-not $bestHome) {
        Stop-WithError "Java $RequiredVersion is required. Install that JDK, then retry this task."
    }

    $env:JAVA_HOME = $bestHome
}

function Find-Python {
    $candidates = @()
    $launcher = Get-Command py.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($launcher) {
        $listing = & $launcher.Source -0p 2>&1 | Out-String
        foreach ($line in $listing -split "`r?`n") {
            if ($line -match '^\s*-V?:?(\d+\.\d+)\S*\s+\*?\s*(.+\.exe)\s*$') {
                $candidates += @{ Source = $Matches[2].Trim(); Args = @(); Version = $Matches[1] }
            }
        }
    }

    Get-Command python.exe -CommandType Application -ErrorAction SilentlyContinue | ForEach-Object {
        $reported = & $_.Source --version 2>&1 | Out-String
        if ($LASTEXITCODE -eq 0) {
            $version = Get-ReportedVersion $reported
            if ($version) { $candidates += @{ Source = $_.Source; Args = @(); Version = $version } }
        }
    }

    $usable = @($candidates | Where-Object { Test-RequiredVersion $_.Version })
    if ($usable.Count -eq 0) {
        if ($RequiredVersion) {
            Stop-WithError "Python $RequiredVersion is required. Install that version, then retry this task."
        }
        Stop-WithError 'python.exe was not found. Install it, then retry this task.'
    }

    $chosen = $usable[0]
    foreach ($candidate in $usable) {
        if ((Compare-Version $candidate.Version $chosen.Version) -gt 0) { $chosen = $candidate }
    }

    return @{ Source = $chosen.Source; Args = $chosen.Args }
}

Set-Location -LiteralPath $Directory -ErrorAction Stop

switch ($Type) {
    'DotNet' {
        $projects = @(Get-ChildItem -LiteralPath $Directory -File | Where-Object { $_.Extension -in '.sln', '.slnx', '.csproj', '.fsproj', '.vbproj' })
        if ($projects.Count -eq 0) { Stop-WithoutFile '.NET project or solution' }

        $dotnet = Find-Tool @('dotnet.exe')
        $solutions = @($projects | Where-Object { $_.Extension -in '.sln', '.slnx' })
        $targets = if ($solutions.Count -gt 0) { $solutions } else { $projects }
        foreach ($target in $targets) {
            & $dotnet restore $target.FullName --nologo
            if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        }
    }
    'Python' {
        $requirements = Test-File 'requirements.txt'
        if (-not $requirements -and -not (Test-File 'pyproject.toml') -and -not (Test-File 'setup.py')) {
            Stop-WithoutFile 'requirements.txt or pyproject.toml'
        }

        # The Windows Store alias exists even when Python is not installed, so each candidate is tried.
        $python = Find-Python
        $venv = Join-Path $Directory '.venv\Scripts\python.exe'
        if (Test-Path -LiteralPath $venv) {
            $venvVersion = Get-ReportedVersion ((& $venv --version 2>&1 | Out-String))
            if (-not $venvVersion -or -not (Test-RequiredVersion $venvVersion)) {
                Remove-Item -LiteralPath (Join-Path $Directory '.venv') -Recurse -Force
            }
        }
        if (-not (Test-Path -LiteralPath $venv)) {
            & $python.Source @($python.Args + @('-m', 'venv', '.venv'))
            if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        }

        if ($requirements) { & $venv -m pip install --disable-pip-version-check -r requirements.txt }
        else { & $venv -m pip install --disable-pip-version-check -e . }
    }
    'Maven' {
        if (-not (Test-File 'pom.xml')) { Stop-WithoutFile 'pom.xml' }
        Use-Java
        $maven = Find-BuildTool 'mvnw.cmd' 'mvn.cmd' 'Maven'
        & $maven -B -ntp dependency:go-offline
    }
    'Gradle' {
        $found = 'build.gradle', 'build.gradle.kts', 'settings.gradle', 'settings.gradle.kts' | Where-Object { Test-File $_ }
        if (-not $found) { Stop-WithoutFile 'build.gradle' }
        Use-Java
        $gradle = Find-BuildTool 'gradlew.bat' 'gradle.bat' 'Gradle'
        & $gradle --no-daemon --console=plain build -x test
    }
    default {
        if (-not (Test-File 'package.json')) { Stop-WithoutFile 'package.json' }
        switch ($Type) {
            'Npm' {
                $tool = Find-Tool @('npm.cmd')
                & $tool install --no-fund --no-audit
            }
            'Yarn' {
                $tool = Find-Tool @('yarn.cmd', 'yarn.exe')
                & $tool install
            }
            'Pnpm' {
                $tool = Find-Tool @('pnpm.exe', 'pnpm.cmd')
                & $tool install
            }
        }
    }
}

exit $LASTEXITCODE

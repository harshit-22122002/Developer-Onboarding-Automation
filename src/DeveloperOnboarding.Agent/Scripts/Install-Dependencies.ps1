param(
    [Parameter(Mandatory)][ValidateSet('Npm', 'DotNet', 'Python', 'Yarn', 'Pnpm', 'Maven', 'Gradle')][string]$Type,
    [Parameter(Mandatory)][string]$Directory,
    [string]$RequiredVersion = ''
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

function Get-RequiredMajor {
    if (-not $RequiredVersion) { return $null }
    $digits = [regex]::Match($RequiredVersion, '\d+')
    if ($digits.Success) { return $digits.Value }
    return $null
}

function Use-Java {
    $major = Get-RequiredMajor
    if ($major) {
        $candidates = @()
        if ($env:JAVA_HOME) { $candidates += $env:JAVA_HOME }
        $candidates += Get-ChildItem 'C:\Program Files\Java', 'C:\Program Files\Eclipse Adoptium', 'C:\Program Files\Microsoft' -Directory -ErrorAction SilentlyContinue |
            ForEach-Object { $_.FullName }
        foreach ($javaHome in $candidates) {
            $java = Join-Path $javaHome 'bin\java.exe'
            if (-not (Test-Path -LiteralPath $java)) { continue }
            $reported = & $java -version 2>&1 | Out-String
            if ($reported -match "version `"?(1\.)?$major[\.\`" ]") {
                $env:JAVA_HOME = $javaHome
                return
            }
        }

        Stop-WithError "Java $RequiredVersion is required. Install that JDK, then retry this task."
    }

    if ($env:JAVA_HOME -and (Test-Path -LiteralPath (Join-Path $env:JAVA_HOME 'bin\java.exe'))) { return }
    $javac = Find-Tool @('javac.exe') 'Install a Java JDK, then retry this task.'
    $env:JAVA_HOME = Split-Path (Split-Path $javac)
}

function Find-Python {
    $major = Get-RequiredMajor
    $minor = $null
    if ($RequiredVersion -match '^\d+\.(\d+)') { $minor = $Matches[1] }
    if ($major) {
        $selector = if ($minor) { "-$major.$minor" } else { "-$major" }
        $launcher = Get-Command py.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($launcher) {
            $null = & $launcher.Source $selector --version 2>&1
            if ($LASTEXITCODE -eq 0) { return @{ Source = $launcher.Source; Args = @($selector) } }
        }
    }

    $python = Get-Command python.exe -CommandType Application -ErrorAction SilentlyContinue |
        Where-Object { $null = & $_.Source --version 2>&1; $LASTEXITCODE -eq 0 } | Select-Object -First 1
    if (-not $python) { Stop-WithError 'python.exe was not found. Install it, then retry this task.' }
    if ($major) {
        $reported = & $python.Source --version 2>&1 | Out-String
        $expected = if ($minor) { "$major\.$minor" } else { "$major\." }
        if ($reported -notmatch $expected) {
            Stop-WithError "Python $RequiredVersion is required. Install that version, then retry this task."
        }
    }

    return @{ Source = $python.Source; Args = @() }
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

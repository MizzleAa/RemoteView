<#
.SYNOPSIS
  RemoteView 검증 파이프라인 (에이전트와 Stop 훅이 함께 쓴다).

.DESCRIPTION
  -Mode Fast (기본) : 빌드(경고=오류) + 단위 테스트 (Category!=UI & Category!=Integration)
  -Mode Full        : Fast + 포맷 검사(dotnet format --verify-no-changes) + UI 테스트(Category=UI)
  -Mode Build       : 빌드만

  - 솔루션(*.slnx / *.sln)이 아직 없으면(M1 이전) 아무것도 하지 않고 0으로 끝낸다.
  - 세션 단위 뮤텍스로 동시 실행을 직렬화한다(에이전트 빌드와 Stop 훅이 겹치지 않게).
  - 도구 출력 언어를 영어로 고정하고, 콘솔 메시지도 영어로 쓴다(인코딩 문제 방지).
  - 상세 로그: artifacts/logs/verify-*.log

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1
  powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1 -Mode Full
  powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1 -Filter "FullyQualifiedName~Inheritance"
#>
[CmdletBinding()]
param(
    [ValidateSet('Fast', 'Full', 'Build')]
    [string]$Mode = 'Fast',
    [string]$Filter
)

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_UI_LANGUAGE = 'en-US'
$env:VSLANG = '1033'
$env:DOTNET_NOLOGO = '1'
$env:MSBUILDTERMINALLOGGER = 'off'

$root = Split-Path -Parent $PSScriptRoot
$logDir = Join-Path $root 'artifacts\logs'

function Write-Step([string]$text) { Write-Host "[verify] $text" }

# 네이티브 명령의 stderr를 2>&1로 받을 때 PS 5.1이 오류로 승격하지 않도록 Continue로 실행한다.
function Invoke-Dotnet([string]$name, [string[]]$arguments) {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $lines = @(& dotnet @arguments 2>&1 | ForEach-Object { "$_" })
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $previous }
    $log = Join-Path $logDir "verify-$name.log"
    Set-Content -Path $log -Value $lines -Encoding UTF8
    return [pscustomobject]@{ Code = $code; Lines = $lines; Log = $log }
}

# 데스크톱이 잠겼는지 확인한다: 전경 창이 없거나(보안 데스크톱) 잠금 화면(LockApp)이면 잠긴 것으로 본다.
function Test-DesktopLocked {
    try {
        if (-not ('RemoteView.VerifyForeground' -as [type])) {
            Add-Type -Namespace RemoteView -Name VerifyForeground -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern System.IntPtr GetForegroundWindow();
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(System.IntPtr hWnd, out uint processId);
'@
        }
        $hwnd = [RemoteView.VerifyForeground]::GetForegroundWindow()
        if ($hwnd -eq [IntPtr]::Zero) { return $true }
        $processId = [uint32]0
        [void][RemoteView.VerifyForeground]::GetWindowThreadProcessId($hwnd, [ref]$processId)
        $process = Get-Process -Id $processId -ErrorAction SilentlyContinue
        return [bool]($process -and $process.ProcessName -eq 'LockApp')
    }
    catch { return $false }
}

# 패턴에 맞는 줄을 중복 없이 최대 $max개 출력하고, 맞은 줄 수를 돌려준다.
function Show-Matches($lines, [string]$pattern, [int]$max) {
    $hits = @($lines | Where-Object { $_ -match $pattern } | Select-Object -Unique)
    $hits | Select-Object -First $max | ForEach-Object { Write-Host "  $_" }
    if ($hits.Count -gt $max) { Write-Host "  ... ($($hits.Count - $max) more)" }
    return $hits.Count
}

function Invoke-Verify($sln) {
    Write-Step "build: $($sln.Name) (Debug)"
    $build = Invoke-Dotnet 'build' @('build', $sln.FullName, '-c', 'Debug', '-nologo', '-v:minimal', '-clp:NoSummary')
    if ($build.Code -ne 0) {
        Write-Step 'FAIL - build'
        $count = Show-Matches $build.Lines ': error |error MSB|error NU' 40
        if ($count -eq 0) { $build.Lines | Select-Object -Last 30 | ForEach-Object { Write-Host "  $_" } }
        if ($build.Lines -match 'MSB3021|MSB3026|MSB3027|being used by another process') {
            Write-Step 'HINT - build output is locked by a running RemoteView (Debug). Ask the user to close it; do not kill it.'
        }
        Write-Step "log: $($build.Log)"
        return 1
    }
    Write-Step 'build OK'
    if ($Mode -eq 'Build') { return 0 }

    $testFilter = 'Category!=UI&Category!=Integration'
    if ($Filter) { $testFilter = "($testFilter)&($Filter)" }
    Write-Step "test: filter '$testFilter'"
    $test = Invoke-Dotnet 'test' @('test', $sln.FullName, '--no-build', '-c', 'Debug', '-nologo', '--filter', $testFilter)
    $null = Show-Matches $test.Lines '^\s*(Passed!|Failed!)|Total tests|No test is available' 20
    if ($test.Code -ne 0) {
        Write-Step 'FAIL - tests'
        $null = Show-Matches $test.Lines '^\s*Failed |Error Message|Assert\.|Expected|Actual|Exception' 60
        Write-Step "log: $($test.Log)"
        return 1
    }
    Write-Step 'tests OK'
    if ($Mode -ne 'Full') { return 0 }

    Write-Step 'format: dotnet format --verify-no-changes'
    $format = Invoke-Dotnet 'format' @('format', $sln.FullName, '--verify-no-changes', '--no-restore', '--verbosity', 'quiet')
    if ($format.Code -ne 0) {
        Write-Step "FAIL - formatting. Run: dotnet format $($sln.Name)"
        $null = Show-Matches $format.Lines 'warning|error' 30
        return 1
    }
    Write-Step 'format OK'

    $uiFilter = 'Category=UI'
    if ($Filter) { $uiFilter = "($uiFilter)&($Filter)" }
    # UI 테스트는 잠기지 않은 데스크톱이 필요하다. 잠금 화면(LockApp)이 떠 있으면 결과가 무의미하므로 명확히 실패시킨다.
    if (Test-DesktopLocked) {
        Write-Step 'FAIL - ui tests need an unlocked desktop (lock screen is active). Unlock the PC and re-run -Mode Full.'
        return 1
    }
    Write-Step "ui tests: filter '$uiFilter'"
    # UI 테스트 프로젝트들은 같은 데스크톱(포커스·화면 캡처)을 쓰므로 프로젝트를 하나씩 실행한다(-m:1).
    $ui = Invoke-Dotnet 'uitest' @('test', $sln.FullName, '--no-build', '-c', 'Debug', '-nologo', '-m:1', '--filter', $uiFilter)
    $null = Show-Matches $ui.Lines '^\s*(Passed!|Failed!)|Total tests|No test is available' 20
    if ($ui.Code -ne 0) {
        Write-Step 'FAIL - ui tests'
        $null = Show-Matches $ui.Lines '^\s*Failed |Error Message' 40
        Write-Step "log: $($ui.Log)"
        return 1
    }
    Write-Step 'ui tests OK (screenshots: artifacts/screenshots)'
    return 0
}

$sln = Get-ChildItem -Path (Join-Path $root '*') -File -Include '*.slnx', '*.sln' -ErrorAction SilentlyContinue |
    Sort-Object Extension -Descending | Select-Object -First 1
if (-not $sln) {
    Write-Step 'SKIP - no solution (*.slnx / *.sln) yet (pre-M1).'
    exit 0
}
New-Item -ItemType Directory -Force -Path $logDir | Out-Null

$exitCode = 0
$mutex = New-Object System.Threading.Mutex($false, 'Local\RemoteView.Verify')
$owned = $false
try {
    try { $owned = $mutex.WaitOne([TimeSpan]::FromMinutes(10)) }
    catch [System.Threading.AbandonedMutexException] { $owned = $true }
    if ($owned) { $exitCode = Invoke-Verify $sln }
    else {
        Write-Step 'FAIL - another verification has been running for more than 10 minutes.'
        $exitCode = 3
    }
}
finally {
    if ($owned) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}

if ($exitCode -eq 0) { Write-Step "OK ($Mode)" }
exit $exitCode

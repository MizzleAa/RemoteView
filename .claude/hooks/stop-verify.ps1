<#
  Stop 훅: 마지막 검증 이후 소스(src/, tests/, 루트 빌드 파일)가 바뀌었으면 scripts/verify.ps1 -Mode Fast를 실행한다.
  실패하면 {"decision":"block"}으로 종료를 막고 오류 요약을 Claude에게 돌려준다(연속 3회까지).
  그 뒤에는 막지 않고 systemMessage로 경고만 남긴다.

  - 변경 감지는 파일 수정 시각 기준이다(git이 없어도 동작하고, 어떤 도구로 고쳤든 잡아낸다).
  - 출력은 ASCII JSON만 쓴다(콘솔 코드페이지와 무관하게 안전).
  - 끄기: 환경 변수 RV_SKIP_VERIFY=1, 또는 .claude/state/skip-verify 파일(1회용).
#>
$ErrorActionPreference = 'Stop'

function Write-HookJson([hashtable]$payload) {
    $json = $payload | ConvertTo-Json -Compress
    $builder = New-Object System.Text.StringBuilder
    foreach ($ch in $json.ToCharArray()) {
        if ([int]$ch -gt 127) { [void]$builder.AppendFormat('\u{0:x4}', [int]$ch) } else { [void]$builder.Append($ch) }
    }
    [Console]::Out.Write($builder.ToString())
}

try {
    $stopHookActive = $false
    try {
        $raw = [Console]::In.ReadToEnd()
        if ($raw) {
            $hookInput = $raw | ConvertFrom-Json
            if ($hookInput.stop_hook_active) { $stopHookActive = $true }
        }
    }
    catch { }

    $root = $env:CLAUDE_PROJECT_DIR
    if (-not $root) { $root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path }
    $stateDir = Join-Path $root '.claude\state'
    New-Item -ItemType Directory -Force -Path $stateDir | Out-Null
    $stampFile = Join-Path $stateDir 'last-verified.txt'
    $strikeFile = Join-Path $stateDir 'verify-strikes.txt'
    $skipFile = Join-Path $stateDir 'skip-verify'

    if ($env:RV_SKIP_VERIFY -eq '1') { exit 0 }
    if (Test-Path $skipFile) { Remove-Item $skipFile -Force; exit 0 }

    # 코드를 고치는 서브에이전트가 백그라운드에서 작업 중이면(오케스트레이터가 표시) 지금은 검증하지 않는다.
    # 동시 빌드 충돌을 막기 위해서다. 표시가 지워진 뒤의 Stop에서 검증한다. 6시간이 지난 표시는 무시한다.
    $agentMarker = Join-Path $stateDir 'agent-running'
    if ((Test-Path $agentMarker) -and (Get-Item $agentMarker).LastWriteTimeUtc -gt [datetime]::UtcNow.AddHours(-6)) { exit 0 }

    # 마지막으로 검증에 성공한 시각(UTC)
    $last = [datetime]::MinValue
    if (Test-Path $stampFile) {
        $parsed = [datetime]::MinValue
        $text = (Get-Content $stampFile -Raw).Trim()
        if ([datetime]::TryParse($text, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind, [ref]$parsed)) {
            $last = $parsed.ToUniversalTime()
        }
    }

    # 그 이후 바뀐 소스가 있는가 (bin/obj 제외)
    $extensions = @('.cs', '.xaml', '.csproj', '.props', '.targets', '.resx', '.manifest', '.json', '.slnx', '.sln')
    $changed = $false
    foreach ($dir in @('src', 'tests')) {
        $path = Join-Path $root $dir
        if (-not (Test-Path $path)) { continue }
        $hit = Get-ChildItem -Path $path -Recurse -File -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' -and ($extensions -contains $_.Extension.ToLowerInvariant()) -and $_.LastWriteTimeUtc -gt $last } |
            Select-Object -First 1
        if ($hit) { $changed = $true; break }
    }
    if (-not $changed) {
        $hit = Get-ChildItem -Path (Join-Path $root '*') -File -Include '*.slnx', '*.sln', 'Directory.Build.props', 'Directory.Packages.props', 'global.json', '.editorconfig' -ErrorAction SilentlyContinue |
            Where-Object { $_.LastWriteTimeUtc -gt $last } | Select-Object -First 1
        if ($hit) { $changed = $true }
    }
    if (-not $changed) { exit 0 }

    # 검증 실행 (시작 시각을 기록해, 검증 중에 생긴 수정은 다음 번에 다시 잡는다)
    $started = [datetime]::UtcNow
    $verify = Join-Path $root 'scripts\verify.ps1'
    $ErrorActionPreference = 'Continue'
    $output = @(& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $verify -Mode Fast 2>&1 | ForEach-Object { "$_" })
    $code = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'

    if ($code -eq 0) {
        Set-Content -Path $stampFile -Value $started.ToString('o') -Encoding ASCII
        if (Test-Path $strikeFile) { Remove-Item $strikeFile -Force }
        exit 0
    }

    # 연속 실패 횟수: Claude가 이 훅 때문에 이어서 작업하는 중(stop_hook_active)일 때만 누적한다
    $strikes = 0
    if ($stopHookActive -and (Test-Path $strikeFile)) {
        [void][int]::TryParse((Get-Content $strikeFile -Raw).Trim(), [ref]$strikes)
    }
    $strikes++

    $lines = @($output | Where-Object { $_ -match '^\[verify\]|: error |error MSB|Failed |Error Message' })
    if ($lines.Count -eq 0) { $lines = @($output | Select-Object -Last 40) }
    $summary = ($lines | Select-Object -First 60) -join "`n"
    if ($summary.Length -gt 6000) { $summary = $summary.Substring(0, 6000) + "`n...(truncated - see artifacts/logs)" }

    if ($strikes -gt 3) {
        if (Test-Path $strikeFile) { Remove-Item $strikeFile -Force }
        Write-HookJson @{ systemMessage = '[verify] Build/test verification failed 3 times in a row. Not blocking anymore - manual check needed (scripts/verify.ps1, artifacts/logs).' }
        exit 0
    }

    Set-Content -Path $strikeFile -Value "$strikes" -Encoding ASCII
    $reason = "[verify] Verification failed ($strikes/3). Fix the problems below before finishing, then re-run scripts/verify.ps1. " +
        "Only if the user explicitly asked to stop without verification, create .claude/state/skip-verify.`n`n" + $summary
    Write-HookJson @{ decision = 'block'; reason = $reason }
    exit 0
}
catch {
    Write-HookJson @{ systemMessage = "[verify] Stop hook error: $($_.Exception.Message)" }
    exit 0
}

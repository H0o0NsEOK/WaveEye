<#
  WaveEye 백엔드 전체 흐름 점검 (스모크 테스트)

  사용법:
    1) 터미널 1에서 서버 실행:   cd backend; dotnet run --project WaveEye.Api --launch-profile http
    2) 터미널 2에서 이 스크립트: cd backend; .\scripts\smoke-test.ps1
       분석 결과까지 보려면:      .\scripts\smoke-test.ps1 -WithFakeResult

  필요한 것: backend/WaveEye.Api/.env (SUPABASE_PUBLISHABLE_KEY, TEST_USER_EMAIL, TEST_USER_PASSWORD)
  테스트로 만든 측정은 마지막에 삭제하고, 영상은 서버의 정리 작업이 1분 안에 지운다.
  "스크립트를 실행할 수 없습니다" 오류가 나면 먼저: Set-ExecutionPolicy -Scope Process Bypass
#>
param(
    [string]$BaseUrl = 'http://localhost:5268',
    [switch]$WithFakeResult
)

$ErrorActionPreference = 'Stop'
$supabaseUrl = 'https://zmxggaqtbqensvzjoflm.supabase.co'
$envFile = Join-Path $PSScriptRoot '..\WaveEye.Api\.env'
$script:passed = 0
$script:failed = 0

function Write-Result([bool]$ok, [string]$name, [string]$detail = '') {
    if ($ok) { $script:passed++; Write-Host "  [통과] $name" -ForegroundColor Green }
    else     { $script:failed++; Write-Host "  [실패] $name  $detail" -ForegroundColor Red }
}

# HTTP 호출: 성공·실패 상관없이 { Status, Body(JSON 객체) }를 돌려준다.
function Invoke-Api([string]$Method, [string]$Url, [hashtable]$Headers = @{}, $Body = $null, [string]$InFile = $null, [string]$ContentType = 'application/json') {
    $params = @{ Method = $Method; Uri = $Url; Headers = $Headers; UseBasicParsing = $true }
    if ($null -ne $Body) { $params.Body = [Text.Encoding]::UTF8.GetBytes(($Body | ConvertTo-Json -Depth 5)); $params.ContentType = $ContentType }
    if ($InFile) { $params.InFile = $InFile; $params.ContentType = $ContentType }
    try {
        $r = Invoke-WebRequest @params
        $text = [Text.Encoding]::UTF8.GetString($r.RawContentStream.ToArray())
        $status = [int]$r.StatusCode
    } catch {
        $resp = $_.Exception.Response
        if (-not $resp) { return @{ Status = 0; Body = $null; Error = $_.Exception.Message } }
        $reader = New-Object IO.StreamReader($resp.GetResponseStream(), [Text.Encoding]::UTF8)
        $text = $reader.ReadToEnd()
        $status = [int]$resp.StatusCode
    }
    $json = $null
    if ($text) { try { $json = $text | ConvertFrom-Json } catch { } }
    return @{ Status = $status; Body = $json }
}

# ── 준비 ──────────────────────────────────────────────
Write-Host "`n=== WaveEye 백엔드 점검 ($BaseUrl) ===" -ForegroundColor Cyan

if (-not (Test-Path $envFile)) { Write-Host ".env 파일이 없습니다: $envFile (.env.example을 복사해 값을 채우세요)" -ForegroundColor Red; exit 1 }
$vals = @{}
Get-Content $envFile -Encoding UTF8 | Where-Object { $_ -match '^[A-Z_]+=' } | ForEach-Object { $k, $v = $_ -split '=', 2; $vals[$k] = $v.Trim() }
foreach ($k in 'SUPABASE_PUBLISHABLE_KEY', 'TEST_USER_EMAIL', 'TEST_USER_PASSWORD') {
    if (-not $vals[$k]) { Write-Host ".env에 $k 값이 없습니다." -ForegroundColor Red; exit 1 }
}

# ── 1. 서버·인증 ──────────────────────────────────────
Write-Host "`n[1] 서버와 로그인"
$r = Invoke-Api GET "$BaseUrl/health"
if ($r.Status -eq 0) { Write-Host "  서버에 연결할 수 없습니다. 다른 터미널에서 서버를 먼저 실행하세요." -ForegroundColor Red; exit 1 }
Write-Result ($r.Status -eq 200 -and $r.Body.status -eq 'Healthy') 'GET /health → 200 Healthy (DB 연결)' "($($r.Status))"

$r = Invoke-Api GET "$BaseUrl/me"
Write-Result ($r.Status -eq 401) '토큰 없이 GET /me → 401' "($($r.Status))"

$r = Invoke-Api POST "$supabaseUrl/auth/v1/token?grant_type=password" @{ apikey = $vals.SUPABASE_PUBLISHABLE_KEY } @{ email = $vals.TEST_USER_EMAIL; password = $vals.TEST_USER_PASSWORD }
Write-Result ($r.Status -eq 200) 'Supabase 로그인 → 토큰 발급' "($($r.Status))"
if ($r.Status -ne 200) { exit 1 }
$token = $r.Body.access_token
$auth = @{ Authorization = "Bearer $token" }

$r = Invoke-Api GET "$BaseUrl/me" $auth
Write-Result ($r.Status -eq 200 -and $r.Body.userId) 'GET /me → 200 (토큰 검증)' "($($r.Status))"

# ── 2. 동의 ──────────────────────────────────────────
Write-Host "`n[2] 동의"
foreach ($p in 'VIDEO_UPLOAD', 'HEALTH_DATA') {
    $r = Invoke-Api POST "$BaseUrl/consents" $auth @{ purpose = $p; textVersion = '2026-11-04' }
    Write-Result ($r.Status -in 200, 201) "POST /consents $p → 201/200" "($($r.Status))"
}
$r = Invoke-Api GET "$BaseUrl/consents" $auth
Write-Result ($r.Body.requiredSatisfied -eq $true) 'GET /consents → requiredSatisfied = true'
$r = Invoke-Api POST "$BaseUrl/consents/MARKETING/withdraw" $auth
Write-Result ($r.Status -eq 400 -and $r.Body.code -eq 'INVALID_PURPOSE') '잘못된 동의 철회 → 400 INVALID_PURPOSE' "($($r.Status) $($r.Body.code))"

# ── 3. 측정·업로드 ───────────────────────────────────
Write-Host "`n[3] 측정 생성과 업로드"
$clientRequestId = [guid]::NewGuid().ToString()
$r = Invoke-Api POST "$BaseUrl/measurements" $auth @{ clientRequestId = $clientRequestId; captureInfo = @{ appVersion = 'smoke-test' } }
Write-Result ($r.Status -eq 201) 'POST /measurements → 201' "($($r.Status) $($r.Body.code) $($r.Body.detail))"
if ($r.Status -ne 201) { Write-Host "  측정을 만들 수 없어 중단합니다. (429면 진행 중인 측정이 너무 많음 → 이전 테스트 측정 삭제)" -ForegroundColor Yellow; exit 1 }
$m = $r.Body
$id = $m.measurementId

$r = Invoke-Api POST "$BaseUrl/measurements" $auth @{ clientRequestId = $clientRequestId }
Write-Result ($r.Status -eq 200 -and $r.Body.measurementId -eq $id) '같은 clientRequestId 재전송 → 200, 같은 측정 (중복 방지)'

$meta = @{ durationSec = 30.0; fps = 30; width = 720; height = 1280 }
$r = Invoke-Api POST "$BaseUrl/measurements/$id/upload-complete" $auth $meta
Write-Result ($r.Status -eq 409 -and $r.Body.code -eq 'VIDEO_NOT_UPLOADED') '업로드 전 upload-complete → 409 VIDEO_NOT_UPLOADED' "($($r.Status) $($r.Body.code))"

$fake = Join-Path ([IO.Path]::GetTempPath()) 'waveeye-smoke.mp4'
[IO.File]::WriteAllBytes($fake, (New-Object byte[] 2048))
$r = Invoke-Api POST "$supabaseUrl/storage/v1/object/$($m.uploadBucket)/$($m.videoPath)" @{ Authorization = "Bearer $token"; apikey = $vals.SUPABASE_PUBLISHABLE_KEY } -InFile $fake -ContentType 'video/mp4'
Remove-Item $fake -ErrorAction SilentlyContinue
Write-Result ($r.Status -eq 200) 'Storage에 영상 업로드 (앱이 직접) → 200' "($($r.Status))"

$r = Invoke-Api POST "$BaseUrl/measurements/$id/upload-complete" $auth @{ durationSec = 10; fps = 5; width = 320; height = 240 }
Write-Result ($r.Status -eq 400 -and $r.Body.code -eq 'INVALID_VIDEO_METADATA') '잘못된 영상 정보 → 400 INVALID_VIDEO_METADATA' "($($r.Status) $($r.Body.code))"

$r = Invoke-Api POST "$BaseUrl/measurements/$id/upload-complete" $auth $meta
Write-Result ($r.Status -eq 200 -and $r.Body.status -eq 'UPLOADED' -and $r.Body.videoStatus -eq 'STORED') 'upload-complete → 200 UPLOADED/STORED (분석 작업 등록)' "($($r.Status) $($r.Body.code) $($r.Body.detail))"

# ── 4. 결과 ──────────────────────────────────────────
Write-Host "`n[4] 분석 결과"
$r = Invoke-Api GET "$BaseUrl/measurements/$id/result" $auth
Write-Result ($r.Status -eq 200 -and $r.Body.status -in 'UPLOADED', 'ANALYZING' -and $null -eq $r.Body.hr) '분석 전 결과 조회 → 200, hr/rr 없음' "($($r.Status) $($r.Body.status))"

if ($WithFakeResult) {
    Write-Host "`n  ▶ Supabase SQL Editor 새 창에서 backend/sql/dev_fake_result.sql 을 실행하세요." -ForegroundColor Yellow
    Write-Host "    (방금 만든 측정 $($id.Substring(0,8))… 에 가짜 결과가 들어갑니다)" -ForegroundColor Yellow
    Read-Host "    실행했으면 Enter"
    $r = Invoke-Api GET "$BaseUrl/measurements/$id/result" $auth
    Write-Result ($r.Status -eq 200 -and $r.Body.status -eq 'COMPLETED' -and $r.Body.hr.meanValue) '분석 후 결과 조회 → COMPLETED + HR/RR 값' "($($r.Status) $($r.Body.status))"
    if ($r.Body.hr) { Write-Host ("    HR 평균 {0} bpm (유효 {1}/{2}), RR 평균 {3} 회/분" -f $r.Body.hr.meanValue, $r.Body.hr.validCount, $r.Body.hr.totalCount, $r.Body.rr.meanValue) }
}

# ── 5. 휴대폰 분석 (영상 없이 결과만 저장) ─────────────
Write-Host "`n[5] 휴대폰 분석"
$r = Invoke-Api POST "$BaseUrl/measurements" $auth @{ clientRequestId = [guid]::NewGuid().ToString(); analysisMode = 'PHONE' }
Write-Result ($r.Status -eq 400 -and $r.Body.code -eq 'INVALID_ANALYSIS_MODE') '잘못된 analysisMode → 400 INVALID_ANALYSIS_MODE' "($($r.Status) $($r.Body.code))"

# 측정 시각(2026-11-23): 2시간 전에 재고 지금 저장한 것처럼 measuredAt을 보낸다 → 그 시각으로 저장돼야 한다
$startedAt = [DateTimeOffset]::Now.AddHours(-2)
$r = Invoke-Api POST "$BaseUrl/measurements" $auth @{ clientRequestId = [guid]::NewGuid().ToString(); analysisMode = 'DEVICE'; captureInfo = @{ appVersion = 'smoke-test' }; measuredAt = $startedAt.ToString('o') }
Write-Result ($r.Status -eq 201 -and $r.Body.videoStatus -eq 'NONE' -and $null -eq $r.Body.videoPath) 'analysisMode DEVICE → 201, 영상 없음(NONE), 업로드 경로 없음' "($($r.Status) $($r.Body.videoStatus) $($r.Body.code))"
$measuredOk = $r.Body.measuredAt -and [Math]::Abs(([DateTimeOffset]$r.Body.measuredAt - $startedAt).TotalSeconds) -lt 1
Write-Result $measuredOk '보낸 측정 시각(2시간 전)으로 저장 (measuredAt)' "($($r.Body.measuredAt))"
$deviceId = $r.Body.measurementId

if ($deviceId) {
    $r = Invoke-Api POST "$BaseUrl/measurements/$deviceId/upload-complete" $auth $meta
    Write-Result ($r.Status -eq 409 -and $r.Body.code -eq 'NO_VIDEO_MEASUREMENT') '휴대폰 분석 측정에 upload-complete → 409 NO_VIDEO_MEASUREMENT' "($($r.Status) $($r.Body.code))"

    # 2026-11-13 폰 시험과 비슷한 결과: 심박 3구간 유효, 호흡 1구간 유효 + 2구간 범위 밖
    function New-Seg($type, $startSec, $value, $reason) {
        @{ signalType = $type; startMs = $startSec * 1000; endMs = ($startSec + 20) * 1000
           status = $(if ($null -ne $value) { 'VALID' } else { 'HOLD' }); value = $value; holdReason = $reason }
    }
    $deviceResult = @{
        engineVersion = 'analysis-0.2'; fps = 59.4; durationSec = 30.0; frameCount = 1782; droppedFrames = 4; processingMs = 420
        segments = @(
            (New-Seg 'HR' 0 76.6 $null), (New-Seg 'HR' 5 77.1 $null), (New-Seg 'HR' 10 75.9 $null),
            (New-Seg 'RR' 0 8.6 $null), (New-Seg 'RR' 5 $null 'OUT_OF_RANGE'), (New-Seg 'RR' 10 $null 'OUT_OF_RANGE'))
    }

    $bad = $deviceResult.Clone(); $bad.engineVersion = 'analysis-9.9'
    $r = Invoke-Api POST "$BaseUrl/measurements/$deviceId/device-result" $auth $bad
    Write-Result ($r.Status -eq 400 -and $r.Body.code -eq 'UNKNOWN_ENGINE') '모르는 분석 버전 → 400 UNKNOWN_ENGINE' "($($r.Status) $($r.Body.code))"

    $r = Invoke-Api POST "$BaseUrl/measurements/$deviceId/device-result" $auth $deviceResult
    $okSave = $r.Status -eq 200 -and $r.Body.status -eq 'COMPLETED' -and $r.Body.hr.meanValue -eq 76.5 -and $r.Body.hr.validCount -eq 3 `
        -and $r.Body.rr.meanValue -eq 8.6 -and $r.Body.rr.validCount -eq 1 -and $r.Body.rr.totalCount -eq 3 -and $r.Body.rr.segments.Count -eq 3
    Write-Result $okSave 'device-result → 200 COMPLETED, 평균은 서버가 계산(HR 76.5, RR 8.6 유효 1/3)' "($($r.Status) $($r.Body.code) $($r.Body.detail) HR=$($r.Body.hr.meanValue))"
    $firstAnalyzedAt = $r.Body.analyzedAt

    $r = Invoke-Api POST "$BaseUrl/measurements/$deviceId/device-result" $auth $deviceResult
    Write-Result ($r.Status -eq 200 -and $r.Body.analyzedAt -eq $firstAnalyzedAt -and $r.Body.hr.segments.Count -eq 3) '같은 결과 재전송 → 200, 저장된 결과 그대로 (두 번 저장 안 함)' "($($r.Status))"

    $r = Invoke-Api GET "$BaseUrl/measurements/$deviceId/result" $auth
    Write-Result ($r.Status -eq 200 -and $r.Body.hr.meanValue -eq 76.5) 'GET 결과 조회 → 서버 분석과 같은 모양으로 읽힘' "($($r.Status) $($r.Body.status))"

    # 측정 메모(2026-11-24): 겹친 태그는 하나로, 순서는 화면 순서(CAFFEINE → TENSE)로 저장된다
    $r = Invoke-Api PUT "$BaseUrl/measurements/$deviceId/note" $auth @{ tags = @('TENSE', 'CAFFEINE', 'TENSE'); condition = 4 }
    Write-Result ($r.Status -eq 200 -and ($r.Body.tags -join ',') -eq 'CAFFEINE,TENSE' -and $r.Body.condition -eq 4) '측정 메모 저장 → 200 (태그 정리·컨디션 4)' "($($r.Status) $($r.Body.code) tags=$($r.Body.tags -join ',') condition=$($r.Body.condition))"
    $r = Invoke-Api PUT "$BaseUrl/measurements/$deviceId/note" $auth @{ tags = @('COFFEE'); condition = 4 }
    Write-Result ($r.Status -eq 400 -and $r.Body.code -eq 'INVALID_TAG') '모르는 태그 → 400 INVALID_TAG' "($($r.Status) $($r.Body.code))"
    $r = Invoke-Api GET "$BaseUrl/measurements/$deviceId/result" $auth
    Write-Result ($r.Status -eq 200 -and ($r.Body.tags -join ',') -eq 'CAFFEINE,TENSE' -and $r.Body.condition -eq 4) '결과 조회에 메모가 함께 옴(잘못된 요청은 저장 안 됨)' "(tags=$($r.Body.tags -join ',') condition=$($r.Body.condition))"
}

$r = Invoke-Api POST "$BaseUrl/measurements/$id/device-result" $auth $deviceResult
Write-Result ($r.Status -eq 409 -and $r.Body.code -eq 'NOT_DEVICE_MEASUREMENT') '서버 분석 측정에 device-result → 409 NOT_DEVICE_MEASUREMENT' "($($r.Status) $($r.Body.code))"
$r = Invoke-Api PUT "$BaseUrl/measurements/$id/note" $auth @{ tags = @('RESTED') }
Write-Result ($r.Status -eq 409 -and $r.Body.code -eq 'MEASUREMENT_NOT_COMPLETED') '분석이 안 끝난 측정에 메모 → 409 MEASUREMENT_NOT_COMPLETED' "($($r.Status) $($r.Body.code))"

# ── 6. 목록·삭제 ─────────────────────────────────────
Write-Host "`n[6] 목록과 삭제"
$r = Invoke-Api GET "$BaseUrl/measurements?limit=5" $auth
Write-Result ($r.Status -eq 200 -and ($r.Body.items.measurementId -contains $id)) 'GET /measurements → 방금 만든 측정이 목록에 있음'
if ($deviceId) {
    $item = $r.Body.items | Where-Object { $_.measurementId -eq $deviceId }
    Write-Result ($null -ne $item -and $item.hrMean -eq 76.5 -and $item.rrMean -eq 8.6) '목록에 휴대폰 분석 측정의 HR·RR 평균이 보임' "(hr=$($item.hrMean) rr=$($item.rrMean))"
    Write-Result ($null -ne $item -and ($item.tags -join ',') -eq 'CAFFEINE,TENSE' -and $item.condition -eq 4) '목록에 측정 메모가 보임' "(tags=$($item.tags -join ',') condition=$($item.condition))"
}

$r = Invoke-Api DELETE "$BaseUrl/measurements/$id" $auth
Write-Result ($r.Status -eq 204) 'DELETE /measurements/{id} → 204' "($($r.Status))"
$r = Invoke-Api GET "$BaseUrl/measurements/$id" $auth
Write-Result ($r.Status -eq 404) '삭제 후 조회 → 404' "($($r.Status))"
if ($deviceId) {
    $r = Invoke-Api DELETE "$BaseUrl/measurements/$deviceId" $auth
    Write-Result ($r.Status -eq 204) '휴대폰 분석 측정 삭제 → 204' "($($r.Status))"
}

# ── 7. 운영 현황 (관리자 전용) ────────────────────────
Write-Host "`n[7] 운영 현황 화면"
$r = Invoke-Api GET "$BaseUrl/admin/"
Write-Result ($r.Status -eq 200) 'GET /admin/ → 200 (로그인 화면은 누구나 열 수 있음)' "($($r.Status))"
$r = Invoke-Api GET "$BaseUrl/admin/overview"
Write-Result ($r.Status -eq 401) '토큰 없이 GET /admin/overview → 401' "($($r.Status))"
$r = Invoke-Api GET "$BaseUrl/admin/overview?days=1" $auth
# 테스트 계정이 관리자 목록(Admin:UserIds)에 있으면 200, 없으면 403. 둘 다 정상 동작이다.
$adminOk = ($r.Status -eq 200 -and $null -ne $r.Body.summary) -or ($r.Status -eq 403 -and $r.Body.code -eq 'ADMIN_ONLY')
Write-Result $adminOk 'GET /admin/overview → 관리자면 200, 아니면 403 ADMIN_ONLY' "($($r.Status))"
if ($r.Status -eq 200) { Write-Host ("    테스트 계정은 관리자입니다. 오늘 측정 {0}건" -f $r.Body.summary.total) }
elseif ($r.Status -eq 403) { Write-Host '    테스트 계정은 관리자가 아닙니다(403으로 막힘).' }

# ── 결과 ─────────────────────────────────────────────
$color = if ($script:failed -eq 0) { 'Green' } else { 'Red' }
Write-Host "`n=== 결과: 통과 $($script:passed) / 실패 $($script:failed) ===" -ForegroundColor $color
if ($script:failed -eq 0) { Write-Host "업로드한 테스트 영상은 서버의 정리 작업이 1분 안에 삭제합니다.`n" }
exit $script:failed

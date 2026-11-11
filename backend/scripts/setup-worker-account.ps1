# 분석 작업자 전용 계정을 만든다(또는 비밀번호를 바꾼다). 비밀값은 화면에 출력하지 않는다.
#
#   .\setup-worker-account.ps1            처음 설정 (비밀번호가 이미 있으면 그대로 사용)
#   .\setup-worker-account.ps1 -Rotate    비밀번호를 새로 만든다 (유출이 의심될 때)
#   .\setup-worker-account.ps1 -OutFile <경로>   SQL을 클립보드 대신 파일로 저장
#
# 하는 일:
#   1) 작업자 비밀번호 2개를 만들어 이 PC의 user-secrets에 저장 (Worker:DbPassword, Worker:AuthPassword)
#   2) Supabase Auth에 작업자 전용 사용자(영상 내려받기용)를 만들거나 비밀번호를 맞춘다 (Auth 관리 API)
#   3) DB에 넣을 SQL을 만든다: waveeye_worker 비밀번호(SCRAM 해시) + Storage 조회 정책
#      → 클립보드에 복사. Supabase SQL Editor 새 창에 붙여 넣고 실행한다.
#        (먼저 backend/sql/2026-11-11_worker_role.sql을 한 번 실행해 두어야 한다)
#
# Colab에 넣을 값은 copy-worker-secret.ps1 -Name WorkerDatabaseUrl / WorkerEmail / WorkerPassword 로 복사한다.
param([switch]$Rotate, [string]$OutFile)
$ErrorActionPreference = 'Stop'

$WorkerEmail = 'waveeye-worker@example.com'   # 실제 메일을 받지 않는 작업자 전용 주소 (example.com은 예약된 도메인)
$project = Join-Path $PSScriptRoot '..\WaveEye.Api'
$secrets = dotnet user-secrets list --project $project
function Get-Secret([string]$key, [switch]$Optional) {
  $line = $secrets | Where-Object { $_.StartsWith("$key = ") } | Select-Object -First 1
  if (-not $line) { if ($Optional) { return $null }; throw "user-secrets에 $key 값이 없습니다." }
  return $line.Substring("$key = ".Length).Trim()
}
function New-Password {
  # 영문 대소문자+숫자 32자 (암호학적 난수). 주소·SQL에 넣어도 깨지지 않는 글자만 쓴다.
  $chars = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789'.ToCharArray()
  $bytes = New-Object byte[] 32
  [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
  return -join ($bytes | ForEach-Object { $chars[$_ % $chars.Length] })
}

# 1) 비밀번호 준비
$dbPassword = Get-Secret 'Worker:DbPassword' -Optional
$authPassword = Get-Secret 'Worker:AuthPassword' -Optional
if ($Rotate -or -not $dbPassword) {
  $dbPassword = New-Password
  dotnet user-secrets set 'Worker:DbPassword' $dbPassword --project $project | Out-Null
}
if ($Rotate -or -not $authPassword) {
  $authPassword = New-Password
  dotnet user-secrets set 'Worker:AuthPassword' $authPassword --project $project | Out-Null
}
dotnet user-secrets set 'Worker:Email' $WorkerEmail --project $project | Out-Null

# 2) Auth 사용자 (Supabase는 sb_secret_ 키를 브라우저 같은 User-Agent로 보내면 거부하므로 UA를 지정한다)
$supabaseUrl = 'https://zmxggaqtbqensvzjoflm.supabase.co'
$serviceKey = Get-Secret 'Supabase:ServiceRoleKey'
$headers = @{ apikey = $serviceKey }
if (-not $serviceKey.StartsWith('sb_')) { $headers.Authorization = "Bearer $serviceKey" }
$ua = 'WaveEye-Setup/1.0'
$list = Invoke-RestMethod -Uri "$supabaseUrl/auth/v1/admin/users?page=1&per_page=1000" -Headers $headers -UserAgent $ua
$user = $list.users | Where-Object { $_.email -eq $WorkerEmail } | Select-Object -First 1
if ($user) {
  $body = @{ password = $authPassword } | ConvertTo-Json
  $user = Invoke-RestMethod -Method Put -Uri "$supabaseUrl/auth/v1/admin/users/$($user.id)" -Headers $headers -UserAgent $ua -ContentType 'application/json' -Body $body
  $authAction = '비밀번호 갱신'
} else {
  $body = @{ email = $WorkerEmail; password = $authPassword; email_confirm = $true; app_metadata = @{ waveeye_role = 'analysis_worker' } } | ConvertTo-Json
  $user = Invoke-RestMethod -Method Post -Uri "$supabaseUrl/auth/v1/admin/users" -Headers $headers -UserAgent $ua -ContentType 'application/json' -Body $body
  $authAction = '새로 만듦'
}
$workerUserId = [Guid]$user.id

# 3) SCRAM-SHA-256 해시 (PostgreSQL이 저장하는 형식). 평문 대신 이 값을 넣으면 DB 로그·SQL 기록에 비밀번호가 남지 않는다.
function Get-ScramVerifier([string]$password) {
  $salt = New-Object byte[] 16
  [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($salt)
  $iterations = 4096
  $pbkdf2 = [Security.Cryptography.Rfc2898DeriveBytes]::new($password, $salt, $iterations, [Security.Cryptography.HashAlgorithmName]::SHA256)
  $salted = $pbkdf2.GetBytes(32)
  $hmac = [Security.Cryptography.HMACSHA256]::new($salted)
  $clientKey = $hmac.ComputeHash([Text.Encoding]::ASCII.GetBytes('Client Key'))
  $serverKey = $hmac.ComputeHash([Text.Encoding]::ASCII.GetBytes('Server Key'))
  $storedKey = [Security.Cryptography.SHA256]::Create().ComputeHash($clientKey)
  $b64 = { param($b) [Convert]::ToBase64String($b) }
  return "SCRAM-SHA-256`$${iterations}:$(& $b64 $salt)`$$(& $b64 $storedKey):$(& $b64 $serverKey)"
}
$verifier = Get-ScramVerifier $dbPassword

$sql = @"
-- 작업자 계정 비밀번호·영상 조회 정책 (setup-worker-account.ps1이 만든 SQL. 저장하지 말고 실행 후 창을 닫으세요)
BEGIN;
ALTER ROLE waveeye_worker PASSWORD '$verifier';
DROP POLICY IF EXISTS video_select_worker ON storage.objects;
CREATE POLICY video_select_worker ON storage.objects FOR SELECT TO authenticated
  USING (bucket_id = 'measurement-videos' AND (SELECT auth.uid()) = '$workerUserId'::uuid);
COMMIT;
SELECT rolname, rolcanlogin, rolconnlimit FROM pg_roles WHERE rolname = 'waveeye_worker';
"@

if ($OutFile) { Set-Content -Path $OutFile -Value $sql -Encoding UTF8; $where = "파일($OutFile)" }
else { Set-Clipboard -Value $sql; $where = '클립보드' }

"작업자 Auth 사용자: $authAction ($WorkerEmail)"
"작업자 비밀번호: user-secrets에 저장됨 (Worker:DbPassword, Worker:AuthPassword)"
"DB에 넣을 SQL을 ${where}에 준비했습니다. Supabase SQL Editor 새 창에 붙여 넣고 실행하세요."
"(먼저 backend/sql/2026-11-11_worker_role.sql을 실행해 두어야 합니다)"

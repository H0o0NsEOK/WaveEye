# 분석 작업자(Colab)에 넣을 비밀값을 화면에 표시하지 않고 클립보드로 복사한다.
# 값은 이 PC의 user-secrets(백엔드 개발용 비밀 저장소)에서 읽는다.
#
# 작업자 전용 계정 (2026-11-11부터, 먼저 setup-worker-account.ps1 실행):
#   .\copy-worker-secret.ps1 -Name WorkerDatabaseUrl  → Colab 보안 비밀 DATABASE_URL
#   .\copy-worker-secret.ps1 -Name WorkerEmail        → Colab 보안 비밀 WORKER_EMAIL
#   .\copy-worker-secret.ps1 -Name WorkerPassword     → Colab 보안 비밀 WORKER_PASSWORD
#   → 함수 4개 호출과 영상 내려받기만 할 수 있다. 새면 그 계정만 비밀번호를 바꾸면 된다(-Rotate).
#
# 예전 방식 (최고 권한 — 작업자 전용 계정으로 옮긴 뒤에는 쓰지 말 것):
#   .\copy-worker-secret.ps1 -Name DatabaseUrl      → postgres 계정 주소
#   .\copy-worker-secret.ps1 -Name ServiceRoleKey   → service_role 키
#
# DatabaseUrl은 백엔드용 연결 문자열(Host=...;Password=...)을 Python이 쓰는 주소 형식(postgresql://...)으로 바꾼 것이다.
param([Parameter(Mandatory)][ValidateSet('WorkerDatabaseUrl', 'WorkerEmail', 'WorkerPassword', 'DatabaseUrl', 'ServiceRoleKey')][string]$Name)
$ErrorActionPreference = 'Stop'

$project = Join-Path $PSScriptRoot '..\WaveEye.Api'
$secrets = dotnet user-secrets list --project $project
function Get-Secret([string]$key) {
  $line = $secrets | Where-Object { $_.StartsWith("$key = ") } | Select-Object -First 1
  if (-not $line) { throw "user-secrets에 $key 값이 없습니다. (작업자 계정 값이면 setup-worker-account.ps1을 먼저 실행)" }
  return $line.Substring("$key = ".Length).Trim()
}

# 백엔드 연결 문자열을 postgresql:// 주소로 바꾼다. $asWorker면 사용자·비밀번호를 작업자 계정으로 바꾼다.
function Get-DatabaseUrl([switch]$AsWorker) {
  $parts = @{}
  foreach ($part in (Get-Secret 'ConnectionStrings:Supabase').Split(';')) {
    $i = $part.IndexOf('=')
    if ($i -gt 0) { $parts[$part.Substring(0, $i).Trim().ToLower()] = $part.Substring($i + 1).Trim() }
  }
  $dbHost = if ($parts['host']) { $parts['host'] } else { $parts['server'] }
  $user = if ($parts['username']) { $parts['username'] } else { $parts['user id'] }
  $port = if ($parts['port']) { $parts['port'] } else { '5432' }
  $db = if ($parts['database']) { $parts['database'] } else { 'postgres' }
  $password = $parts['password']
  if (-not $dbHost -or -not $user -or -not $password) { throw '연결 문자열에서 Host/Username/Password를 찾지 못했습니다.' }
  if ($AsWorker) {
    # Supabase 접속 풀러(Session pooler)는 사용자 이름을 "역할.프로젝트ID" 형식으로 받는다 (postgres.abcd → waveeye_worker.abcd)
    $dot = $user.IndexOf('.')
    $user = if ($dot -gt 0) { 'waveeye_worker' + $user.Substring($dot) } else { 'waveeye_worker' }
    $password = Get-Secret 'Worker:DbPassword'
  }
  # 비밀번호에 @ : / 같은 글자가 있어도 주소가 깨지지 않게 인코딩한다
  return "postgresql://$([uri]::EscapeDataString($user)):$([uri]::EscapeDataString($password))@${dbHost}:$port/${db}?sslmode=require"
}

$value = switch ($Name) {
  'WorkerDatabaseUrl' { Get-DatabaseUrl -AsWorker }
  'WorkerEmail'       { Get-Secret 'Worker:Email' }
  'WorkerPassword'    { Get-Secret 'Worker:AuthPassword' }
  'DatabaseUrl'       { Get-DatabaseUrl }
  'ServiceRoleKey'    { Get-Secret 'Supabase:ServiceRoleKey' }
}

Set-Clipboard -Value $value
"$Name 값을 클립보드에 복사했습니다($($value.Length)자). Colab 보안 비밀에 붙여 넣은 뒤, 다른 것을 복사해 클립보드를 덮어쓰세요."

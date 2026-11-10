# 분석 작업자(Colab)에 넣을 비밀값을 화면에 표시하지 않고 클립보드로 복사한다.
#   .\copy-worker-secret.ps1 -Name DatabaseUrl      → Colab 보안 비밀 DATABASE_URL 에 붙여 넣기
#   .\copy-worker-secret.ps1 -Name ServiceRoleKey   → Colab 보안 비밀 SUPABASE_SERVICE_ROLE_KEY 에 붙여 넣기
# 값은 이 PC의 user-secrets(백엔드 개발용 비밀 저장소)에서 읽는다.
# DatabaseUrl은 백엔드용 연결 문자열(Host=...;Password=...)을 Python이 쓰는 주소 형식(postgresql://...)으로 바꾼 것이다.
param([Parameter(Mandatory)][ValidateSet('DatabaseUrl', 'ServiceRoleKey')][string]$Name)
$ErrorActionPreference = 'Stop'

$project = Join-Path $PSScriptRoot '..\WaveEye.Api'
$secrets = dotnet user-secrets list --project $project
function Get-Secret([string]$key) {
  $line = $secrets | Where-Object { $_.StartsWith("$key = ") } | Select-Object -First 1
  if (-not $line) { throw "user-secrets에 $key 값이 없습니다." }
  return $line.Substring("$key = ".Length).Trim()
}

if ($Name -eq 'ServiceRoleKey') {
  $value = Get-Secret 'Supabase:ServiceRoleKey'
} else {
  $parts = @{}
  foreach ($part in (Get-Secret 'ConnectionStrings:Supabase').Split(';')) {
    $i = $part.IndexOf('=')
    if ($i -gt 0) { $parts[$part.Substring(0, $i).Trim().ToLower()] = $part.Substring($i + 1).Trim() }
  }
  $dbHost = if ($parts['host']) { $parts['host'] } else { $parts['server'] }
  $user = if ($parts['username']) { $parts['username'] } else { $parts['user id'] }
  $port = if ($parts['port']) { $parts['port'] } else { '5432' }
  $db = if ($parts['database']) { $parts['database'] } else { 'postgres' }
  if (-not $dbHost -or -not $user -or -not $parts['password']) { throw '연결 문자열에서 Host/Username/Password를 찾지 못했습니다.' }
  # 비밀번호에 @ : / 같은 글자가 있어도 주소가 깨지지 않게 인코딩한다
  $value = "postgresql://$([uri]::EscapeDataString($user)):$([uri]::EscapeDataString($parts['password']))@${dbHost}:$port/${db}?sslmode=require"
}

Set-Clipboard -Value $value
"$Name 값을 클립보드에 복사했습니다($($value.Length)자). Colab 보안 비밀에 붙여 넣은 뒤, 다른 것을 복사해 클립보드를 덮어쓰세요."

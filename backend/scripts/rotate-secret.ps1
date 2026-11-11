# 새로 발급한 비밀값을 이 PC의 user-secrets에 반영한다. 값은 클립보드에서 읽고 화면에 출력하지 않는다.
#
#   .\rotate-secret.ps1 -Name SecretKey
#       Supabase 대시보드에서 새 비밀 키(sb_secret_...)를 만들어 "복사"한 직후에 실행.
#       → user-secrets Supabase:ServiceRoleKey 교체. 클립보드에는 키가 그대로 남아 있으니 Render에 붙여 넣는다.
#
#   .\rotate-secret.ps1 -Name DbPassword
#       Supabase 대시보드에서 DB 비밀번호를 재설정하고 새 비밀번호를 "복사"한 직후에 실행.
#       → 기존 연결 문자열의 Password만 바꿔 user-secrets ConnectionStrings:Supabase 교체.
#         Render에 넣을 "연결 문자열 전체"를 클립보드에 복사한다.
#
# Render 환경 변수 이름: 비밀 키 → Supabase__ServiceRoleKey, 연결 문자열 → ConnectionStrings__Supabase
param([Parameter(Mandatory)][ValidateSet('SecretKey', 'DbPassword')][string]$Name)
$ErrorActionPreference = 'Stop'

$project = Join-Path $PSScriptRoot '..\WaveEye.Api'
$value = (Get-Clipboard -Raw)
if ($null -eq $value) { throw '클립보드가 비어 있습니다. 대시보드에서 값을 복사한 뒤 다시 실행하세요.' }
$value = $value.Trim()

if ($Name -eq 'SecretKey') {
  if (-not $value.StartsWith('sb_secret_')) { throw '클립보드 값이 sb_secret_로 시작하지 않습니다. 새 비밀 키를 복사했는지 확인하세요.' }
  dotnet user-secrets set 'Supabase:ServiceRoleKey' $value --project $project | Out-Null
  "user-secrets의 Supabase:ServiceRoleKey를 새 키로 바꿨습니다($($value.Length)자)."
  "클립보드에 키가 남아 있습니다 → Render 환경 변수 Supabase__ServiceRoleKey에 붙여 넣고 저장하세요."
  return
}

# DbPassword
if ($value.Length -lt 12) { throw '클립보드 값이 너무 짧습니다. 새 DB 비밀번호를 복사했는지 확인하세요.' }
if ($value -match '[;"''\s]') { throw '비밀번호에 ; " '' 또는 공백이 있으면 연결 문자열이 깨집니다. 대시보드의 Generate로 다시 만들어 주세요.' }
$line = dotnet user-secrets list --project $project | Where-Object { $_.StartsWith('ConnectionStrings:Supabase = ') } | Select-Object -First 1
if (-not $line) { throw 'user-secrets에 ConnectionStrings:Supabase가 없습니다.' }
$old = $line.Substring('ConnectionStrings:Supabase = '.Length).Trim()
if ($old -notmatch '(?i)(^|;)\s*Password=') { throw '기존 연결 문자열에서 Password 항목을 찾지 못했습니다.' }
# Password=... 부분만 바꾼다 (Host·Username 등은 그대로)
$new = [regex]::Replace($old, '(?i)(^|;)(\s*)Password=[^;]*', { param($m) "$($m.Groups[1].Value)$($m.Groups[2].Value)Password=$value" })
dotnet user-secrets set 'ConnectionStrings:Supabase' $new --project $project | Out-Null
Set-Clipboard -Value $new
"user-secrets의 ConnectionStrings:Supabase 비밀번호를 바꿨습니다."
"Render에 넣을 연결 문자열 전체를 클립보드에 복사했습니다 → 환경 변수 ConnectionStrings__Supabase에 붙여 넣고 저장하세요."
"붙여 넣은 뒤에는 다른 글자를 복사해 클립보드를 덮어쓰세요."

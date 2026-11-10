# WaveEye 백엔드

ASP.NET Core Web API (.NET 10) + Supabase (PostgreSQL, Auth, Storage)

- API 명세(앱 개발용): [`docs/백엔드_API_명세.md`](../docs/백엔드_API_명세.md)
- 분석 작업자(AI) 연동: [`docs/작업자_연동_가이드.md`](../docs/작업자_연동_가이드.md)
- DB 스키마 정본: [`docs/DB설계_v2/Supabase/WaveEye_DB_v2_Supabase.sql`](../docs/DB설계_v2/Supabase/WaveEye_DB_v2_Supabase.sql)

## 1. 처음 설정 (팀원 PC)

1. **.NET 10 SDK** 설치: `winget install Microsoft.DotNet.SDK.10` 후 터미널을 다시 열고 `dotnet --version`으로 확인합니다.
2. **비밀값 입력**: 값은 백엔드 담당에게 1:1로 받습니다. Git, 단톡방, 공개 문서에 올리지 마세요.
   ```powershell
   cd backend\WaveEye.Api
   dotnet user-secrets set "ConnectionStrings:Supabase" "Host=aws-0-ap-northeast-2.pooler.supabase.com;Port=5432;Database=postgres;Username=postgres.zmxggaqtbqensvzjoflm;Password=<DB 비밀번호>;SSL Mode=Require;Maximum Pool Size=5"
   # 선택: 영상 삭제·회원 탈퇴 기능을 쓸 때만
   dotnet user-secrets set "Supabase:ServiceRoleKey" "<sb_secret_... 키>"
   ```
   user-secrets는 저장소 밖(`%APPDATA%\Microsoft\UserSecrets`)에 저장되어 Git에 올라가지 않습니다.
3. **.http 테스트용 값**: `WaveEye.Api/.env.example`을 복사해 `WaveEye.Api/.env`를 만들고 publishable key와 본인 테스트 계정을 채웁니다. 테스트 계정은 대시보드 → Authentication → Users → Add user로 만듭니다.
4. **여러 명이 같은 DB로 개발할 때**: 영상 정리 작업은 한 사람만 켜는 것을 권합니다. 여러 명이 켜도 오류는 나지 않습니다. 끌 사람은 자기 PC에서만 아래를 실행합니다(Git에 올라가지 않는 설정).
   ```powershell
   dotnet user-secrets set "Cleanup:Enabled" "false"
   ```

## 2. 실행

```powershell
cd backend
dotnet build WaveEye.Backend.slnx
dotnet run --project WaveEye.Api --launch-profile http   # http://localhost:5268
```
- 확인: `GET http://localhost:5268/health` → `{"status":"Healthy"}`
- OpenAPI 문서(개발 환경만): `http://localhost:5268/openapi/v1.json`
- API 직접 호출: VS Code **REST Client** 확장 설치 → `WaveEye.Api/WaveEye.Api.http`에서 `Send Request`

**전체 흐름 한 번에 점검** (서버를 켠 상태에서 다른 터미널로)
```powershell
cd backend
powershell -ExecutionPolicy Bypass -File .\scripts\smoke-test.ps1                   # 18개 항목
powershell -ExecutionPolicy Bypass -File .\scripts\smoke-test.ps1 -WithFakeResult   # 분석 결과까지 (중간에 SQL 1번 실행)
powershell -ExecutionPolicy Bypass -File .\scripts\smoke-test.ps1 -BaseUrl https://waveeye-api.onrender.com   # 배포 서버 점검
```

**자동 테스트** (서버·DB 없이 업무 규칙 확인, 1초 이내)
```powershell
cd backend
dotnet test WaveEye.Backend.slnx      # 통과! - 실패: 0 이면 정상
```
PR을 올리면 GitHub Actions(`.github/workflows/backend-ci.yml`)가 빌드·테스트·Docker 이미지 빌드를 자동으로 확인합니다. PR 화면에 ❌가 뜨면 main에 합치지 마세요(합치면 바로 배포됩니다).

**자주 나는 문제**
| 증상 | 원인 / 해결 |
|---|---|
| 시작하자마자 `ConnectionStrings:Supabase 설정이 비어 있습니다` | 1-2단계 user-secrets 입력 |
| `애플리케이션 제어 정책에서 이 파일을 차단했습니다` (0x800711C7) | Windows 스마트 앱 컨트롤 끄기 |
| 빌드 시 MSB3027 (파일 잠김) | 실행 중인 서버를 끄고 빌드 |
| `/health`가 503 | 연결 문자열 오류, DB 비밀번호 재설정 여부 확인 |
| upload-complete가 503 `ANALYSIS_UNAVAILABLE` | 활성 모델 없음 → `sql/2026-11-10_models_pos_chest_of.sql` 실행 (실제 모델 활성화) |

## 3. 구조

```
WaveEye.Api/
  Controllers/    HTTP 입출력만 (요청 → 서비스 호출 → 응답)
  Services/       업무 규칙 (동의 확인, 한도, 검증, 탈퇴 순서)
  Repositories/   SQL (Npgsql + Dapper, 트랜잭션)
  Clients/        Supabase 관리 API (Storage 삭제, Auth 사용자 삭제)
  Background/     주기 작업 (VideoCleanupWorker: 영상 삭제·방치 업로드 정리)
  Models/         Dtos(요청·응답), Entities(DB 행), 상태 상수
  Options/        appsettings 설정 클래스
  Auth/, Errors/  토큰 claim 도우미, 오류 응답 형식
sql/              DB에 직접 실행하는 SQL (SQL Editor에서 "새 쿼리 창"으로)
WaveEye.Api.Tests/  자동 테스트 (xUnit, DB 없이 검증 규칙 확인)
scripts/          smoke-test.ps1 (실제 서버 대상 전체 흐름 점검)
```

## 4. 설계 원칙 (코드 수정 시 지킬 것)

- **사용자 ID는 항상 토큰에서**(`User.GetUserId()`)만 꺼냅니다. 요청 본문의 user_id는 믿지 않습니다.
- 백엔드는 `postgres` 계정이라 **RLS를 거치지 않습니다** → 사용자 데이터 SQL에는 반드시 `WHERE user_id = @UserId`를 넣습니다.
- 여러 테이블을 함께 바꾸는 작업은 **한 트랜잭션**으로 묶습니다.
- 오류는 `ApiException`(고정 `code`)으로 던집니다. DB 오류 상세와 비밀값은 응답이나 로그에 넣지 않습니다.
- DB 스키마를 바꾸면 `sql/`에 적용 스크립트를 추가하고, 스키마 정본 SQL과 명세서(docx/xlsx)도 함께 고칩니다.

## 5. SQL 파일 (`sql/`)

| 파일 | 용도 | 상태 |
|---|---|---|
| `2026-11-06_worker_functions.sql` | 작업자 전용 DB 함수 4개 | 적용됨 |
| `2026-11-10_models_pos_chest_of.sql` | 실제 분석 모델 등록 (HR POS, RR CHEST_OF_MEDIAN), 임시 모델 끄기 | 적용됨 (2026-11-10) |
| `dev_seed_model_versions.sql` | 개발용 임시 활성 모델 | 적용됐었음 (지금은 위 SQL로 꺼짐) |
| `dev_fake_result.sql` | 가장 최근 대기 작업에 가짜 결과 넣기 (작업자 흉내) | 테스트할 때만 |
| `dev_demo_data.sql` | 계정 하나에 지난 14일치 "분석 완료" 측정 넣기 (앱 기록·추세·리포트 화면용). 맨 위 이메일만 바꿔서 실행 | 테스트 계정에 넣었다가 지움 (2026-11-10) |
| `dev_demo_data_clear.sql` | 위 데모 데이터만 지우기 (`capture_info.demo = true`) | 2026-11-10 실행함 (데모 21건 삭제) |

## 6. 배포할 때

단계별 방법은 [`DEPLOY.md`](DEPLOY.md)를 봅니다(Render, Dockerfile 준비됨).

- 비밀값은 **환경 변수**로 넣습니다. 이름의 `:`는 `__`(밑줄 2개)로 바꿉니다.
  - `ConnectionStrings__Supabase`, `Supabase__ServiceRoleKey`, `Kakao__AdminKey`(카카오 연결 끊기용, 없으면 탈퇴는 되고 연결 끊기만 건너뜀)
  - `ASPNETCORE_ENVIRONMENT=Production` (OpenAPI 문서가 꺼짐)
- 서버를 여러 대 띄우면 영상 정리 작업도 여러 개가 돕니다. 삭제는 여러 번 해도 안전하지만, 한 대에서만 `Cleanup__Enabled=true`로 두는 것을 권합니다.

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
   # 선택: 주변 병원·약국 찾기(/places/nearby)를 쓸 때만. 공공데이터포털 "일반 인증키(Decoding)". 없으면 그 API만 503
   dotnet user-secrets set "PublicData:ServiceKey" "<공공데이터 인증키>"
   # 선택: 앱 지도 탭이 카카오 지도를 그릴 JavaScript 키(GET /places/config). 없으면 그 API만 503
   dotnet user-secrets set "Kakao:JavaScriptKey" "<카카오 JavaScript 키>"
   # 선택: AI 리포트 해설(POST /reports/ai-summary)용 Claude API 키. 없으면 그 API만 503
   dotnet user-secrets set "Anthropic:ApiKey" "<Claude API 키>"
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
powershell -ExecutionPolicy Bypass -File .\scripts\smoke-test.ps1                   # 21개 항목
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
  wwwroot/admin/  운영 현황 화면 (HTML·CSS·JS 파일 그대로 내려줌, 숫자는 /admin/overview가 줌)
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
| `2026-11-13_models_engine_0_2.sql` | 엔진 변경(PR #28: 얼굴 검출, 호흡 대역 0.12Hz·1/f 가중)에 맞춰 모델 버전 engine-0.2 켜기, engine-0.1 끄기. **분석 서버 정지 → 실행 → 노트북 1번 셀부터 다시 시작** | 적용됨 (2026-11-13) |
| `dev_seed_model_versions.sql` | 개발용 임시 활성 모델 | 적용됐었음 (지금은 위 SQL로 꺼짐) |
| `dev_fake_result.sql` | 가장 최근 대기 작업에 가짜 결과 넣기 (작업자 흉내) | 테스트할 때만 |
| `dev_demo_data.sql` | 계정 하나에 지난 14일치 "분석 완료" 측정 넣기 (앱 기록·추세·리포트 화면용). 맨 위 이메일만 바꿔서 실행 | 테스트 계정에 넣었다가 지움 (2026-11-10) |
| `dev_demo_data_clear.sql` | 위 데모 데이터만 지우기 (`capture_info.demo = true`) | 2026-11-10 실행함 (데모 21건 삭제) |
| `2026-11-13_models_ondevice_0_2.sql` | 휴대폰 분석 모델 `ONDEVICE_POS_CHEST_OF` · `analysis-0.2`(심박 POS + 호흡 OpenCV Farneback, engine-0.2와 같은 계산) 등록, **비활성**(결과 저장 API가 이름으로 찾음) | 적용됨 (2026-11-13) |
| `2026-11-13_device_result.sql` | 휴대폰 분석 결과 저장 준비: 영상 상태 `NONE`(영상 없음) 추가, 영상 경로 NULL 허용(NONE일 때만), 휴대폰 분석 모델(`ONDEVICE_POS`, 비활성) 등록 | 적용됨 (2026-11-13) |
| `ops_overview.sql` | **운영 현황 조회** (읽기 전용): 측정 수, 분석 서버 상태, 실패·보류 이유, 기기별 결과 | 필요할 때마다 실행 |

### 운영 현황 보기 (`ops_overview.sql`)

시스템이 잘 돌아가는지 한 번에 확인하는 조회입니다. 데이터를 바꾸지 않고, 이메일이나 개별 측정값은 나오지 않습니다.

1. Supabase 대시보드 → **SQL Editor** → 새 쿼리 창에 파일 전체를 붙여 넣고 **Run**
2. 창 이름을 "운영 현황"으로 저장해 두면 다음부터는 열어서 Run만 누르면 됩니다.
3. 기간은 맨 위의 `SELECT 1 AS days`에서 숫자만 바꿉니다(1 = 오늘, 7 = 최근 7일, 한국 시간).

결과는 표 하나로 나옵니다: ① 요약 ② 분석 서버(지금) ③ 분석 실패 이유 ④ 값을 내지 못한 구간 ⑤ 기기별 ⑥ 영상 정리.
**실제 앱에서 온 측정만 셉니다.** 앱은 `capture_info.appVersion`에 버전 번호(예: `0.3.1`)를 보내고, 점검 스크립트(`smoke-test`)·`.http` 파일(`http-test`)·데모 데이터(`demo-seed`) 같은 시험 측정은 글자 이름을 쓰기 때문에 저절로 빠집니다. 시험용 측정을 새로 만들 때도 `appVersion`은 숫자로 시작하지 않는 이름을 쓰세요.
②의 상태가 "⚠ 꺼져 있는 것 같음"이면 Colab에서 `ai/영상_분석_서버.ipynb`를 실행합니다.
**휴대폰 분석과 서버 분석을 나눠 봅니다**(2026-11-16). ①에 방식별 줄(측정·완료·실패·유효 비율·평균 처리 시간)이 있고, "서버 분석 평균 시간"과 ②의 "마지막으로 분석을 끝낸 때"는 서버 분석만 셉니다(휴대폰 분석은 분석 서버를 거치지 않고, 계산이 0.1초도 안 걸려 섞으면 Colab 상태를 알 수 없음). 휴대폰 분석 측정은 영상 상태 `NONE`으로 구분합니다.

화면에는 쉬운 말로 나오고, 원래 코드는 "설명" 칸에 함께 적혀 있습니다(로그·DB와 맞춰 볼 때 사용).

| 쉬운 말 | 코드 | 뜻 |
|---|---|---|
| 분석 서버 | 작업자(worker) | Colab에서 실행하는 영상 분석 프로그램 |
| 분석 대기 / 분석 중 / 분석 완료 / 분석 실패 | `UPLOADED` / `ANALYZING` / `COMPLETED` / `FAILED` | 측정의 진행 상태 |
| 휴대폰 분석 / 서버 분석 | `DEVICE`(영상 상태 `NONE`) / `SERVER` | 휴대폰이 계산해 결과만 보냄 / 영상을 올려 분석 서버가 분석 |
| 영상 올리기 전 / 결과 저장 전 | `CREATED` | 서버 분석은 영상을, 휴대폰 분석은 결과를 아직 보내지 않음 |
| 값을 내지 못한 구간 | 보류(`HOLD`) | 구간 3개 중 믿을 만하지 않아 값을 버린 구간 |
| 얼굴 인식 부족 | `ROI_LOST` | 구간의 절반 넘게 얼굴을 찾지 못함 |
| 신호가 약함 | `LOW_PERIODICITY` | 규칙적인 박동·호흡 리듬이 뚜렷하지 않음 |
| 값이 범위를 벗어남 | `OUT_OF_RANGE` | 심박 40~180, 호흡 8~28 밖의 값 |
| 얼굴을 찾지 못함 | `NO_FACE` | 영상 전체에서 얼굴이 한 번도 잡히지 않음 |
| 영상을 열 수 없음 / 영상이 너무 짧음 | `VIDEO_UNREADABLE` / `VIDEO_TOO_SHORT` | 파일 문제 |
| 분석 프로그램 오류 | `ANALYSIS_ERROR` | 분석 서버의 프로그램·설치 문제 |
| 영상 내려받기 실패 / 영상 파일이 없음 | `DOWNLOAD_FAILED` / `VIDEO_NOT_FOUND` | 분석 서버가 영상을 받지 못함 |
| 분석이 끝나지 않고 멈춤 | `LEASE_EXPIRED` | 3번 시도하는 동안 매번 도중에 끊김 |
| 영상을 올리지 않음 / 휴대폰 분석 결과가 오지 않음 | `NO_UPLOAD` / `NO_DEVICE_RESULT` | 24시간 동안 영상(서버 분석)·결과(휴대폰 분석)가 오지 않아 실패 처리됨 |

### 운영 현황 화면 (`/admin/`)

위 조회와 같은 숫자에 몇 가지를 더해 **브라우저 화면**으로 봅니다(개발팀 전용). SQL Editor에 들어갈 필요가 없고, 30초마다 스스로 새로 고칩니다.

- 주소: 배포 서버 `https://waveeye-api.onrender.com/admin/` · 내 PC `http://localhost:5268/admin/`
- 로그인: **관리자로 등록된 계정**의 이메일·비밀번호(앱 로그인과 같은 Supabase 계정). 카카오 로그인은 이 화면에서 지원하지 않습니다.
- 기간: 오늘 / 최근 7일 / 최근 30일 (한국 시간)
- 화면 순서: 서버 프로그램 줄 → 측정 요약(측정한 사람 수·메모를 남긴 측정 포함) → **최근 측정 10건**(측정 메모 칸 포함) → **측정 메모**(남긴 비율, 태그·컨디션별 개수) → 값이 나온 비율 → 실패·보류 이유 → 기기별 → **AI 리포트 해설**
- 서버 분석(예비 기능)의 분석 서버 상태·영상 정리·분석 방식별 표는 화면에 보여 주지 않습니다(응답 `analysisServer`·`videos`·`modes`에는 남아 있음). 필요하면 `sql/ops_overview.sql`로 봅니다.
- **서버 프로그램 줄**: 지금 응답하는 서버의 커밋(GitHub 링크)·시작 시각·AI 해설 지시문 버전. 병합한 뒤 이 커밋이 GitHub `main`의 최신 커밋과 다르면 배포가 안 된 것입니다. 커밋은 Render가 넣어 주는 `RENDER_GIT_COMMIT`, 내 PC에서는 빌드 버전 정보에서 읽습니다.
- **최근 측정**: 기간 안의 최신 10건(측정 시각·상태·방식·기기·앱 버전·심박·호흡·유효 구간·계산 시간). 직전 새로 고침 뒤에 들어온 측정은 잠시 노란색으로 칠해집니다. 사용자가 지운 측정은 값을 숨깁니다.
- **AI 리포트 해설**: 오늘 새로 만든 해설 수(하루 전체 한도와 비교), 기간 안 Claude 해설/기본 문구 수, 만든 사람 수, 지시문 버전별 수. 해설 글은 나오지 않습니다.
- 나오지 않는 것: 이메일·사용자 ID처럼 누가 측정했는지 알 수 있는 정보, AI 해설 내용.

**관리자 등록 방법**

1. 등록할 계정으로 `/admin/`에 로그인합니다. 아직 관리자가 아니면 "볼 수 있는 계정이 아닙니다" 화면에 **사용자 ID**가 나옵니다 → `사용자 ID 복사`.
2. 그 값을 서버 설정 `Admin:UserIds`에 넣습니다. 여러 명이면 쉼표로 구분합니다.
   - 배포 서버: Render → Environment → `Admin__UserIds` (저장하면 자동으로 다시 시작)
   - 내 PC: `dotnet user-secrets set "Admin:UserIds" "<사용자 ID>"` (`WaveEye.Api` 폴더에서) 후 서버를 다시 실행
3. 화면에서 `다른 계정으로 로그인` → 다시 로그인하면 현황이 보입니다.

목록이 비어 있으면 아무도 볼 수 없습니다(설정을 빠뜨려도 열리지 않게 한 기본값). `appsettings.json`에는 넣지 않습니다.

**어떻게 동작하나**

| 단계 | 하는 일 |
|---|---|
| 화면 파일 | `WaveEye.Api/wwwroot/admin/`의 `index.html`·`admin.css`·`admin.js`. 데이터는 들어 있지 않아 누구나 열 수 있음 |
| `GET /admin/config` | 화면이 로그인에 쓰는 공개 정보(Supabase 주소, 공개용 키 `sb_publishable_`). 비밀 키는 절대 내보내지 않음 |
| 로그인 | 화면이 Supabase에 직접 로그인해 토큰을 받음(비밀번호는 우리 서버를 거치지 않음) |
| `GET /admin/overview?days=1~31` | 토큰 확인(없으면 401) → 관리자 목록 확인(없으면 403 `ADMIN_ONLY`) → 숫자 응답 |

쉬운 말 대응표는 `Models/OpsLabels.cs`에 있고 `sql/ops_overview.sql`과 내용이 같아야 합니다(새 코드가 생기면 두 곳 모두 추가. 표에 없는 코드는 화면에 코드 그대로 나옵니다).

## 6. 배포할 때

단계별 방법은 [`DEPLOY.md`](DEPLOY.md)를 봅니다(Render, Dockerfile 준비됨).

- 비밀값은 **환경 변수**로 넣습니다. 이름의 `:`는 `__`(밑줄 2개)로 바꿉니다.
  - `ConnectionStrings__Supabase`, `Supabase__ServiceRoleKey`, `Kakao__AdminKey`(카카오 연결 끊기용, 없으면 탈퇴는 되고 연결 끊기만 건너뜀), `PublicData__ServiceKey`(주변 병원·약국 찾기용, 없으면 그 API만 503), `Kakao__JavaScriptKey`(지도 탭의 카카오 지도 키, 없으면 `/places/config`만 503), `Anthropic__ApiKey`(AI 리포트 해설용 Claude API 키, 없으면 `/reports/ai-summary`만 503)
  - `ASPNETCORE_ENVIRONMENT=Production` (OpenAPI 문서가 꺼짐)
- 서버를 여러 대 띄우면 영상 정리 작업도 여러 개가 돕니다. 삭제는 여러 번 해도 안전하지만, 한 대에서만 `Cleanup__Enabled=true`로 두는 것을 권합니다.

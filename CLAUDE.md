# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## 프로젝트 개요

WaveEye는 스마트폰 RGB 영상으로 심박수(HR)와 호흡수(RR)를 추정하는 앱이다(rPPG). 모노레포 구성:

- `app/` — .NET MAUI (Android) 클라이언트
- `backend/` — ASP.NET Core Web API (**사용자 담당 영역**)
- `ai/` — Python 분석 엔진 (rPPG, 호흡 추정)
- `docs/` — 기획서, 요구사항 정의서, DB 설계

현재(2026-11-10) `backend/`는 기능 구현 완료·Render 배포 완료(`https://waveeye-api.onrender.com`), `app/`은 서버 연동 완료(실기기 확인), `ai/`는 분석 엔진(`ai/engine/analyze.py`, POS HR + 가슴 optical flow RR)과 작업자(`ai/worker/worker.py`)가 있고 Colab에서 실행한다(앱 촬영 → 서버 → Colab 분석 → 앱 결과 화면까지 실기기 확인, 실제 분석 모델 DB 등록 완료). 발표·시연은 2026-12-16.

## 백엔드 명령

.NET 10 SDK(LTS) 사용. 솔루션은 `backend/WaveEye.Backend.slnx`, API 프로젝트는 `backend/WaveEye.Api/`(컨트롤러 방식, `--use-controllers`로 생성).

```powershell
cd backend
dotnet build WaveEye.Backend.slnx                              # 빌드
dotnet run --project WaveEye.Api --launch-profile http         # 실행 → http://localhost:5268
# 개발 환경에서 OpenAPI 문서: http://localhost:5268/openapi/v1.json
```

API를 직접 호출해 볼 때는 `WaveEye.Api/WaveEye.Api.http` 파일을 쓴다(`GET /health`: DB 정상 200 / 실패 503, `GET /me`: 토큰 검증 확인용).

- **자동 테스트**: `dotnet test WaveEye.Backend.slnx` (`WaveEye.Api.Tests`, xUnit, 142개, DB 불필요). 입력 검사·영상 메타데이터·동의 규칙·키 헤더를 확인한다. 저장소(Repository)는 구체 클래스라 목(mock) 없이 `null!`로 넘기고, DB에 가기 전에 막히는 검사만 테스트한다. 테스트용으로 `MeasurementService.ValidateMetadata`는 `internal`, API csproj에 `InternalsVisibleTo`. Measurement 설정은 실제 `appsettings.json`을 읽어 확인한다(팀 결정값이 바뀌면 테스트 실패).
- **CI**: `.github/workflows/backend-ci.yml` — backend 변경 PR·main push 시 restore/build(Release)/test + `docker build -f backend/Dockerfile backend`. 비밀값 사용 안 함.
- **전체 흐름 점검**: `scripts/smoke-test.ps1 [-BaseUrl <주소>] [-WithFakeResult]` (실제 서버·DB 대상 31개 항목, 휴대폰 분석 흐름 포함).

## 백엔드 구조와 결정 사항

- **DB 접근은 Npgsql + Dapper**(직접 SQL). EF Core는 쓰지 않는다. SQL 파일이 스키마 정본이고, 트랜잭션·`claim_next_job`·`FOR UPDATE SKIP LOCKED`를 SQL로 직접 다루기 위해서다. `NpgsqlDataSource`는 `Program.cs`에서 `AddNpgsqlDataSource`로 싱글턴 등록. `DefaultTypeMap.MatchNamesWithUnderscores = true`로 snake_case 컬럼 ↔ PascalCase 속성을 매핑한다.
- **DB 연결은 Supabase Session pooler(포트 5432)로 `postgres` 계정에 직접 접속**한다(테이블 소유자라 RLS 우회). Direct connection은 IPv6 전용이라 쓰지 않고, Transaction pooler(6543)는 prepared statement 제약으로 쓰지 않는다. `service_role` 키(`Supabase:ServiceRoleKey`)는 DB가 아니라 Storage·Auth 관리 HTTP API용이다.
- **비밀값은 user-secrets**(개발) / 환경 변수(배포, 예: `ConnectionStrings__Supabase`)로만 넣는다. `appsettings.json`에는 빈 자리만 둔다. 키: `ConnectionStrings:Supabase`, `Supabase:Url`, `Supabase:ServiceRoleKey`(사용자 PC에 `sb_secret_` 형식으로 입력됨, 2026-11-06). 연결 문자열이 비어 있으면 앱이 시작 시 예외로 멈춘다.
- **폴더 구조**(`WaveEye.Api/`): `Controllers/`(HTTP만) → `Services/`(업무 규칙: 동의 확인, 한도 검사 등) → `Repositories/`(Dapper SQL, 트랜잭션). `Models/Dtos/`(요청·응답), `Models/Entities/`(테이블 행), `Options/`(설정 클래스), `Auth/`(인증 도우미), `Clients/`(Supabase Storage·Auth 관리 HTTP API, `SupabaseKeyHeaders`가 키 형식별 헤더 처리: `sb_secret_`은 apikey만, JWT는 apikey+Bearer), `Background/`(BackgroundService). 업무 규칙이 없는 기능(예: health)은 Service를 건너뛴다. 빈 폴더는 필요할 때 만든다.
- DB 오류 상세는 로그에만 남기고 응답에는 넣지 않는다.
- **인증**: 앱이 Supabase Auth로 로그인해 받은 access token을 `Authorization: Bearer`로 보내면, 백엔드가 JwtBearer로 검증한다. 이 프로젝트는 비대칭 키(ES256)로 서명하므로 비밀 키 없이 `Authority = {Supabase:Url}/auth/v1`의 OIDC discovery → JWKS로 검증한다(issuer = 같은 주소, audience = `authenticated`). `MapInboundClaims = false`라 claim 이름은 `sub`·`email`·`role` 그대로다.
- **기본 정책은 "로그인 필수"**(FallbackPolicy). 공개 API에만 `[AllowAnonymous]`를 붙인다(현재 `/health`, OpenAPI 문서). `/health`는 GET·HEAD 둘 다 받는다(UptimeRobot 무료 플랜이 HEAD로 확인함. 매핑되지 않은 메서드는 엔드포인트가 없어 FallbackPolicy로 401이 나가므로, 405가 아니라 401이 보이면 메서드 매핑부터 의심할 것). 사용자 ID는 `User.GetUserId()`(`Auth/ClaimsPrincipalExtensions.cs`, `sub` = `auth.users.id` = DB `user_id`)로 얻고, 소유권 검사는 항상 이 값으로 한다. 요청 본문으로 받은 user_id는 신뢰하지 않는다.
- **구현된 API**(앱용 명세는 `docs/백엔드_API_명세.md`, 팀원 설정은 `backend/README.md`): `/health`, `GET /me`, `DELETE /me`(회원 탈퇴), 동의(`GET /consents`, `POST /consents`, `POST /consents/{purpose}/withdraw`), 측정(`POST /measurements`, `GET /measurements`, `GET /measurements/{id}`, `GET /measurements/{id}/result`, `POST /measurements/{id}/upload-complete`, `POST /measurements/{id}/device-result`, `DELETE /measurements/{id}`).
- **목록**은 커서 방식(`?limit=1~50&before=<이전 응답의 nextBefore>`, `created_at DESC`, limit+1개를 읽어 다음 페이지 판단). HR·RR 평균은 SUCCEEDED인 SERVICE 작업의 요약에서 LEFT JOIN. **결과 조회**는 항상 200이고 `status`가 COMPLETED이며 SERVICE 작업이 SUCCEEDED일 때만 `hr`·`rr`(요약 + 구간)을 채운다. FAILED면 작업의 `error_code`를 `failureCode`로 준다. **삭제**는 소프트 삭제(`deleted_at`)이며 같은 트랜잭션에서 QUEUED 작업을 FAILED(`MEASUREMENT_DELETED`)로 바꾼다. 영상 파일은 정리 작업이 지운다.
- **영상 정리**(`Background/VideoCleanupWorker`, `Cleanup` 설정, 기본 60초 주기): ① 24시간 넘게 CREATED인 측정 → FAILED ② 삭제 대상(삭제된 측정 / COMPLETED·FAILED이면서 보관 동의가 없거나 철회됨, 단 QUEUED·RUNNING 작업이 남아 있으면 대기 / 방치돼 FAILED된 PENDING)을 Storage API(`DELETE /storage/v1/object/{bucket}` + `prefixes`, 없는 파일은 무시)로 지우고 `video_status`를 DELETED, 실패 시 DELETE_FAILED(다음 주기 재시도). DEV_RETENTION 철회 시 영상 삭제도 이 작업이 처리한다. service_role 키가 없으면 경고만 남기고 꺼진다(서버는 정상 동작). 팀원 PC는 user-secrets `Cleanup:Enabled=false`로 끌 수 있다.
- **회원 탈퇴**(`DELETE /me`, `AccountService`): 사용자 폴더의 Storage 파일 전부 삭제(`storage.objects` 조회) → Auth 관리 API로 사용자 삭제 → FK CASCADE로 DB 데이터 삭제. 순서를 바꾸지 말 것(영상 삭제 실패 시 계정이 남아 재시도 가능). 탈퇴 후 옛 토큰으로 user_id FK 위반(23503)이 나면 `ApiExceptionHandler`가 401 `ACCOUNT_NOT_FOUND`로 바꾼다. 카카오 가입자는 탈퇴가 끝난 뒤 카카오 연결 끊기(`KakaoUnlinkClient`, 키 `Kakao:AdminKey` / Render 환경 변수 `Kakao__AdminKey`, 2026-11-10 재발급)를 하며, 실패해도 탈퇴는 완료로 본다. Supabase는 같은 이메일의 카카오·이메일 가입을 한 계정으로 합치므로, 탈퇴하면 같은 이메일의 다른 로그인 수단도 함께 사라진다.
- Supabase는 `sb_secret_` 키를 브라우저 같은 User-Agent(예: PowerShell `Invoke-RestMethod` 기본값)로 보내면 "Forbidden use of secret API key in browser"로 거부한다(키 유출이 아님). 스크립트로 관리 API를 테스트할 때는 `-UserAgent`를 지정한다. 백엔드 HttpClient는 문제없다.
- 개발용 SQL(`backend/sql/`, SQL Editor 새 창에서 실행): `dev_seed_model_versions.sql`(임시 활성 모델), `dev_fake_result.sql`(가장 최근 QUEUED 작업에 가짜 결과를 넣고 COMPLETED로 만듦, 작업자 흉내), `dev_demo_data.sql`(이메일 지정 계정에 14일치 COMPLETED 측정, `capture_info.demo=true`, video_status DELETED), `dev_demo_data_clear.sql`(demo 표시만 삭제). 2026-11-09 .env 테스트 계정에 넣었던 21건은 2026-11-10 사용자 결정으로 삭제함(현재 데모 데이터 없음).
- **운영 현황 조회**(2026-11-11, `backend/sql/ops_overview.sql`, 읽기 전용): SQL Editor에서 실행하면 표 하나로 ① 요약 ② 분석 서버 상태(대기 3분 넘으면 "꺼져 있는 것 같음") ③ 실패 이유 ④ 값을 내지 못한 구간 ⑤ 기기별 ⑥ 영상 정리가 나온다. 기간은 맨 위 `days`. **사용자 요청으로 화면 용어는 쉬운 말**을 쓴다(작업자 → 분석 서버, `ROI_LOST` → 얼굴 인식 부족, `LOW_PERIODICITY` → 신호가 약함, `OUT_OF_RANGE` → 값이 범위를 벗어남 등, 대응표는 `backend/README.md`). 원래 코드는 설명 칸에 병기. 분석 전에 사용자가 지운 측정은 실패와 따로 센다. 관리자 API + 웹 페이지(B안)는 아직 안 만듦.
- DB 명세서(docx/xlsx)에 작업자 함수 4개 반영 완료(2026-11-09): docx 2장 개정 표·7장 권한 표·9장 설계 규칙, xlsx `RLS·Storage 설정`·`변경 내역`·`개요`. 이 PC에는 Python·LibreOffice·Office가 없어 Node로 XML을 직접 편집했다(기존 행·문단 복제 후 글자만 교체). **작업자 전용 계정도 반영 완료(2026-11-11)**: docx 개정일·2장 개정 표·7장 설명과 권한 표(Storage 행 추가)·8장 NFR-04·9장 설계 규칙, xlsx `개요`·`접근 통제`·`요구사항 추적`·`변경 내역`·`RLS·Storage 설정`. 화면 확인은 Docker 이미지 `waveeye-worker-test` 안에서 `apt-get install libreoffice-writer libreoffice-calc fonts-nanum poppler-utils` 후 PDF로 변환해 볼 수 있다(openpyxl·python-docx로 열리는지도 확인).
- 사용자 PC의 user-secrets에 `Cleanup:Enabled=false`(2026-11-09, 영상 정리는 Render 서버가 담당).
- **업로드 흐름**: 백엔드는 업로드 경로만 발급하고, 앱이 **사용자 본인 토큰으로 Supabase Storage에 직접 업로드**한다(Storage 정책 `video_insert_own`이 본인 폴더만 허용). 서명 URL·service_role 키는 쓰지 않는다. 업로드 확인은 백엔드가 DB 직접 연결로 `storage.objects`(크기·mimetype·`owner_id`)를 조회해 검증한다. 영상 디코딩 가능 여부는 분석 작업자가 확인한다.
- **오류 응답**: 서비스에서 `ApiException`(`Errors/`)을 던지면 `ApiExceptionHandler`가 ProblemDetails `{ status, title, detail, code }`로 바꾼다. `code`는 앱이 분기하는 고정 문자열(예: `CONSENT_REQUIRED`, `VIDEO_NOT_UPLOADED`).
- **요청 횟수 제한**(2026-11-11, `RateLimiting/RateLimitSetup.cs`, 설정 `RateLimit`): ASP.NET Core Rate Limiting 전역 고정 창 1분. 로그인 요청은 `sub`별 120회, 비로그인은 IP별 30회(`UseForwardedHeaders`가 Render 뒤 실제 IP로 바꿔 둠), 넘으면 429 `RATE_LIMITED` + `Retry-After`(같은 ProblemDetails 형식). `UseRateLimiter`는 `UseAuthentication` 뒤·`UseAuthorization` 앞(사용자별로 세려고). `/health`는 `[DisableRateLimiting]`. 로그에는 IP를 남기지 않는다. 테스트 `RateLimitTests`(7개, 실제 appsettings 값 확인 포함). 로컬 확인 시 `RateLimit__AnonymousPermitPerMinute=5`로 낮춰 6번째에 429 확인함. 로컬 시험 서버를 끌 때 Windows PowerShell 5.1의 `Get-Process`에는 `CommandLine`이 없으므로 `Get-CimInstance Win32_Process`로 찾아야 한다(안 그러면 옛 서버가 포트를 잡고 있어 새 서버가 시작 실패).
- **측정 한도·영상 검증 기준**은 `appsettings.json`의 `Measurement` 섹션(`MeasurementOptions`). 팀 결정(2026-11-09): 촬영 30초(25~35 허용, 처음 60초에서 업로드 용량 때문에 변경), 60FPS 촬영(24~65 허용). 동시 3건·하루 20건·짧은 변 480px는 임시값. 실제 업로드 한도는 Supabase 무료 플랜 때문에 50MB(버킷 100MB 설정보다 우선, 2026-11-09 시험). 앱 녹화는 CameraX 직접 구현(`app/Platforms/Android/NativeCamera.cs`, 720p·8Mbps·60fps·소리 없음, 30초 약 31MB). 이전 CommunityToolkit CameraView는 4K·48Mbps 고정(30초 226MB)이라 교체했고 소리를 항상 녹음해 마이크 권한이 필요했다. 앱은 `app/Services/ServerServices.cs`(IAuthService·IRecordRepository·IAnalysisService 서버 구현, `AppConfig.UseServer`)로 연동됨.
- **휴대폰 분석 결과 저장**(2026-11-16, 브랜치 `feature/device-result`, 아직 main 미병합 — 병합은 11-30~12-02): `POST /measurements`에 `analysisMode`(`SERVER` 기본 | `DEVICE`). DEVICE는 `video_path` NULL·`video_status` `NONE`, 동의는 `HEALTH_DATA`만, DEV_RETENTION 연결 안 함, upload-complete는 409 `NO_VIDEO_MEASUREMENT`. `POST /measurements/{id}/device-result`: `DeviceResultRules`로 DB 전 검사(400 `UNKNOWN_ENGINE`·`INVALID_CAPTURE`·`INVALID_SEGMENTS`) → 서버 분석 측정이면 409 `NOT_DEVICE_MEASUREMENT`, 이미 COMPLETED면 저장된 결과 반환(재전송 안전) → 휴대폰 모델을 이름(`DeviceAnalysis:Algorithm`+`CodeVersion`, 비활성 모델이라 활성 모델 조회로는 못 찾음)으로 찾고 없으면 503 → `MeasurementRepository.SaveDeviceResultAsync` 한 트랜잭션(측정 COMPLETED + duration/fps + `capture_info.deviceAnalysis`{engineVersion, frameCount, droppedFrames} / SUCCEEDED SERVICE 작업 hr_model_id=rr_model_id / 구간 / 요약, 평균은 서버 계산). 응답은 `GET .../result`와 같은 모양. 영상 정리 작업은 NONE을 건드리지 않는다(STORED·DELETE_FAILED·PENDING만 대상). 로컬 서버 + 실제 DB로 점검 31개 통과(2026-11-16).
- **휴대폰 분석 앱 연결**(2026-11-16, 브랜치 `feature/on-device-analysis`, `feature/device-result` 위에서 시작 → 둘을 함께 병합): 시험판 `proto/on-device`에서 `shared/`(계산 라이브러리 + 정답지 테스트, CI `.github/workflows/shared-ci.yml`), `ai/tools/`(정답지 도구), OpenCV 부분(`OpenCvFlow.cs`, `get-opencv.ps1`, AAR은 Git 제외·없으면 빌드가 `WaveEyeCheckOpenCv` 오류로 멈춤), `FrameAnalysisCamera.cs`·`FrameGeometry.cs`를 옮김(시험 화면·zip 내보내기·로고 7번 진입은 안 옮김). 새로 만든 것: `shared/.../OnDeviceRecorder.cs`(녹화하면서 가슴 Farneback을 작업 스레드에서 쌍마다 계산, 이미지는 직전 1장만 보관), `DeviceReport.cs`(분석 → device-result 본문, `OnDeviceEngine.Version = analysis-0.2`는 테스트가 백엔드 `DeviceAnalysis:CodeVersion`과 비교, 가슴이 구간 절반 미만이면 그 RR만 ROI_LOST), 앱 `DeviceAnalysisService`·`RoutingAnalysisService`(`capture.OnDevice`가 있으면 휴대폰 분석, 없으면 서버 분석), `OnDeviceSetup.CreateRecorder()`. 메인 측정 화면 연결 완료(2026-11-16): 화면은 가을의 `proto/on-device` e3b4dc4(PrepPage·MeasuringPage·`ServerMeasuringPage`·`LiveCameraStage`·로고 7번 → 서버 측정·`Directory.Build.props`(한글 경로)·OpenCV 바인딩 제외 타깃)를 그대로 가져오고, 계산은 시험판 어댑터 대신 기록기 + `AppServices.Analysis`(서버 저장)로 바꿈(앱 안에만 두던 휴대폰 결과 목록은 뺌). 운영 서버에는 device-result가 없어 병합 전 시험은 `-p:LocalApi=true` APK(`http://localhost:5268`, HTTP 허용) + `adb reverse tcp:5268 tcp:5268` + 내 PC 서버(운영 DB). 실기기 2회 정상(계산 23~43ms, HR 83~86 3/3), 호흡은 실제 분당 30회(허용 범위 밖)라 보류·엇갈림. 안내 `app/docs/ONDEVICE.md`. shared 테스트 93개.
- **추세·리포트용**: `GET /measurements`에 `from`(이상)·`to`(미만) 기간 필터, `GET /measurements/daily-summary?from=yyyy-MM-dd&to=yyyy-MM-dd&timeZone=Asia/Seoul`(날짜별 HR·RR 평균, COMPLETED만, 날짜 경계는 `AT TIME ZONE`, 최대 366일).
- **배포 준비**: `backend/Dockerfile`(sdk→aspnet 2단계, `PORT` 환경 변수 → `ASPNETCORE_HTTP_PORTS`, 비 root 사용자, 시간대 데이터 때문에 chiseled 이미지 금지), `.dockerignore`(.env 제외), `Program.cs`의 `UseForwardedHeaders`(프록시 뒤 HTTPS 인식, KnownIPNetworks 비움). 절차는 `backend/DEPLOY.md`(Render). 저장소가 비공개이고 소유자가 H0o0NsEOK라 GitHub 연결 배포는 소유자 승인이 필요하다. **배포 완료(2026-11-09): `https://waveeye-api.onrender.com`** (Render Free, Singapore, GitHub 연결로 `main` 자동 배포, Health Check `/health`, 환경 변수 `ConnectionStrings__Supabase`·`Supabase__ServiceRoleKey`·`Kakao__AdminKey`). 운영 로그 수준은 `appsettings.json`의 `Npgsql: Warning`(DB 조회 기록 숨김, 개발 환경은 Information). 배포 주소 대상 점검 스크립트 18개 통과. 무료라 15분 유휴 시 잠들고 첫 요청 최대 1분. main 병합 = 운영 배포이므로 병합 전 로컬 검증 필수. 첫 배포 실패 원인은 환경 변수 누락이었다(로컬에서 `docker build -f backend/Dockerfile backend` + `docker run -e PORT=10000 ...`로 재현 가능, Docker Desktop은 `%LOCALAPPDATA%\Programs\DockerDesktop`에 설치됨). `lan` 실행 프로필(`0.0.0.0:5268`)은 휴대폰 접속 테스트용(PC Wi-Fi가 공용 네트워크라 방화벽 인바운드 규칙 필요).
- **분석 작업 등록**: `upload-complete`가 측정을 UPLOADED로 바꾸면서 **같은 트랜잭션**으로 SERVICE 작업(QUEUED)을 넣는다(`MeasurementRepository.MarkUploadedAndEnqueueAsync`). 모델은 활성 `HR`/`RR` 전용 모델 우선, 없으면 `HR_RR`(`ModelVersionRepository`). 활성 모델이 없으면 상태를 바꾸지 않고 503 `ANALYSIS_UNAVAILABLE`. 이미 UPLOADED인데 작업이 없으면 재호출 시 채워 넣는다. 측정을 ANALYZING으로 바꾸는 것은 작업자가 작업을 가져갈 때(`worker_claim_job`).
- **분석 작업자(AI, Python)는 백엔드 API 없이 DB에 직접 접속**한다(팀 결정 2026-11-06, `postgres` 연결 문자열 + 영상 다운로드용 service_role 키 공유). 작업자는 테이블을 직접 쓰지 않고 DB 함수 4개만 호출한다: `worker_claim_job`(작업 확보 + 기회 소진 작업 정리 + 측정 ANALYZING), `worker_extend_lease`, `worker_save_result`(삭제 확인 → 구간·요약 저장 → SUCCEEDED/COMPLETED를 한 함수=한 트랜잭션으로, 반환 `SAVED`/`MEASUREMENT_DELETED`/`LEASE_LOST`), `worker_fail_job`(재시도 QUEUED 또는 최종 FAILED + 측정 FAILED). 모든 호출에 claim 때 받은 `attempt_count`를 넘겨 lease를 놓친 작업자의 늦은 저장을 막는다. 정의는 `backend/sql/2026-11-06_worker_functions.sql`(DB에 적용됨)이며 스키마 정본 SQL 끝에도 추가했다. 작업자용 문서는 `docs/작업자_연동_가이드.md`. 영상 삭제는 작업자가 아니라 백엔드가 맡는다. 개발용 임시 모델은 `backend/sql/dev_seed_model_versions.sql`(SQL Editor에서 실행, 2026-11-06 실행됨).
- **작업자 구현**(`ai/worker/worker.py`, 실행법 `ai/worker/README.md`, 2026-11-10): claim → Storage 다운로드(urllib, 키는 헤더로만) → `analyze(video, config)` → `worker_save_result`/`worker_fail_job`, 분석 중 별도 연결로 lease 연장(60초마다), 영상은 finally에서 삭제. 구간 설정은 30초 기준 **20초 구간·5초 간격·최소 20초**(작업자 기본값, `model_versions.config`의 `win_sec`·`hop_sec`·`min_seg_sec`로 덮어쓰기 가능, 엔진이 HR·RR에 같은 구간 사용). **사유 코드는 엔진 기준**(hold: `ROI_LOST`·`LOW_PERIODICITY`·`OUT_OF_RANGE`·`ANALYSIS_ERROR` / 실패: `NO_FACE`·`VIDEO_UNREADABLE`·`VIDEO_TOO_SHORT`·`ANALYSIS_ERROR`·`INVALID_RESULT`, 작업자: `VIDEO_NOT_FOUND`·`DOWNLOAD_FAILED`·`WORKER_ERROR`). 엔진 실패 코드는 재시도 안 함, 작업자 쪽 문제만 재시도. 앱 매핑은 `ServerMapping.ToHoldReason`·`IsSystemFailure`. 실제 영상으로 검증함(32초 720p → HR 72.7·RR 13.9, 3/3 구간, 18.9초; DB 호출은 트랜잭션+ROLLBACK으로 확인). 엔진은 OpenCV 4.x 필요(5.0은 `CascadeClassifier` 없음). 2026-11-11 Colab 기본 OpenCV가 5.x여서 측정 2건이 `ANALYSIS_ERROR`로 확정 실패함 → README 준비 셀에서 OpenCV 3종을 지우고 `opencv-python-headless<5` 설치, 작업자는 시작할 때 확인해(`check_opencv`) 맞지 않으면 작업을 맡지 않고 멈춘다, rPPG-Toolbox 경로 `/content/rPPG-Toolbox` 고정. 이 PC에서 검증할 때는 Docker 이미지 `waveeye-worker-test`(python 3.11 + opencv<5) 사용. 실제 모델 등록 SQL `backend/sql/2026-11-10_models_pos_chest_of.sql`은 **2026-11-10 실행됨**(활성: HR `POS`·RR `CHEST_OF_MEDIAN`, `engine-0.1`, `DEV_PLACEHOLDER`는 비활성. 그 전에 등록된 작업은 임시 모델로 기록됨). 모델 설정을 바꾸려면 행을 고치지 말고 `code_version`을 올린 새 행을 추가한다. 비밀값 전달용 `backend/scripts/copy-worker-secret.ps1`(클립보드 복사).
- **엔진 변경(AI 담당 PR #16, 2026-11-10)**: RR 허용 범위(`rr.bpm_range`) 6~30 → **8~28**. 필터 범위(`rr.band` 0.1~0.5Hz = 분당 6~30)는 일부러 그대로 둔다(필터 끝에 붙은 값이 허용 범위 밖이 되어 보류되도록). 속도 개선: 얼굴 확인 간격 `face_check_every` 15 → 30프레임(촬영·신호 계산은 여전히 60fps 전 프레임), `scaleFactor` 1.1, 확인하지 않는 프레임은 `grab()`만. 얼굴 확인 결과는 영상 전체 중앙값 박스 1개와 구간별 인식률(≥0.5)에만 쓰여 정확도 영향은 작다. (이후 **PR #28**(2026-11-13, AI 담당이 직접 병합): 얼굴 검출을 equalizeHist 없이 먼저 → 실패 시 보정 후 재시도, scaleFactor 1.05, 최소 크기 축소 영상 가로 1/4 / RR 대역 하한 0.10 → **0.12Hz**, 최고점 선택에 **1/f 가중**(`rr.peak_weight` = 1.0). 백엔드 비교: 정답지 5개에서 호흡 판정 변화 없음(값 0.1~0.3 낮아짐), 얼굴이 작게 찍힌 합성 영상은 옛 엔진 0/3 → 새 엔진 3/3, 분석 약 30% 빨라짐. 모델 버전은 `backend/sql/2026-11-13_models_engine_0_2.sql`로 engine-0.2를 켜고 0.1을 끈다(RR config에 `rr` 설정을 적어 분석 서버가 그대로 엔진에 넘김). 엔진을 바꾸면 모델 버전도 함께 올려야 기록이 맞는다.) 같은 PR #16으로 들어온 `ai/engine/worker.py`·`adapter.py`는 두 번째 작업자로, 사유 코드가 팀 기준과 다르다(`NO_FACE`→`FACE_NOT_DETECTED`, `ANALYSIS_ERROR` 재시도, `NO_SEGMENTS`). Colab에서는 `ai/worker/worker.py`만 쓴다(정리 여부는 AI 담당과 결정).
- **실측(2026-11-10, 앱 촬영 → Colab)**: 전체 흐름 정상, 결과 화면 바로 표시. 엔진 처리 시간 87~103초(Colab CPU). 얼굴 탐지 단계는 로컬 벤치에서 4.3 → 1.7초뿐이라 병목은 다른 단계. 병합 후 HR 3/3 구간 유효(75.7·78.3), RR 평균 8.4·10.8로 정상 안정 호흡(12~20)보다 낮게 나옴.
- **작업자 전용 계정**(2026-11-11, 브랜치 `feature/worker-db-role`): `backend/sql/2026-11-11_worker_role.sql`(함수 4개 `SECURITY DEFINER` + 역할 `waveeye_worker`에 EXECUTE만, 테이블 권한 없음) + `backend/scripts/setup-worker-account.ps1`(비밀번호 생성 → user-secrets `Worker:DbPassword`·`Worker:AuthPassword`·`Worker:Email`, Auth 관리 API로 사용자 `waveeye-worker@example.com` 생성, 역할 비밀번호는 **SCRAM 해시**로 넣는 SQL + Storage 정책 `video_select_worker`(그 사용자만 영상 SELECT)를 클립보드로). 작업자는 `WORKER_EMAIL`·`WORKER_PASSWORD`로 로그인한 토큰으로 영상을 받고, 없으면 예전 `SUPABASE_SERVICE_ROLE_KEY`로 동작(전환 기간). 풀러 사용자명은 `waveeye_worker.<project_ref>`. Colab 값은 `copy-worker-secret.ps1 -Name WorkerDatabaseUrl|WorkerEmail|WorkerPassword`. 운영 DB에 직접 DDL을 실행하는 것은 auto mode 분류기가 막으므로 SQL은 사용자가 SQL Editor에서 실행한다. DB 적용·Colab 전환·명세서(docx/xlsx) 반영·예전 `postgres` 비밀번호와 `sb_secret_` 키 교체까지 모두 끝났다(2026-11-11, 교체 절차는 `backend/DEPLOY.md`·`backend/scripts/rotate-secret.ps1`).
- **남은 일**: RR이 낮게·들쭉날쭉하게 나오는 문제(구간 일관성 검사, 배수 값 제거, AI 담당), 분석 속도 병목 찾기(AI 담당), 두 번째 작업자 정리, 시연(2026-12-16) 준비. 시연 때 작업자는 **Colab Pro**(유료)로 실행한다(팀 결정 2026-11-10). 서버 깨우기는 UptimeRobot으로 `/health` 5분 주기 호출(설정법 `backend/DEPLOY.md`, 사용자가 가입·등록).
- **운영 현황 화면**(2026-11-12, 브랜치 `feature/admin-overview`): `sql/ops_overview.sql`과 같은 숫자를 브라우저로 본다. 화면은 정적 파일 `WaveEye.Api/wwwroot/admin/`(`index.html`·`admin.css`·`admin.js`·`favicon.svg`, 외부 라이브러리 없음, Supabase 이메일 로그인 → sessionStorage, 30초 자동 새로 고침, 오늘/7일/30일), API는 `GET /admin/config`(공개: Supabase 주소 + `Supabase:PublishableKey`, `sb_publishable_`가 아니면 503 `ADMIN_PAGE_NOT_CONFIGURED`)와 `GET /admin/overview?days=1~31`(401 / 403 `ADMIN_ONLY` / 400 `INVALID_DAYS`). 관리자 목록은 `Admin:UserIds`(쉼표 구분 사용자 ID, user-secrets·Render `Admin__UserIds`, appsettings에는 비움 → 비어 있으면 모두 403). 관리자가 아니면 화면이 사용자 ID를 보여 줘 그 값을 등록하면 된다. `AdminService`(관리자 확인·분석 서버 상태 판단·비율), `OpsOverviewRepository`(조회 6개를 QueryMultiple + RepeatableRead 트랜잭션), `Models/OpsLabels.cs`(쉬운 말 대응표, SQL 파일과 함께 고칠 것). `Program.cs`에서 `UseDefaultFiles`·`UseStaticFiles`를 `UseAuthentication` 앞에 두고 CSP(`default-src 'self'` + Supabase connect)·`X-Frame-Options`·`no-cache` 헤더를 붙인다(인라인 스크립트·스타일 금지 → 파일 분리 유지). 매핑되지 않은 `/favicon.ico` 같은 요청은 FallbackPolicy로 401이 난다. 화면 확인은 Edge 헤드리스를 Node(내장 WebSocket)로 원격 조종(`--remote-debugging-port`)해 로그인·화면 저장까지 했다. 점검 스크립트는 21개 항목. **운영 현황은 실제 앱 측정만 센다**(2026-11-12): `capture_info.appVersion`이 `^[0-9]+\.[0-9]`(앱 버전 번호)인 것만. 시험 측정(`smoke-test`·`http-test`·`jobs-test`·`demo-seed`)은 글자 이름이라 빠진다(`OpsOverviewRepository.AppVersionPattern`, SQL 파일에도 같은 규칙, 테스트가 앱 `ApiClient.cs`·`WaveEye.csproj` 버전과 시험 파일 값을 함께 확인). 적용 전 7일 38건 → 실제 26건.
- **기록 탭 "분석 중" 표시**(2026-11-11): `ServerRecordRepository.RefreshAsync`가 목록에서 UPLOADED·ANALYZING과 최근 24시간 FAILED 측정을 `Pending`(`PendingMeasurement`)으로 따로 모은다(기록 `All()`은 그대로 COMPLETED만 → 추이·리포트 계산 영향 없음). `HistoryView`가 캘린더 위에 카드로 표시(분석 중: 스피너, 실패: 눌러서 삭제 → `DELETE /measurements/{id}`). `MainTabsPage`는 기록 탭을 보고 있고 분석 중인 측정이 있을 때만 10초마다 목록을 다시 받는다(보던 날짜 유지).
- 서버가 켜져 있으면 `bin/`의 exe가 잠겨 `dotnet build`가 MSB3027로 실패한다. 서버를 끄고 빌드하거나, 검증용이면 `-o <다른 폴더>`로 빌드한다.
- `Supabase:Url`은 공개 정보라 `appsettings.json`에 있다. `.http` 로그인 테스트용 publishable key·테스트 계정은 `WaveEye.Api/.env`(gitignore됨, 양식은 `.env.example`)에 둔다.

**알려진 문제**: 개발 PC에 Windows 스마트 앱 컨트롤이 켜져 있으면, 빌드는 되지만 `dotnet run`은 "애플리케이션 제어 정책에서 이 파일을 차단했습니다"(0x800711C7) 오류로 실패한다. 직접 빌드한 서명 없는 dll이 차단되기 때문이며 코드 문제가 아니다. 해결하려면 스마트 앱 컨트롤을 끈다(사용자 PC는 2026-11-05에 끔).

## 작업 방식

- 사용자는 백엔드 담당이며 **초보자**다. 한국어로 답하고, 코드를 작성할 때는 왜 그렇게 하는지(ASP.NET Core, Supabase, PostgreSQL 개념 포함)를 단계별로 자세히 설명한다.
- 백엔드 스택: ASP.NET Core Web API + Supabase (PostgreSQL, Auth, Storage).

## DB 설계 (기준 문서)

정본은 `docs/DB설계_v2/Supabase/`이다. `docs/DB설계_v2/MySQL/`은 이전 대안 설계이므로 백엔드 구현에 쓰지 않는다.

- `WaveEye_DB_v2_Supabase.sql` — 테이블·RLS·함수·Storage 정책 전체 DDL (스키마 변경 시 여기와 docx/xlsx 명세서를 함께 맞춘다)
- `WaveEye_DB_요구사항정의서_v2_Supabase.docx` — 컬럼별 존재 이유, FR/NFR 추적, 설계 규칙
- 공통 규칙: PK는 `uuid`(`gen_random_uuid()`), 시각은 `timestamptz`(UTC), 상태값은 `varchar` + CHECK 제약

### 데이터 흐름

측정 1회는 `measurements` → `analysis_jobs` → `analysis_segments`(구간별 VALID/HOLD) → `measurement_summaries` 순으로 이어진다. 측정 흐름의 FK는 CASCADE, `model_versions`·`eval_datasets` 참조는 과거 결과 추적을 위해 RESTRICT다. `eval_datasets`·`eval_results`는 모델 비교 평가용(개발팀 전용)이다.

### 권한 모델 (중요)

- 사용자(`authenticated`)는 RLS로 **본인 데이터 조회만** 가능하다. INSERT/UPDATE/DELETE 권한은 회수되어 있다.
- **모든 쓰기는 백엔드가 `service_role` 키로 수행**한다(service_role은 RLS를 우회). 따라서 백엔드 코드에서 user_id 소유권 검사를 직접 해야 한다.
- 사용자 식별은 Supabase Auth의 `auth.users(id)`를 쓴다. 이름·전화번호 등 식별 정보는 DB에 저장하지 않는다(이메일은 Auth에만).
- 토큰·서명 URL은 DB와 로그 어디에도 남기지 않는다.

### 구현 시 지켜야 할 설계 규칙

- **동의**: `consent_records`는 수정하지 않고 행을 추가하며, 철회 시에만 `withdrawn_at`을 채운다. 측정 생성 전 `VIDEO_UPLOAD`·`HEALTH_DATA` 동의가 모두 유효한지 API가 확인한다. `DEV_RETENTION`은 선택.
- **업로드**: 영상은 비공개 버킷 `measurement-videos`의 `{user_id}/{measurement_id}.mp4` 경로(최대 100MB, mp4/quicktime). Storage 정책상 사용자는 본인 폴더에만 업로드 가능. 서명 URL은 짧은 유효기간.
- **중복 요청 방지**: `measurements`의 `(user_id, client_request_id)` UNIQUE로 같은 요청의 재전송을 막는다.
- **상태 분리**: 분석 진행은 `measurements.status`, 영상 삭제 진행은 `video_status`로 따로 관리한다. 영상 삭제 실패(`DELETE_FAILED`)는 분석 상태에 영향을 주지 않고 재처리 대상이 된다.
- **비동기 분석 작업**: 작업자는 `claim_next_job(p_lease_seconds)` 함수(`FOR UPDATE SKIP LOCKED`, service_role 전용)로 작업을 원자적으로 확보한다. 실행 중에는 `lease_expires_at`을 주기적으로 연장하고, 만료된 RUNNING 작업은 회수되어 재시도된다(최대 3회, `attempt_count < 3`).
- **결과 저장**: 저장 전 `measurements.deleted_at`을 확인해 삭제 요청된 측정에는 저장하지 않는다. 구간 결과·요약 저장과 작업 `SUCCEEDED` 갱신은 **한 트랜잭션**으로 처리한다.
- **서비스 결과 선택**: 한 측정에 여러 모델 작업이 붙을 수 있으며, 앱에 보여줄 결과는 `purpose = 'SERVICE'` 작업(측정당 1개, 부분 UNIQUE 인덱스)이다. `COMPARISON`은 모델 비교용.
- **모델 버전**: `model_versions`는 불변으로 관리하고, 신호 종류별로 `is_active` 모델은 하나뿐이다(기본값 false — 새 모델은 확인 후 활성화). 구간 길이·이동 간격 등은 `config`(jsonb)에 있다.
- **영상 삭제**: 결과 저장 성공 후 또는 최종 FAILED 확정 즉시 삭제한다. `consent_id`가 있는(개발용 보관 동의) 영상만 예외이며, DEV_RETENTION 철회 시 보관 영상을 삭제한다.
- **탈퇴**: Storage 영상을 먼저 지운 뒤 Auth 사용자를 삭제하면, `auth.users` FK의 CASCADE로 동의·측정·분석 결과가 함께 삭제된다.
- **한도 검사**: 사용자별 용량·요청 횟수·동시 실행 한도는 별도 테이블 없이 `measurements`·`analysis_jobs`를 집계해 API에서 검사한다.
- 범위 밖: 혈압·혈당·산소포화도·HRV, 실시간 스트리밍.

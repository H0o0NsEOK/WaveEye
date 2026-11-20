# 백엔드 배포 가이드 (Render)

내 PC가 꺼져 있어도 앱·팀원이 쓸 수 있도록 백엔드를 인터넷 서버에 올리는 방법입니다.

> **현재 상태 (2026-11-09)**: 배포 완료 — `https://waveeye-api.onrender.com`
> 방법 A(GitHub 연결, `main` 자동 배포)로 배포했고, 배포 주소 대상 점검 스크립트 18개 통과를 확인했습니다.
> `main`에 합쳐지는 코드는 자동으로 배포되므로, **main에 합치기 전에 로컬에서 빌드·점검 스크립트를 꼭 통과시키세요.**

## 배포 후 처음 겪은 문제 (참고)
처음 배포했을 때 접속이 안 됐던 원인은 **Environment 탭의 환경 변수 누락**이었습니다. 연결 문자열이 없으면 서버가 시작하자마자 일부러 멈추도록 되어 있어서(로그: `ConnectionStrings:Supabase 설정이 비어 있습니다`), Render가 재시작을 반복하는 동안 응답이 없었습니다. 이름의 밑줄 두 개(`__`), 따옴표 없이 값 넣기를 주의하세요.

## 용어
- **배포**: 내 PC에서만 돌던 서버를 인터넷의 서버 컴퓨터에 올려, 누구나 주소(`https://...`)로 접속하게 하는 것
- **Docker 이미지**: 서버 프로그램 + 실행 환경을 하나로 묶은 것. `backend/Dockerfile`이 만드는 방법을 적은 "레시피"
- **환경 변수**: 서버 컴퓨터에 `이름=값`으로 넣는 설정. 배포 서버에는 user-secrets가 없어서 비밀값을 이렇게 넣는다. 이름의 `:`는 `__`(밑줄 2개)로 바꾼다

## 왜 Render인가
- 무료 요금제가 있고 Docker를 그대로 지원합니다. HTTPS 주소(`https://<이름>.onrender.com`)를 자동으로 줍니다 → 앱에 `usesCleartextTraffic`가 필요 없습니다.
- ⚠️ 무료 요금제는 **15분 동안 요청이 없으면 잠들고**, 다음 첫 요청에 깨어나는 데 **1분 정도** 걸립니다. 시연 전에는 미리 `/health`를 열어 깨워 두거나, 아래 "서버가 잠들지 않게 하기"처럼 UptimeRobot을 설정하세요.
- 잠든 동안에는 영상 정리 작업도 멈추고, 깨어나면 밀린 것을 정리합니다.

---

## 방법 A. GitHub 저장소 연결 (추천: 코드를 올리면 자동 배포)

저장소가 **비공개이고 소유자가 `H0o0NsEOK`**라서, Render가 저장소를 읽으려면 **소유자의 승인**이 필요합니다.

1. 저장소 소유자(H0o0NsEOK)가 [render.com](https://render.com)에 GitHub 계정으로 가입합니다(무료, 카드 불필요).
2. **New + → Web Service** → **Git Provider: GitHub** → 저장소 접근을 묻는 창에서 `WaveEye` 저장소를 허용합니다.
3. 설정값:

   | 항목 | 값 |
   |---|---|
   | Name | `waveeye-api` (주소가 `https://waveeye-api.onrender.com`이 됨, 이미 있으면 다른 이름) |
   | Language / Runtime | **Docker** |
   | Branch | `main` |
   | Region | **Singapore** (한국과 가장 가까움, DB는 서울) |
   | Root Directory | `backend` |
   | Dockerfile Path | `./Dockerfile` |
   | Instance Type | **Free** |

4. **Environment Variables**에 아래를 추가합니다. 값은 백엔드 담당이 소유자에게 1:1로 전달하거나, 소유자가 화면을 공유하면 백엔드 담당이 직접 입력합니다.

   | Key | Value |
   |---|---|
   | `ConnectionStrings__Supabase` | DB 연결 문자열 (`dotnet user-secrets list`로 확인) |
   | `Supabase__ServiceRoleKey` | `sb_secret_...` 키 |
   | `PublicData__ServiceKey` | (선택) 주변 병원·약국 찾기용 공공데이터포털 "일반 인증키(Decoding)". 없으면 `/places/nearby`만 503 |
   | `Kakao__JavaScriptKey` | (선택) 앱 지도 탭의 카카오 지도 JavaScript 키. 카카오 콘솔 → 플랫폼 → Web에 `https://waveeye-api.onrender.com` 등록 필요. 없으면 `/places/config`만 503 |
   | `Anthropic__ApiKey` | (선택) AI 리포트 해설용 Claude API 키(재홍 콘솔 계정의 waveeye-backend 키). 없으면 `/reports/ai-summary`만 503 |
   | `Admin__UserIds` | (선택) 운영 현황 화면 `/admin/`을 볼 관리자의 사용자 ID. 여러 명이면 쉼표로 구분. 없으면 아무도 볼 수 없음 → 아래 "운영 현황 화면 관리자 등록" |

   `ASPNETCORE_ENVIRONMENT=Production`과 포트는 Dockerfile에 이미 들어 있습니다.
5. **Advanced → Health Check Path**에 `/health`를 입력합니다.
6. **Create Web Service**를 누르면 빌드가 시작됩니다(처음 5~10분). 로그에 `Now listening on`이 나오면 완료입니다.
7. Render 서비스의 **Settings → Members**(또는 팀 초대)로 백엔드 담당을 초대하면, 이후 설정·로그를 백엔드 담당이 직접 볼 수 있습니다.

이후에는 `main`에 코드가 합쳐질 때마다 **자동으로 다시 배포**됩니다.

## 방법 B. Docker 이미지를 직접 올리기 (소유자 승인 없이 혼자 가능)

1. **Docker Desktop**을 실행합니다(트레이에 고래 아이콘이 뜰 때까지 대기).
2. [hub.docker.com](https://hub.docker.com)에 가입하고 터미널에서 로그인합니다: `docker login`
3. 이미지를 만들어 올립니다(`<아이디>`는 Docker Hub 아이디).
   ```powershell
   cd C:\Users\smhrd\Desktop\rPPG_Project\WaveEye\backend
   docker build -t <아이디>/waveeye-api:latest .
   docker push <아이디>/waveeye-api:latest
   ```
   이미지에는 비밀값이 들어 있지 않습니다(`.dockerignore`로 `.env` 등을 제외하고, 비밀값은 환경 변수로만 받음).
4. Render → **New + → Web Service → Existing Image** → `docker.io/<아이디>/waveeye-api:latest`
5. Region·Instance Type·환경 변수·Health Check Path는 방법 A의 3~5단계와 같습니다.
6. 코드를 고친 뒤에는 3단계를 다시 하고, Render에서 **Manual Deploy → Deploy latest reference**를 누릅니다.

---

## 배포 후 확인
1. 브라우저에서 `https://<서비스 이름>.onrender.com/health` → `{"status":"Healthy","database":"Connected"}`
2. 점검 스크립트를 배포 주소로 실행합니다.
   ```powershell
   cd C:\Users\smhrd\Desktop\rPPG_Project\WaveEye\backend
   powershell -ExecutionPolicy Bypass -File .\scripts\smoke-test.ps1 -BaseUrl https://<서비스 이름>.onrender.com
   ```
   `통과 18 / 실패 0`이면 완료입니다.
3. 앱 담당에게 배포 주소를 전달합니다. `docs/백엔드_API_명세.md`의 "개발 서버" 주소도 바꿉니다.

## 운영 현황 화면 관리자 등록

`https://waveeye-api.onrender.com/admin/`은 관리자로 등록된 계정만 숫자를 볼 수 있습니다. 등록은 Render 환경 변수로 합니다.

1. 등록할 계정(이메일·비밀번호로 가입한 계정)으로 `/admin/`에 로그인합니다. "볼 수 있는 계정이 아닙니다" 화면에서 **사용자 ID 복사**를 누릅니다.
2. Render 대시보드 → `waveeye-api` → **Environment** → **Add Environment Variable**
   - Key: `Admin__UserIds` (밑줄 2개)
   - Value: 복사한 사용자 ID. 여러 명이면 `ID1,ID2`처럼 쉼표로 이어 붙입니다(따옴표 없이).
3. **Save Changes** → 서버가 자동으로 다시 시작합니다(1~2분). 화면에서 다시 로그인하면 현황이 보입니다.

사람을 빼려면 값에서 그 ID를 지우고 저장합니다. 사용자 ID는 비밀번호 같은 비밀값은 아니지만, 누가 관리자인지 드러나므로 Git에는 올리지 않습니다.

## 서버가 잠들지 않게 하기 (UptimeRobot)
무료 요금제는 15분 동안 요청이 없으면 잠들어, 다음 첫 요청이 1분 정도 걸립니다. 외부 감시 서비스가 5분마다 `/health`를 부르게 하면 계속 깨어 있습니다.

1. https://uptimerobot.com 에 가입합니다(무료, 이메일 인증).
2. **+ New Monitor** → Monitor Type **HTTP(s)**
   - Friendly Name: `WaveEye API`
   - URL: `https://waveeye-api.onrender.com/health`
   - Monitoring Interval: **5 minutes**
3. **Create Monitor**. 상태가 **Up**(초록)이면 완료입니다.

- `/health`는 로그인 없이 부를 수 있고 DB 연결만 확인하므로, 비밀값이나 사용자 데이터가 오가지 않습니다.
- 서버가 멈추거나 DB 연결이 끊기면(503) UptimeRobot이 가입 이메일로 알려 줍니다. 시연 전 장애를 미리 알 수 있습니다.
- Render 무료 요금제는 계정당 한 달 750시간까지 켜 둘 수 있습니다. 서비스 1개를 계속 켜 두면 한 달(최대 744시간) 안에 들어갑니다. 서비스를 더 만들면 시간이 모자랄 수 있습니다.

## 비밀값 교체 (유출이 의심될 때)
값이 다른 곳에 공유됐거나 유출이 의심되면 새로 발급하고, **Render 환경 변수와 내 PC user-secrets를 함께** 바꿉니다.
스크립트 `scripts/rotate-secret.ps1`이 클립보드의 새 값을 user-secrets에 넣습니다(화면 출력 없음).

**1) 비밀 키(sb_secret_) — 서버가 멈추지 않음, 먼저 한다**
1. Supabase → Project Settings → **API Keys** → Secret keys → **New secret key** → 만든 키 복사
2. `powershell -ExecutionPolicy Bypass -File .\scripts\rotate-secret.ps1 -Name SecretKey`
3. Render → Environment → `Supabase__ServiceRoleKey`에 붙여 넣고 저장(자동 재배포)
4. 재배포가 끝나면 Supabase에서 **예전 키를 삭제**(새 키와 헷갈리지 않게 이름·만든 날짜 확인)

**2) DB 비밀번호 — 바꾸는 순간부터 Render 값을 바꿀 때까지 서버의 새 DB 연결이 실패한다(1~2분), 빠르게 이어서 한다**
1. Supabase → Project Settings → **Database** → **Reset database password** → Generate → 복사
2. `powershell -ExecutionPolicy Bypass -File .\scripts\rotate-secret.ps1 -Name DbPassword` → 연결 문자열 전체가 클립보드에 들어감
3. Render → Environment → `ConnectionStrings__Supabase`에 붙여 넣고 저장
4. `/health`가 200이면 완료

- 작업자 전용 계정(`waveeye_worker`, 작업자 Auth 사용자)은 별도 비밀번호라 영향이 없습니다. 작업자 계정을 바꿀 때는 `setup-worker-account.ps1 -Rotate`.

## 주의
- **영상 정리 작업**은 배포 서버에서도 돕니다. 내 PC 서버와 동시에 돌아도 문제는 없지만(삭제는 여러 번 해도 안전), 배포 후에는 내 PC에서 끄는 것을 권합니다: `dotnet user-secrets set "Cleanup:Enabled" "false"`
- DB 비밀번호나 secret 키를 바꾸면 **Render 환경 변수도 함께 바꿔야** 합니다(Environment → 수정 → 저장하면 자동 재시작).
- 서버 로그는 Render 서비스의 **Logs** 탭에서 봅니다. 토큰·비밀값은 로그에 남지 않습니다.

# WaveEye 백엔드 API 명세

앱(MAUI) 개발용 문서입니다. 요청·응답 예시는 `backend/WaveEye.Api/WaveEye.Api.http`에서 직접 실행해 볼 수 있습니다.

- **서버 주소: `https://waveeye-api.onrender.com`** (상태 확인: `/health` → `{"status":"Healthy","database":"Connected"}`)
  - 무료 서버라 15분 동안 요청이 없으면 잠들고, 다음 첫 요청에 깨어나는 데 **최대 1분** 걸립니다. 요청 제한 시간(timeout)을 60초 이상으로 두거나 "서버 연결 중" 화면을 보여 주세요.
  - HTTPS 주소라서 Android `usesCleartextTraffic` 설정은 필요 없습니다.
  - 백엔드 담당 PC에서 직접 띄운 서버로 테스트할 때만: 에뮬레이터 `http://10.0.2.2:5268`, 같은 Wi-Fi의 휴대폰 `http://<백엔드 PC IP>:5268`
- 모든 요청·응답은 JSON, 시각은 UTC(ISO 8601, 예: `2026-11-06T06:12:39.10183Z`)
- JSON 속성 이름은 camelCase

## 1. 인증

1. 앱이 **Supabase Auth SDK**로 로그인해 `access_token`을 받습니다. 앱에 넣는 값은 아래 두 개뿐입니다.
   - Supabase URL: `https://zmxggaqtbqensvzjoflm.supabase.co`
   - Publishable key: 백엔드 담당에게 받기 (공개해도 되는 키)
2. 백엔드 API를 부를 때 헤더에 토큰을 붙입니다: `Authorization: Bearer <access_token>`
3. 토큰이 없거나 만료되면 **401** → 토큰을 새로 고치거나(refresh) 다시 로그인합니다.

> ⚠️ service_role / secret 키와 DB 비밀번호는 **절대 앱에 넣지 않습니다.**

## 2. 오류 응답 형식

모든 오류는 같은 형식이고, 앱은 **`code`로 분기**합니다(`detail`은 사람이 읽는 설명이라 바뀔 수 있음).

```json
{ "status": 403, "title": "CONSENT_REQUIRED", "code": "CONSENT_REQUIRED",
  "detail": "영상 업로드와 건강정보 처리에 모두 동의해야 측정할 수 있습니다." }
```

요청 본문 형식이 틀리면(필수 값 누락 등) `code` 없이 `errors` 필드가 있는 400이 옵니다.

| code | 상태 | 언제 | 앱 처리 예시 |
|---|---|---|---|
| `CONSENT_REQUIRED` | 403 | 필수 동의 없이 측정 생성 | 동의 화면으로 |
| `INVALID_PURPOSE` | 400 | 철회할 동의 종류가 잘못됨 | 버그 |
| `CONSENT_NOT_FOUND` | 404 | 철회할 유효한 동의가 없음 | 이미 철회됨으로 처리 |
| `INVALID_CLIENT_REQUEST_ID` | 400 | clientRequestId가 빈 UUID | 버그 |
| `INVALID_CAPTURE_INFO` | 400 | captureInfo가 객체가 아니거나 4000자 초과 | 버그 |
| `TOO_MANY_IN_PROGRESS` | 429 | 진행 중인 측정이 3개 이상 | "이전 측정이 끝난 뒤 다시" |
| `DAILY_LIMIT_EXCEEDED` | 429 | 24시간 측정 20회 초과 | "내일 다시" |
| `RATE_LIMITED` | 429 | 1분 요청 한도 초과(로그인 사용자 120회, 비로그인 IP당 30회, `/health` 제외). `Retry-After` 헤더에 기다릴 초 | "잠시 후 다시". 정상 사용(결과 대기 4초 간격 등)으로는 나오지 않음 |
| `MEASUREMENT_NOT_FOUND` | 404 | 없거나, 남의 것이거나, 삭제된 측정 | 목록 새로고침 |
| `VIDEO_NOT_UPLOADED` | 409 | 업로드 전에 upload-complete 호출 | 업로드 후 재시도 |
| `INVALID_VIDEO_METADATA` | 400 | 길이 25~35초 밖, FPS 24~65 밖, 짧은 변 480px 미만 | 다시 촬영 |
| `INVALID_VIDEO_SIZE` | 400 | 파일이 0바이트이거나 100MB 초과 | 다시 촬영 |
| `INVALID_VIDEO_TYPE` | 400 | mp4/mov가 아님 | 다시 촬영 |
| `MEASUREMENT_FAILED` | 409 | 실패한 측정에 upload-complete / device-result | 새 측정 시작 |
| `INVALID_ANALYSIS_MODE` | 400 | analysisMode가 SERVER·DEVICE가 아님 | 버그 |
| `NO_VIDEO_MEASUREMENT` | 409 | 휴대폰 분석 측정에 upload-complete | 버그 (device-result로 보내야 함) |
| `NOT_DEVICE_MEASUREMENT` | 409 | 서버 분석 측정에 device-result | 버그 (analysisMode: DEVICE로 만들어야 함) |
| `UNKNOWN_ENGINE` | 400 | device-result의 engineVersion이 서버가 받는 버전과 다름 | 앱 업데이트 안내 |
| `INVALID_CAPTURE` | 400 | device-result의 fps·길이·프레임 수·계산 시간이 범위 밖 | 다시 측정 |
| `INVALID_SEGMENTS` | 400 | device-result의 구간 형식·값이 규칙에 맞지 않음 | 버그 (보낸 값 확인) |
| `INVALID_TAG` | 400 | 측정 메모의 태그가 정해진 6개 코드가 아님 | 버그 (고정 코드만 보내기) |
| `INVALID_CONDITION` | 400 | 측정 메모의 컨디션이 1~5·null이 아님 | 버그 |
| `MEASUREMENT_NOT_COMPLETED` | 409 | 분석이 끝나지 않았거나 실패한 측정에 메모 저장 | 결과가 나온 뒤 저장 |
| `ANALYSIS_UNAVAILABLE` | 503 | 서버 분석 준비 안 됨 | 잠시 후 같은 요청 재시도 |
| `INVALID_LIMIT` | 400 | 목록 limit이 1~50 밖 | 버그 |
| `INVALID_PERIOD` | 400 | 기간의 시작이 끝보다 늦음, 날짜별 평균 기간이 366일 초과 | 기간 다시 선택 |
| `INVALID_TIME_ZONE` | 400 | timeZone 이름이 잘못됨 | 버그 (`Asia/Seoul` 사용) |
| `ACCOUNT_NOT_FOUND` | 401 | 탈퇴한 계정의 토큰 | 로그아웃 |
| `ACCOUNT_DELETION_UNAVAILABLE`, `ACCOUNT_DELETION_FAILED` | 503 | 탈퇴 처리 실패 | 잠시 후 재시도 |

> **촬영 기준 (팀 결정 2026-11-09)**: 30초(25~35초 허용, 처음 60초에서 업로드 용량 때문에 변경), 60FPS. 기기마다 FPS가 59.94처럼 조금씩 달라 24~65를 허용합니다.
> 해상도·횟수 한도는 임시값입니다.
>
> ⚠️ **파일 크기 주의**: 버킷 설정은 100MB지만 **Supabase 무료 플랜의 업로드 한도가 50MB라 실제로는 50MB까지만** 올라갑니다(2026-11-09 시험: 40MB 성공, 60MB 거절). 앱은 50MB를 넘으면 업로드 전에 안내합니다.
> 앱은 CameraX로 직접 녹화합니다: **1280×720, 60fps(기기 미지원 시 30fps), 약 8Mbps, 소리 없음** → 30초 약 31MB(2026-11-09 갤럭시 실측: 32.16초, 59.32fps, 30.9MB). 이전 녹화 라이브러리(CameraView)는 4K·48Mbps로 고정돼 30초가 226MB였습니다.

## 3. 측정 전체 흐름

```
① GET  /consents                       requiredSatisfied가 false면 동의 화면
   POST /consents (VIDEO_UPLOAD, HEALTH_DATA, 선택: DEV_RETENTION)
② POST /measurements                   → measurementId, uploadBucket, videoPath
③ Supabase Storage에 직접 업로드          (Supabase SDK, 사용자 본인 토큰)
④ POST /measurements/{id}/upload-complete
⑤ GET  /measurements/{id}/result 를 몇 초 간격으로 조회
     status: UPLOADED / ANALYZING → 계속 대기
             COMPLETED → hr, rr 표시
             FAILED    → failureCode에 따라 안내
```

**휴대폰 분석 흐름** (메인 화면 측정, 2026-11-13 팀 결정. 영상을 올리지 않음)
```
① GET  /consents                       HEALTH_DATA 동의만 있으면 됨
② (휴대폰에서 촬영 + 분석)
③ POST /measurements { analysisMode: "DEVICE" }   → measurementId (videoStatus: NONE, 업로드 경로 없음)
④ POST /measurements/{id}/device-result          → 바로 COMPLETED 결과 (GET .../result와 같은 모양)
```
- 측정은 **분석이 끝난 뒤** 만들고 곧바로 결과를 보내는 것을 권장합니다(촬영 중 앱이 꺼져도 빈 측정이 남지 않음).
- ③·④는 각각 재전송해도 안전합니다(③은 같은 clientRequestId, ④는 저장된 결과를 그대로 돌려줌).
- 개발자 메뉴(로고 7번 누르기)의 서버 측정은 위의 기존 흐름을 그대로 씁니다.

## 4. API 목록

### 상태 확인
| | |
|---|---|
| `GET /health` | 로그인 불필요. 200 `{status:"Healthy"}` / DB 문제 503 |
| `GET /me` | 200 `{ userId, email }` |

### 동의
**`GET /consents`** → 200
```json
{ "requiredSatisfied": true,
  "active": [ { "consentId": "…", "purpose": "VIDEO_UPLOAD", "textVersion": "2026-11-04", "consentedAt": "…" } ] }
```

**`POST /consents`** → 처음이면 201, 같은 종류·같은 버전이 이미 있으면 200 (같은 형식)
```json
{ "purpose": "VIDEO_UPLOAD", "textVersion": "2026-11-04" }
```
- `purpose`: `VIDEO_UPLOAD`(필수), `HEALTH_DATA`(필수), `DEV_RETENTION`(선택: 개발용 영상 보관), `AI_SUMMARY`(선택: AI 리포트 해설을 위해 측정 통계를 Anthropic에 보냄, 2026-11-20)
- `textVersion`: 사용자가 본 약관 문구의 버전(최대 20자). 약관이 바뀌면 새 버전으로 다시 동의받습니다.

**`POST /consents/{purpose}/withdraw`** → 204 / 404 `CONSENT_NOT_FOUND`
- `DEV_RETENTION`을 철회하면 보관 중이던 영상이 서버에서 자동 삭제됩니다.

### 측정
**`POST /measurements`** → 201 (같은 clientRequestId로 다시 보내면 200 + 기존 측정)
```json
{ "clientRequestId": "앱이 측정 시작마다 새로 만든 UUID",
  "captureInfo": { "appVersion": "0.1.0", "device": "SM-S921N" },
  "measuredAt": "2026-11-23T14:53:22+09:00" }
```
- **clientRequestId**: 네트워크 오류로 재전송해도 측정이 하나만 생기게 하는 값입니다. **재시도할 때는 같은 값**, 새 측정이면 새 값을 씁니다.
- `captureInfo`는 선택이며 자유 형식 JSON 객체입니다(4000자 이하).
- `analysisMode`(선택): `"SERVER"`(기본값, 영상 업로드 → 서버 분석) 또는 `"DEVICE"`(휴대폰 분석). `DEVICE`면
  - 동의는 `HEALTH_DATA`만 확인합니다(영상이 휴대폰 밖으로 나가지 않음).
  - 응답의 `videoStatus`는 `NONE`, `uploadBucket`·`videoPath`는 `null`입니다.
- `measuredAt`(선택, 2026-11-23): 측정을 **시작한** 시각(시간대 포함). 인터넷이 끊겼다가 나중에 저장해도 실제로 잰 시각으로 남깁니다.
  - 없거나, 24시간보다 오래됐거나, 5분 넘게 미래면 서버가 받은 시각을 씁니다(오류로 막지 않음 → 휴대폰 시계가 틀려도 저장됨).
  - 목록 순서·기간 필터·`nextBefore`, 날짜별 평균, AI 리포트는 모두 이 시각 기준입니다.

응답 (`MeasurementResponse`)
```json
{ "measurementId": "…", "clientRequestId": "…",
  "status": "CREATED", "videoStatus": "PENDING",
  "uploadBucket": "measurement-videos", "videoPath": "{userId}/{measurementId}.mp4",
  "fileSizeBytes": null, "durationSec": null, "fps": null, "width": null, "height": null,
  "createdAt": "…", "measuredAt": "…",
  "tags": [], "condition": null }
```
- `createdAt`: 서버가 요청을 받은 시각, `measuredAt`: 측정 시각(화면에 보여 줄 시각).
- `tags`·`condition`: 측정 메모(아래 `PUT /measurements/{id}/note`). 없으면 빈 배열·`null`입니다.

**영상 업로드 (Supabase Storage, 백엔드 아님)**
- 버킷 `uploadBucket`, 경로 `videoPath`에 사용자 본인 토큰으로 업로드합니다.
- `video/mp4` 또는 `video/quicktime`, 100MB 이하. 본인 폴더(`{userId}/`) 밖에는 올릴 수 없습니다.

**`POST /measurements/{id}/upload-complete`** → 200 (`MeasurementResponse`, `status: UPLOADED`)
```json
{ "durationSec": 30.0, "fps": 30, "width": 720, "height": 1280 }
```
- 서버가 업로드된 파일(크기·형식)과 값을 검증한 뒤 분석 대기열에 넣습니다.
- 이미 확인된 측정에 다시 보내도 200입니다(재시도해도 안전).

**`POST /measurements/{id}/device-result`** → 200 (응답은 아래 `GET /measurements/{id}/result`와 같은 모양)
```json
{ "engineVersion": "analysis-0.2", "fps": 59.4, "durationSec": 30.0,
  "frameCount": 1782, "droppedFrames": 4, "processingMs": 420,
  "segments": [
    { "signalType": "HR", "startMs": 0,    "endMs": 20000, "status": "VALID", "value": 76.6 },
    { "signalType": "RR", "startMs": 5000, "endMs": 25000, "status": "HOLD",  "holdReason": "OUT_OF_RANGE" } ] }
```
- `analysisMode: "DEVICE"`로 만든 측정에만 보낼 수 있습니다. 저장되면 측정이 바로 `COMPLETED`가 됩니다.
- `engineVersion`: 휴대폰 분석 계산의 버전. 지금 서버는 `analysis-0.2`만 받습니다(계산이 바뀌면 함께 올림).
- `fps`: 영상 검사와 같은 범위(24~65). `durationSec`: 휴대폰 분석 측정 길이 25~305초(앱에서 30초·1분·3분·5분 선택, 서버 분석 영상의 25~35초와 따로). `frameCount`는 fps × 길이와 비슷해야 합니다(±25%). `droppedFrames`·`processingMs`는 선택. 구간은 신호마다 최대 60개(5분을 20초 구간·5초 간격으로 자르면 57개).
- `segments`: 구간마다 1개. `status`가 `VALID`면 `value`(HR 40~180, RR 8~28)만, `HOLD`면 `holdReason`(`ROI_LOST`·`LOW_PERIODICITY`·`OUT_OF_RANGE`·`ANALYSIS_ERROR`)만 넣습니다. `signalQuality`(0~1)는 선택. 심박 구간은 1개 이상 필요하고, 호흡 구간이 없으면 결과의 `rr`은 0/0으로 저장됩니다.
- **평균(`meanValue`)·유효 개수는 서버가 구간 값으로 계산합니다**(앱이 평균을 보내지 않음).
- 같은 요청을 다시 보내면(응답을 못 받은 경우) 저장된 결과를 그대로 돌려줍니다.

**`PUT /measurements/{id}/note`** → 200 (측정 메모: 상황 태그 + 컨디션, 2026-11-24)
```json
{ "tags": ["CAFFEINE", "TENSE"], "condition": 3 }
```
응답
```json
{ "measurementId": "…", "tags": ["CAFFEINE", "TENSE"], "condition": 3 }
```
- 결과 화면에서 사용자가 고른 값을 [결과 저장하기] 때 보냅니다. 기록 상세에서 고칠 때도 같은 API를 씁니다. **보낼 때마다 통째로 덮어씁니다.**
- `tags`(선택): 아래 코드 중 0개 이상. 빈 배열이나 생략이면 태그 없음(지우기). 겹친 코드는 하나로, 순서는 아래 표 순서로 저장됩니다.

  | 코드 | 화면 이름 |
  |---|---|
  | `EXERCISE` | 운동 후 |
  | `CAFFEINE` | 커피 |
  | `SLEEP_LACK` | 잠 부족 |
  | `TENSE` | 긴장 |
  | `AFTER_MEAL` | 식사 후 |
  | `RESTED` | 편히 쉰 뒤 |
- `condition`(선택): 1 아주 나쁨 · 2 나쁨 · 3 보통 · 4 좋음 · 5 아주 좋음. `null`이면 고르지 않음.
- 분석이 끝난(`COMPLETED`) 본인 측정에만 저장됩니다. 아니면 409 `MEASUREMENT_NOT_COMPLETED`, 없거나 삭제됐으면 404.
- 저장된 메모는 `GET /measurements`(목록), `GET /measurements/{id}`, `GET /measurements/{id}/result`의 `tags`·`condition`으로 돌아옵니다.

**`GET /measurements/{id}`** → 200 `MeasurementResponse`

**`GET /measurements/{id}/result`** → 200 (분석이 끝나지 않아도 200)
```json
{ "measurementId": "…", "status": "COMPLETED", "failureCode": null,
  "analyzedAt": "2026-11-06T07:45:02Z",
  "hr": { "meanValue": 72.60, "validCount": 10, "totalCount": 11, "validRatio": 0.909,
          "segments": [
            { "startMs": 0, "endMs": 10000, "value": 70.00, "status": "VALID", "signalQuality": 0.85, "holdReason": null },
            { "startMs": 25000, "endMs": 35000, "value": null, "status": "HOLD", "signalQuality": 0.20, "holdReason": "LOW_PERIODICITY" } ] },
  "rr": { "meanValue": 14.75, "validCount": 4, "totalCount": 4, "validRatio": 1.000, "segments": [ … ] },
  "tags": ["CAFFEINE"], "condition": 4 }
```
- `hr`·`rr`는 `status`가 `COMPLETED`일 때만 채워집니다. 그 외에는 `null`입니다.
- `tags`·`condition`: 측정 메모(없으면 빈 배열·`null`).
- HR 단위는 bpm, RR 단위는 회/분입니다. `meanValue`는 **VALID 구간만의 평균**이고, 유효 구간이 없으면 `null`입니다.
- `HOLD` 구간은 신호 품질이 낮아 값을 내지 않은 구간이며, `holdReason`에 이유가 있습니다.
- `status: FAILED`면 `failureCode`에 실패 이유가 옵니다. 코드는 분석 엔진 기준입니다(전체 목록: `docs/작업자_연동_가이드.md`).
  - `NO_FACE` → 얼굴 위치 안내
  - `VIDEO_UNREADABLE`, `VIDEO_TOO_SHORT`, `ANALYSIS_ERROR`, `INVALID_RESULT`, `VIDEO_NOT_FOUND`, `DOWNLOAD_FAILED`, `WORKER_ERROR`, `LEASE_EXPIRED` → "분석하지 못했어요, 다시 측정"
- 구간의 `holdReason`: `ROI_LOST`(얼굴 위치), `LOW_PERIODICITY`·`OUT_OF_RANGE`·`ANALYSIS_ERROR`(신호 부족). 구간은 20초 길이·5초 간격이라 30초 영상에서 신호별 3개입니다.

**`GET /measurements?limit=20&before=…`** → 200 (최신순)
```json
{ "items": [ { "measurementId": "…", "status": "COMPLETED", "durationSec": 30.00,
               "hrMean": 72.60, "rrMean": 14.75, "createdAt": "…", "measuredAt": "…",
               "tags": ["CAFFEINE"], "condition": 4 } ],
  "nextBefore": "2026-11-06T06:03:57.744663Z" }
```
- 첫 페이지는 `before`를 생략합니다. 다음 페이지는 응답의 `nextBefore` 값을 **그대로** `before`에 넣습니다.
- `nextBefore`가 `null`이면 마지막 페이지입니다. `limit`은 1~50이고 기본값은 20입니다.
- 순서·`before`·`from`·`to`는 모두 `measuredAt`(측정 시각) 기준입니다(2026-11-23부터).
- **기간 필터(선택)**: `from`(이상)·`to`(미만)에 시각을 넣습니다. 시간대를 붙여 보내세요. `+`는 URL에서 `%2B`로 써야 합니다.
  예: 11월 6일(한국 시간) 하루 → `?from=2026-11-06T00:00:00%2B09:00&to=2026-11-07T00:00:00%2B09:00`

**`GET /measurements/daily-summary?from=2026-11-01&to=2026-11-30`** → 200 (추세 그래프·리포트용 날짜별 평균)
```json
{ "from": "2026-11-01", "to": "2026-11-30", "timeZone": "Asia/Seoul",
  "items": [ { "date": "2026-11-06", "measurementCount": 2, "hrMean": 72.05, "rrMean": 15.00 } ] }
```
- `from`·`to`: 날짜(`yyyy-MM-dd`), **둘 다 포함**, 최대 366일. 둘 다 필수입니다.
- `timeZone`(선택): 날짜를 자르는 기준 시간대이며 기본값은 `Asia/Seoul`입니다. 한국 시간 오전 8시 측정이 전날로 잡히지 않게 합니다.
- **분석이 끝난(COMPLETED) 측정만** 셉니다. 측정이 없는 날은 `items`에 나오지 않으니 앱에서 빈 칸으로 그립니다.
- `hrMean`·`rrMean`은 그날 측정들의 평균값(각 측정의 `meanValue` 평균)입니다.

**`DELETE /measurements/{id}`** → 204 / 404
- 목록·조회에서 바로 사라지고, 영상 파일은 서버가 1분 안에 삭제합니다.

### 주변 병원·약국·응급실 (앱 지도 탭)
**`GET /places/config`** → 200 `{ "kakaoJavaScriptKey": "…" }` (로그인 필요)
- 지도 탭이 카카오 지도를 그릴 JavaScript 키. 카카오 콘솔에 등록한 도메인(`https://waveeye-api.onrender.com`)에서만 동작합니다. 서버 설정이 없으면 503 `PLACES_NOT_CONFIGURED`.

**`POST /places/nearby`** → 200 (로그인 필요)
```json
{ "type": "pharmacy", "latitude": 37.5665, "longitude": 126.9780, "openNow": false }
```
- `type`: `hospital`(병·의원) / `pharmacy`(약국) / `emergency`(응급실), 대소문자 구분 없음
- 위치는 **주소(?lat=)가 아니라 본문**으로 보냅니다(요청 기록에 남지 않게). 서버는 위치를 저장하거나 로그에 남기지 않고, 응답에 `Cache-Control: no-store`를 붙입니다.
- `openNow`(선택): true면 지금 영업 중인 곳만(응급실은 항상 포함)

응답 (가까운 순, 최대 20곳, 좌표가 있는 곳만)
```json
{ "type": "pharmacy",
  "checkedAt": "2026-11-19T15:40:00+09:00",
  "source": "국립중앙의료원 (공공데이터포털)",
  "items": [ { "id": "C1110693", "name": "청실약국", "kind": "약국", "address": "서울특별시 중구 무교로 15 …",
               "phone": "02-3789-6953", "latitude": 37.56728, "longitude": 126.97892, "distanceKm": 0.12,
               "openStatus": "OPEN", "todayHours": "09:00~19:00" } ] }
```
- `openStatus`: `OPEN`(영업 중) / `CLOSED`(영업 종료) / `UNKNOWN`(시간 정보 없음) / `ALWAYS`(응급실 24시간)
- `todayHours`: **오늘 요일**의 운영 시간(2026-11-19 월·목 시간이 다른 약국 5곳으로 확인). 시간 정보가 없거나 응급실이면 null. 공휴일·임시 휴무는 반영되지 않을 수 있으니 화면에 "방문 전 전화로 확인해 주세요"와 출처(`source`)를 함께 보여 주세요. 자정을 넘기는 곳은 `"18:00~02:00"`처럼 옵니다.
- `distanceKm`: 보낸 위치에서의 직선거리(km, 소수 둘째 자리). 거리 제한은 없습니다(응급실은 멀 수 있음).
- 응급실 전용 전화번호는 위치 검색 결과에 없어 `phone`(대표 번호)만 옵니다.
- 같은 동네(약 100m)·같은 종류는 5분 동안 서버에 저장한 결과를 줍니다. 병·의원은 공공 API가 느려 첫 응답에 4초쯤 걸릴 수 있으니 불러오는 중 표시를 넣어 주세요.
- 오류: 400 `INVALID_PLACE_TYPE` / 400 `INVALID_LOCATION`(한국 좌표 위도 33~39, 경도 124~132가 아님) / 503 `PLACES_NOT_CONFIGURED`(서버 키 설정 없음) / 503 `PLACES_UNAVAILABLE`(공공 API 문제, 잠시 후 다시 시도)

### AI 리포트 해설
**`POST /reports/ai-summary`** → 200 (로그인 필요, `AI_SUMMARY` 동의 필요)
```json
{ "from": "2026-11-14", "to": "2026-11-20", "timeZone": "Asia/Seoul" }
```
- 리포트 화면에서 고른 기간 그대로(날짜, 둘 다 포함, 최대 92일). `timeZone`은 생략하면 `Asia/Seoul`.
- **고른 날짜 방식**(2026-11-20, 기록 탭 달력에서 하루씩 고름): `{ "dates": ["2026-11-10", "2026-11-13", "2026-11-17"], "timeZone": "Asia/Seoul" }` — 고른 날짜의 측정만 씁니다(최대 92개, 첫날~마지막 날 1년 안). 빈틈없이 이어진 날짜면 같은 기간을 보낸 것과 똑같이 처리합니다(저장된 해설 공유, 직전 같은 기간과 비교). 띄엄띄엄 골라도 **빠진 날에 기록이 하나도 없으면** 이어서 고른 것과 같게 처리합니다(2026-11-23). 빠진 날에 기록이 있으면 그 측정은 빼고 해설하며 비교는 없습니다. `from·to`와 `dates`를 둘 다 보내면 `dates`를 씁니다.
- `wholeMonth`(선택, 2026-11-23): 기록 탭 [이번 달 전체 선택]으로 고른 그대로면 `true`. 1일부터 같은 달 안이면 `이번 달`로 해설하고 지난달 전체와 비교합니다(아니면 무시).
- 기간의 측정 통계만 Claude(`claude-sonnet-5-5`, 지시문 v8)에 보내 3~5문장 해설을 받습니다: 기간종류(선택기간/이번달전체)·기간·유효 측정 횟수·측정 일수·품질 양호 횟수(심박·호흡 구간이 모두 유효)·평균/최고/최저 심박수·평균 호흡수·시간대별 평균 심박(아침 5~10시·낮 11~16시·저녁 17~22시·밤 23~4시, 측정이 있는 시간대가 2개 이상일 때).
- 비교: 이어진 기간이면 바로 앞 같은 길이 기간("직전 같은 기간"), 이번 달 전체면 지난달. **비교 기간에 측정이 3번 이상일 때만** 차이를 보냅니다. 메모·이메일·사용자 ID는 보내지 않습니다.
- **측정 메모 패턴**(지시문 v8, 2026-11-24): 기간 안 측정의 상황 태그·컨디션으로 묶음별 평균을 함께 보냅니다. 상황별은 "상황 없음"(태그 없는 측정)이 3번 이상이고 그와 평균 심박이 3 이상 다른 태그 묶음(3번 이상)이 있을 때만, 컨디션별은 좋음(4~5)·보통(3)·나쁨(1~2) 중 3번 이상 묶음이 2개 이상이고 차이가 3 이상일 때만 보냅니다. 해설은 차이가 가장 큰 하나를 한 문장으로 말하고(예: "커피를 마신 날의 측정은 평균 심박이 82회, 상황 없는 날은 74회였어요."), 원인("때문에")이나 조언은 말하지 않습니다. 메모를 남기지 않은 사용자는 v7과 같은 해설입니다.

응답
```json
{ "summary": "선택하신 기간에는 4일 동안 6번 측정했어요. 평균 심박수는 72회이고, …",
  "source": "AI", "cached": false, "generatedAt": "2026-11-20T01:12:00+00:00", "measurementCount": 6 }
```
- `source`: `AI`(Claude 해설, 서버 검사 통과) / `FALLBACK`(검사에 두 번 걸렸거나 호출 실패 → 서버가 숫자만 넣은 기본 문구) / `FIXED`(측정 3번 미만 → "기록이 더 쌓이면 알려 드릴게요.", 범위 밖 값 → "측정값이 이상해 보여요. 다시 재 보세요." — Claude를 부르지 않음)
- `cached`: 같은 기록으로 전에 만든 해설을 다시 준 것(하루 한도에 세지 않음). 첫 호출은 2~5초 걸릴 수 있으니 불러오는 중 표시를 넣어 주세요.
- 화면에 "AI가 측정 기록을 요약한 것으로, 의료 진단이 아니에요." 안내를 함께 보여 주세요.
- 오류: 400 `INVALID_PERIOD`·`INVALID_TIME_ZONE` / 403 `AI_CONSENT_REQUIRED`(동의 팝업 → `POST /consents` `AI_SUMMARY` 후 다시 호출) / 429 `AI_SUMMARY_LIMIT`(새 해설은 1인 하루 5번, 서비스 전체 하루 200번) / 503 `AI_SUMMARY_UNAVAILABLE`(서버 키 설정 없음)

### 오늘의 건강 상식 (앱 홈 카드)
**`GET /tips/today`** → 200 (로그인 필요)

응답
```json
{ "date": "2026-11-20", "id": "move-03", "topic": "운동",
  "tip": "오래 앉아 있다면 1시간마다 일어나 몸을 움직여 보세요.",
  "quiz": { "question": "오래 앉아 있는 시간을 줄이는 것도 건강에 도움이 된다.", "answer": "O",
            "explanation": "앉아 있는 시간을 줄이고 자주 일어나 움직이는 것이 권장돼요." },
  "source": "세계보건기구(WHO)" }
```
- 한국 날짜마다 하나씩 차례로 바뀝니다(그날은 모든 사용자에게 같은 상식, 60개를 다 보면 처음부터). `date`는 그 한국 날짜라, 앱은 "오늘 퀴즈를 풀었는지"를 `date`+`id`로 기억하면 됩니다.
- `answer`는 `O` 또는 `X`. 주제(`topic`)는 심박·호흡·수면·마음·운동·식습관·측정 요령 중 하나입니다.
- 상식은 서버 파일 `backend/WaveEye.Api/Data/health_tips.json`에 있습니다(DB 아님). 고치려면 파일을 고쳐 PR → 병합(자동 배포). 테스트가 길이·출처·쓰지 않는 말(진단·치료 등)을 확인합니다. Claude를 부르지 않습니다.

### 회원 탈퇴
**`DELETE /me`** → 204
- 영상, 동의 기록, 측정, 분석 결과, 계정이 **모두 영구 삭제**됩니다. 반드시 확인 화면을 거친 뒤 호출하세요.
- 성공하면 앱에서 로그아웃합니다. 옛 토큰으로 다른 API를 부르면 401 `ACCOUNT_NOT_FOUND`가 옵니다.

## 5. 영상은 언제 지워지나 (개인정보 안내 문구 작성용)

| 상황 | 영상 |
|---|---|
| 분석 완료 또는 최종 실패 | 서버가 1분 안에 삭제 |
| 개발용 보관(DEV_RETENTION)에 동의한 상태로 측정 | 분석 후에도 보관 → 동의를 철회하면 1분 안에 삭제 |
| 사용자가 측정 삭제 | 1분 안에 삭제 (보관 동의와 상관없음) |
| 업로드 후 확인 요청 없이 24시간 경과 | 측정을 실패 처리하고 삭제 |
| 회원 탈퇴 | 즉시 삭제 |

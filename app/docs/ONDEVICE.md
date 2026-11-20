# 휴대폰 분석 연결 안내

브랜치 `feature/on-device-analysis` (2026-11-16). 팀 결정(2026-11-13): **심박·호흡 모두 휴대폰에서 분석해 메인 화면에 보여 준다.**
서버 측정(영상 업로드)은 없애지 않고 로고 7번 누르기로 들어간다.

## 이미 준비된 것 (백엔드 담당)

| 파일 | 하는 일 |
|---|---|
| `shared/WaveEye.Analysis/` | 계산 라이브러리(서버 engine-0.2와 같은 계산, 버전 `analysis-0.2`) + 30초 기록기 `OnDeviceRecorder` + 서버로 보낼 결과 `DeviceReport` |
| `Platforms/Android/FrameAnalysisCamera.cs` | 미리보기 + 프레임 분석 카메라(시험판에서 옮김, 녹화 없음). 프레임마다 얼굴 원 평균 색 + 가슴 상자 흑백 96×48 |
| `Platforms/Android/OpenCvFlow.cs` | 가슴 움직임 계산(OpenCV 4.14.0 Farneback, 서버와 같은 설정) |
| `Platforms/Android/OnDeviceSetup.cs` | 기록기 만들기(OpenCV 연결·미리 불러오기 포함) |
| `Services/OnDevice/DeviceAnalysisService.cs` | 계산 → 서버에 측정 등록(`analysisMode: DEVICE`) → 결과 저장(`device-result`) → 결과 화면 모델 |
| `Services/OnDevice/OnDeviceTypes.cs` | `RgbSample`, `RoiLayout`(얼굴 원·가슴 상자 배치), `ChestImage` |

`AppServices.Analysis`는 측정마다 알아서 고른다: `capture.OnDevice`에 값이 있으면 휴대폰 분석, 없으면(영상만 있으면) 기존 서버 분석.
그래서 **기존 서버 측정 흐름은 그대로 동작**하고, 화면은 `AppServices.Analysis.AnalyzeAsync(capture)` 하나만 부르면 된다.

## 측정 화면 연결 (완료, 2026-11-16)

화면은 가을 작업(`proto/on-device` e3b4dc4)을 그대로 쓰고, 30초 뒤 계산·저장만 서버 저장으로 바꿨다.

| 화면 | 파일 | 하는 일 |
|---|---|---|
| 측정 준비 | `Pages/Measure/PrepPage.cs` | 기본은 휴대폰 분석용 카메라(`LiveCameraStage`: 얼굴 원 + 어깨·가슴 상자). `PrepPage(useServer: true)`면 녹화 카메라 |
| 실시간 측정 | `Pages/Measure/MeasuringPage.cs` | 카메라 프레임 → 기록기(`OnDeviceSetup.CreateRecorder()`) → (1초마다 `StreamRateMonitor`(재홍 스트리밍 엔진 `ai/engine/stream.py` PR #33 이식)로 실시간 심박 10초·호흡 13초부터(호흡은 13·15·20·25·30초에 계산), 0.2초마다 `StreamWave` 파형(맥박 6초·호흡 15초)을 카메라 위에 표시. 퍼짐이 작으면 진한 숫자, 아니면 흐린 숫자 "추정 중". 박동·호흡 횟수는 로그에만. 참고용·저장 안 함. 11-18판 `LiveRateMonitor`는 shared에 남겨 둠) → 30초(카메라 시각) → `capture.OnDevice` → `AppServices.Analysis` → 결과/품질 확인 화면 |
| 서버 분석 측정 | `Pages/Measure/ServerMeasuringPage.cs` | 예전 측정 화면(녹화 → 업로드 → 분석 서버). **로고 3초 안에 7번 누르기**로 들어감(로그인 상태만, `Ui.AddHiddenTestEntry` → `MeasureFlow.StartAsync(useServer: true)`) |

- 결과 화면의 "다시 측정하기"는 같은 방식으로 돌아간다(`MeasurementRecord.OnDevice`). 휴대폰 분석 결과도 서버에 저장되므로 "저장 안 함"은 서버 기록 삭제다.
- 카메라 프레임이 멈춰 30초가 안 차면 화면 시계 40초에 모은 값으로 끝내고, 25초 미만이면 결과 대신 "끊김"(FRAME_DROP) 안내.
- 저장 실패 시 "다시 시도" → 같은 `capture`로 다시 보내 계산을 다시 하지 않고 서버에도 한 번만 저장된다.
- 서버가 거절하는 코드(`UNKNOWN_ENGINE`·`INVALID_CAPTURE`·`INVALID_SEGMENTS` 등)는 다시 보내도 같으므로 안내 후 홈으로.

### 실기기 확인 (2026-11-16, SM-S948N, 내 PC 서버 + 운영 DB)
측정 2회 모두 촬영 → 계산 → 서버 저장 → 결과 화면 정상. 59.3~59.5fps, 가슴 빠짐 0장, 휴대폰 계산 23~43ms.
심박 83~86(구간 3/3 유효). 호흡은 실제 30초에 약 15번(분당 30회)이었는데, 허용 범위(8~28) 밖이라 일부 보류되고 나머지는 9.3·27.1·8.3으로 엇갈림 → 호흡 정확도 작업(AI 담당)에 넘김.

## 서버 쪽 변경을 시험할 때 (내 PC 서버)

결과 저장 API는 **2026-11-16 운영 서버에 배포됨**(PR #30, 서버만 먼저 병합). 일반 빌드 앱은 USB·PC 없이 휴대폰 분석을 쓴다.
아래는 서버 코드를 고쳐 운영에 넣기 전에 휴대폰으로 시험하고 싶을 때만 쓴다.

```powershell
cd backend; dotnet run --project WaveEye.Api --launch-profile http        # 터미널 1: 내 PC 서버 (운영 DB 사용)
& "$env:LOCALAPPDATAAndroidSdkplatform-toolsadb.exe" reverse tcp:5268 tcp:5268   # 휴대폰 localhost:5268 → PC (USB)
cd app; dotnet publish WaveEye.csproj -f net10.0-android -c Release -p:AndroidPackageFormats=apk -p:JsonSerializerIsReflectionEnabledByDefault=true -p:LocalApi=true
& "$env:LOCALAPPDATAAndroidSdkplatform-toolsadb.exe" install -r binRelease
et10.0-androidcom.waveeye.app-Signed.apk
```

- `-p:LocalApi=true`: 앱 서버 주소가 `http://localhost:5268`이 되고 HTTP를 허용한다(`AppConfig.cs`, `MainApplication.cs`). **이 APK는 다른 사람에게 보내지 않는다.**
- "인터넷 연결을 확인해 주세요"가 나오면 대부분 USB 통로가 끊긴 것 → `adb reverse`를 다시 실행.
- 시험이 끝나면 `-p:LocalApi=true` 없이 다시 만들어 설치한다(운영 서버 연결).

## 동의 화면

휴대폰 분석은 영상이 휴대폰 밖으로 나가지 않으므로 서버가 **건강정보 처리(`HEALTH_DATA`) 동의만** 확인한다.
영상 업로드(`VIDEO_UPLOAD`) 동의는 개발자 메뉴의 서버 측정에만 필요하다. 앱도 같은 기준으로 받는다(2026-11-16, 필요한 동의만 받기):

| 시점 | 받는 동의 | 코드 |
|---|---|---|
| 회원가입·카카오 첫 로그인 | 건강 데이터만 | `ServerErrors.RecordSignupConsentsAsync` |
| 메인 측정 시작(휴대폰 분석) | 건강 데이터가 없을 때만 묻기 | `EnsureConsentAsync(page)` |
| 로고 7번 → 서버 측정 | 영상 업로드(+ 건강 데이터)가 없을 때만 묻기 | `EnsureConsentAsync(page, useServer: true)` |

- 카카오 로그인 후 "가입 동의를 마쳤는지"는 서버의 `requiredSatisfied`(둘 다 필요)가 아니라 **건강 데이터 동의가 있는지**로 판단한다
  (`KakaoLogin.cs`). 안 그러면 영상 동의가 없는 새 사용자에게 약관 화면이 매번 다시 나온다.
- 화면 문구도 "영상은 저장하거나 서버로 보내지 않는다"로 바꿨다(측정 전 동의 창, 카카오 약관 화면 안내, 마이페이지 "개인정보 및 데이터 보호").
  약관 본문(`LegalTexts.Privacy`)은 그대로 둔다(틀린 내용은 없음, 확정 문구는 법무·화면 담당과 정할 것).
- 이미 두 동의를 다 한 기존 사용자는 아무것도 바뀌지 않는다.

## 처음 빌드할 때

OpenCV 파일(123MB)은 Git에 없다. 저장소 최상위 폴더에서 한 번 실행:

```powershell
powershell -ExecutionPolicy Bypass -File .\app\scripts\get-opencv.ps1
```

파일이 없으면 앱 빌드가 이 안내와 함께 멈춘다. APK 크기는 약 31MB → 64MB로 늘어난다(arm64 + x86_64).

## 확인하는 법

- 계산 테스트: `cd shared; dotnet test WaveEye.Shared.slnx` (정답지·기록기·서버 형식 확인)
- 휴대폰 기록(logcat): `[WaveEye/ondevice]` 계산 시간·HR·RR 요약, `WaveEye/opencv` OpenCV 불러오기 오류
- 서버에 저장된 결과: 운영 현황 화면(`/admin/`) 또는 앱 기록 탭

# 휴대폰 분석 연결 안내 (메인 측정 화면용)

브랜치 `feature/on-device-analysis` (2026-11-16). 팀 결정(2026-11-13): **심박·호흡 모두 휴대폰에서 분석해 메인 화면에 보여 준다.**
서버 측정(영상 업로드)은 없애지 않고 로고 7번 누르기 → 개발자 메뉴에서 쓴다.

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

## 측정 화면에서 할 일 (앱·서버 연동: 백엔드 담당이 진행, 2026-11-16 결정)

```csharp
using WaveEye.Platforms.Android;      // OnDeviceSetup
using WaveEye.Services.OnDevice;      // RoiLayout

// 1) 화면: 녹화 카메라(NativeCameraView) 대신 프레임 분석 카메라
readonly FrameAnalysisCameraView camera = new() { Roi = new RoiLayout(FaceRadius: 80, TopPad: 56, BottomPad: 24) };
readonly OnDeviceRecorder recorder = OnDeviceSetup.CreateRecorder();

// 2) 연결 (카메라 분석 스레드에서 불림 → 기록기는 스레드 안전)
camera.SampleReady += (sample, chest) => recorder.Add(sample, chest);
recorder.Completed += () => MainThread.BeginInvokeOnMainThread(OnRecordingDone);   // 30초가 차면 한 번

// 3) 시작
await camera.StartAsync();
recorder.Start(camera.TargetFps);
capture.StartedAt = DateTime.Now;

// 진행 표시: recorder.ElapsedSeconds (카메라 시각 기준, 0~30)

// 4) 끝나면
async void OnRecordingDone()
{
    camera.Stop();
    capture.OnDevice = await recorder.FinishAsync();         // 남은 가슴 계산을 기다림(보통 수 ms)
    capture.PreviewRunning = (capture.OnDevice?.FrameCount ?? 0) > 0;
    var outcome = await AppServices.Analysis.AnalyzeAsync(capture);   // 기존 결과 화면 흐름 그대로
}

// 화면을 나가거나 취소하면
recorder.Cancel();
camera.Stop();
```

주의할 점
- **30초를 다 채운 측정만 분석에 넘긴다.** 중간에 끊긴 기록은 서버가 받지 않는다(서버는 25~35초만 받음).
- 얼굴 원·가슴 상자 배치(`RoiLayout`)는 화면 그림과 카메라 계산이 같은 값을 써야 한다. 가슴 상자가 화면 밖으로 나가면 호흡수가 보류된다.
- 오류·재시도: `AnalyzeAsync`가 던지는 `ApiException`은 기존 서버 측정과 같다(네트워크 오류 등). 같은 `capture`로 다시 부르면 계산을 다시 하지 않고, 서버에도 중복으로 저장되지 않는다.
- 결과는 서버가 평균을 계산해 돌려준 값이다(앱과 서버 기록이 항상 같음). 결과 화면·기록·추이는 서버 분석 결과와 똑같이 동작한다.

## 동의 화면

휴대폰 분석은 영상이 휴대폰 밖으로 나가지 않으므로 서버가 **건강정보 처리(`HEALTH_DATA`) 동의만** 확인한다.
영상 업로드(`VIDEO_UPLOAD`) 동의는 개발자 메뉴의 서버 측정에만 필요하다. 동의 화면 문구·필수 여부를 어떻게 바꿀지는 화면 담당이 정한다
(지금 앱은 둘 다 필수로 받으므로 그대로 둬도 동작은 한다).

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

# 시험판: 기기 안 프레임 분석 (proto/on-device)

> **이 브랜치는 `main`에 병합하지 않습니다.** 지금 측정 화면·서버·분석 서버는 건드리지 않았습니다.
> (`PrepPage`, `MeasuringPage`, `CameraPreview`, `NativeCamera` 그대로)

## 1. 브랜치 만들기 (VS Code 터미널, 저장소 최상위 `WaveEye` 폴더)

```powershell
git switch main
git pull
git switch -c proto/on-device
# 받은 zip을 저장소 최상위에 풀어 덮어쓴 뒤
git add app
git commit -m "시험판: 기기 안 프레임 분석 시험 화면"
git push -u origin proto/on-device
```

GitHub에서 PR을 만들지 않거나, 만들더라도 **Merge 버튼은 누르지 않습니다** (main 병합 = 운영 배포).

## 2. 시험 화면 여는 법

소개·로그인·홈 화면 맨 위 **WaveEye 로고를 3초 안에 7번** 누르면 "온디바이스 시험" 화면이 열립니다.
로그인하지 않아도 됩니다. 화면 모양과 기존 기능은 그대로입니다.

| 순서 | 화면에서 확인할 것 |
|---|---|
| ② 미리보기 + 프레임 분석 | 카메라 화면 왼쪽 위 **"초당 처리 N 장"** (목표 60, 안 되면 30) |
| ③ 얼굴 맞춤 원 | 가운데 점선 원 안의 평균 R·G·B, 초록 값 그래프(최근 5초). 기록 중 **쌓인 장수·가장 긴 간격·끊김 횟수** |
| ④ 파일 | 30초가 끝나면 자동 저장 → **파일 공유** 버튼으로 팀 채팅에 올리기 |
| ⑤ 심박수 + 걸린 시간 | 결과 카드에 심박수와 **촬영 종료 → 결과까지 걸린 시간** (라이브러리 연결 전에는 파일 저장까지의 시간만) |
| ⑥ 시험표 | **시험표 한 줄 복사** → 아래 표에 붙여 넣기 |

끊김 기준: 프레임 간격이 보통 간격의 2.5배를 넘으면 1회로 셉니다. 시간은 카메라 센서 시각 기준이라, 화면이 잠깐 버벅여도 값은 끊기지 않고 쌓입니다.

## 3. 파일 형식 (임시 v0)

팀이 형식을 정하면 `Services/OnDevice/OnDeviceTrace.cs`의 `OnDeviceCsv`만 고치면 됩니다.

```text
# format=waveeye-ondevice-rgb v0 (임시)
# device=samsung SM-S948N, android=16, app=0.3.1
# started=2026-11-12T16:30:00, duration_s=29.983, frames=1789
# target_fps=60, avg_fps=59.63, frame=640x480, rotation=270, roi=center_circle, roi_radius_px=95, roi_step=2
# max_gap_ms=200.0, gaps=1, face_detection=none
t_ms,r,g,b,n_px,process_ms
0.000,150.0000,120.0249,100.0000,17000,1.20
16.667,150.0000,120.0863,100.0000,17000,1.20
```

| 열 | 뜻 |
|---|---|
| `t_ms` | 첫 프레임부터 지난 시간(ms, 카메라 센서 시각) |
| `r`, `g`, `b` | 가운데 원 안 평균 색(0~255). 얼굴 검출 없이 원 안만 사용 |
| `n_px` | 평균에 쓴 픽셀 수(2픽셀 간격) |
| `process_ms` | 그 프레임의 색 계산에 걸린 시간 |

파이썬에서 읽기: `pandas.read_csv(path, comment="#")`

## 4. 심박수 라이브러리 붙이기 (5번)

백엔드에서 C# 라이브러리를 받으면, `IHeartRateEstimator`를 구현하는 어댑터 하나를 만들고 한 줄로 연결합니다.

```csharp
using WaveEye.Services.OnDevice;

public sealed class BackendHrAdapter : IHeartRateEstimator
{
    public string Name => "백엔드 라이브러리 v?";
    public double? EstimateBpm(IReadOnlyList<RgbSample> samples, double fps)
    {
        // samples[i].R / .G / .B, 시각은 samples[i].TimestampNs → 라이브러리 입력 형식으로 바꿔서 호출
        return null;
    }
}

// 연결 (예: MauiProgram.CreateMauiApp 안)
OnDeviceHeartRate.Estimator = new BackendHrAdapter();
```

계산은 화면이 멈추지 않도록 백그라운드에서 실행되고, 걸린 시간은 자동으로 표시됩니다.

## 5. 시험표 (6번: 기기 3대 × 3회 이상)

"시험표 한 줄 복사"로 나온 줄을 그대로 붙여 넣으면 됩니다.

| 기기 | 회차 | 시각 | 목표 fps | 평균 fps | 쌓인 장수 | 가장 긴 간격(ms) | 끊김(회) | 파일 | 심박수(bpm) | 종료→결과(ms) | 비고 |
|---|---|---|---|---|---|---|---|---|---|---|---|
| SM-S948N | 1 |  |  |  |  |  |  |  |  |  |  |
| SM-S948N | 2 |  |  |  |  |  |  |  |  |  |  |
| SM-S948N | 3 |  |  |  |  |  |  |  |  |  |  |
| SM-F711N | 1 |  |  |  |  |  |  |  |  |  |  |
| SM-F711N | 2 |  |  |  |  |  |  |  |  |  |  |
| SM-F711N | 3 |  |  |  |  |  |  |  |  |  |  |
| SM-F966N | 1 |  |  |  |  |  |  |  |  |  |  |
| SM-F966N | 2 |  |  |  |  |  |  |  |  |  |  |
| SM-F966N | 3 |  |  |  |  |  |  |  |  |  |  |

비고에는 조명(실내등/창가), 거리, 움직임 여부를 적어 두면 나중에 비교하기 좋습니다.

## 바뀐 파일

| 파일 | 내용 |
|---|---|
| `Platforms/Android/FrameAnalysisCamera.cs` (새) | 시험 화면 전용 카메라: 미리보기 + 프레임 분석(녹화 없음), 원 안 평균 색 |
| `Services/OnDevice/OnDeviceTrace.cs` (새) | 30초 기록기, 끊김 통계, 파일 형식, 심박수 라이브러리 자리 |
| `Pages/Proto/OnDeviceTestPage.cs` (새) | 숨은 시험 화면 |
| `MauiProgram.cs` | 시험 화면 카메라 등록 1줄 |
| `Design/Ui.cs` | 로고 7번 누르기 → 시험 화면 (모양 변화 없음) |

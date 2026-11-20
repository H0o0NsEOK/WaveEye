# 휴대폰 분석 라이브러리

서버 분석 엔진(`ai/engine/analyze.py`)의 심박·호흡 계산을 C#으로 옮긴 것입니다. **현재 engine-0.2와 같은 계산**입니다(2026-11-13, PR #28: 호흡 대역 하한 0.12Hz, 호흡 최고점 1/f 가중). 기본 설정 `AnalysisConfig.Default` = engine-0.2, 옛 버전은 `AnalysisConfig.Engine01`. 앱(MAUI)이 가져다 써서, 영상을 서버로 보내지 않고 휴대폰 안에서 결과를 냅니다.
시험판(`proto/on-device`)에서 검증한 뒤 실제 기능 브랜치 `feature/on-device-analysis`로 옮겼습니다(2026-11-16, main 병합 예정 11-30~12-02). 이 라이브러리의 계산 버전은 **`analysis-0.2`**(`OnDeviceEngine.Version`)이며, 서버가 휴대폰 결과를 받을 때 이 값을 확인합니다.

| 폴더 | 내용 |
|---|---|
| `WaveEye.Analysis/` | 계산 라이브러리 (net10.0, 외부 패키지 없음) |
| `WaveEye.Analysis/OnDeviceRecorder.cs` | 30초 측정 기록기: 프레임마다 얼굴 색·시각을 모으고, 가슴 움직임은 녹화하면서 바로 계산 |
| `WaveEye.Analysis/DeviceReport.cs` | 모은 것 → 분석 → 서버로 보낼 결과(`POST /measurements/{id}/device-result` 본문) |
| `WaveEye.Analysis.Tests/` | 정답지와 비교하는 자동 테스트 (xUnit) |
| `WaveEye.Analysis.Tests/Golden/synthetic_engine01/` | 합성 영상 정답지 2개, engine-0.1로 만듦 (개인 정보 없음, `ai/tools/export_golden.py`) |
| `WaveEye.Analysis.Tests/Golden/synthetic_engine02/` | 합성 영상 정답지 3개, engine-0.2로 만듦 (60fps · 30fps · 얼굴이 작게 찍힌 영상) |
| `WaveEye.Analysis.Tests/Golden/real_20261112/` | 실제 측정 영상 3개의 정답지, engine-0.1로 만듦 (AI 담당 촬영, 숫자만, 저장소 포함 동의 받음 2026-11-12). 밝은 곳 30fps · 밝은 곳 60fps · 어두운 곳(실제 30fps로 찍힘) |

**각 정답지는 만들 때 쓴 엔진 설정(`meta.json`의 `config`)으로 계산해 비교합니다.** 그래서 옛 버전 정답지와 새 버전 정답지를 함께 시험할 수 있습니다. 실제 영상 정답지의 가슴 움직임 신호를 engine-0.2로 다시 계산한 값도 파이썬 새 엔진과 같은지 따로 확인합니다(`EngineVersionTests`).

## 실행

```powershell
cd shared
dotnet test WaveEye.Shared.slnx          # 통과! 이면 정상 (1~2초)
```

`Golden/` 아래 폴더는 자동으로 모두 시험합니다. 저장소에 넣지 않은 정답지를 더 시험하려면 폴더를 환경 변수로 알려 줍니다(여러 개는 `;`로 구분).

```powershell
$env:WAVEEYE_GOLDEN_DIRS = "C:\...\golden_jh"
dotnet test WaveEye.Shared.slnx
```

## 쓰는 법 (앱에서)

```csharp
using WaveEye.Analysis;

// 프레임마다 얼굴 영역 평균 색(R, G, B)을 모아 둔다
var frames = new List<Rgb>();               // 30초 × 초당 장 수
// ... 카메라 프레임마다 frames.Add(new Rgb(r, g, b));

var result = RppgAnalyzer.Analyze(new AnalysisInput(Fps: 60, FrameCount: frames.Count, Rgb: frames));
var hr = result.Summary.Single(s => s.SignalType == "HR");   // hr.MeanValue, hr.ValidCount / hr.TotalCount
```

결과 형식(구간 3개의 판정·값·이유, 평균)은 서버 엔진·DB(`analysis_segments`, `measurement_summaries`)와 같습니다.

**휴대폰 카메라에서는 프레임마다 실제 시각도 넘기세요**(`TimestampsSec`, 초 단위). 카메라는 간격이 조금씩 흔들리고 가끔 몇 장을 건너뛰는데(끊김), 시각을 주면 1/Fps 간격으로 다시 채운 뒤(선형 보간) 분석합니다. 주지 않으면 간격이 일정하다고 보고 그대로 분석합니다(영상 파일·정답지와 같음).

```csharp
var times = samples.Select(s => (s.TimestampNs - samples[0].TimestampNs) / 1e9).ToArray();
var result = RppgAnalyzer.Analyze(new AnalysisInput(fps, rgb.Length, rgb, TimestampsSec: times));
```

시험(합성 신호): 30초 동안 60장(3.3%)이 빠지면 보정 없이 74.6 → 보정 후 72.1 (정답 72). 간격이 일정하면 보정 전후 결과가 완전히 같습니다.

## 계산 순서

| 단계 | 파일 | 하는 일 | 파이썬 대응 |
|---|---|---|---|
| 1 | `Butterworth.cs` | 대역 필터 계수 | `scipy.signal.butter` |
| 2 | `Filters.cs` | 앞뒤로 필터링(끝부분 점대칭 확장) | `scipy.signal.filtfilt` |
| 3 | `Detrend.cs` | 느린 흐름 제거(λ=100). 역행렬 대신 띠 행렬 풀이 → 휴대폰에서 빠름 | `rPPG-Toolbox utils.detrend` |
| 4 | `Pos.cs` | 1.6초 창 색 정규화 → POS 맥박 신호 | `rPPG-Toolbox POS_WANG` |
| 5 | `RateEstimator.cs` | 주파수 분석 → 분당 횟수, peak_ratio | 엔진 `_estimate` |
| 6 | `RppgAnalyzer.cs` | 구간 나누기(20초 창, 5초 간격) → 판정 → 평균 | 엔진 `analyze`, `_judge` |
| (앞) | `Resampler.cs` | 프레임 간격 보정: 실제 시각으로 1/Fps 간격 다시 채우기 | (휴대폰 전용, 엔진에는 없음) |

`NumPyMath.cs`는 NumPy와 같은 순서로 더하고(pairwise sum) 파이썬 `round`와 같게 반올림하는 도우미입니다.

## 검증 결과 (2026-11-12)

정답지 5개(합성 2 + 실제 3, 60fps·30fps, "유효"·"값이 범위를 벗어남"·"얼굴 인식 부족" 포함)와 비교:

| 단계 | 엔진과의 차이 |
|---|---|
| 필터 계수 | 1e-16 수준 |
| POS 원신호 | **0 (완전히 같음)** |
| 추세 제거 · POS 필터 | 1e-13 수준 |
| 심박 추정 필터 · peak_ratio | 1e-10 이하 |
| 호흡 추정 필터 · peak_ratio | 1e-6 이하 (아래 참고) |
| **심박수·호흡수 값, 판정, 이유, 평균** | **모두 완전히 같음** |

- 테스트 78개 통과(2026-11-13: 프레임 간격 보정, engine-0.2 정답지·버전 비교 포함). 정답을 아는 가짜 신호(심박 55~110, 호흡 12~20)도 ±1 안에서 찾음.
- 속도: 30초 영상 분석 1회 **60fps 21ms, 30fps 13ms** (이 PC 기준. 휴대폰은 이보다 몇 배 느려도 1초 안).

**호흡 필터가 민감한 이유**: 호흡 대역(0.1~0.5Hz)은 초당 30~60장에 비해 아주 느려서, 엔진이 쓰는 3차 필터(b, a 계수 형태)가 계수의 아주 작은 차이(1e-16)에도 결과가 1e-7~1e-6만큼 흔들립니다. 파이썬끼리도 컴퓨터가 다르면 같은 정도로 다를 수 있습니다. 판정에는 영향이 없지만, 엔진을 고칠 기회가 있으면 필터를 2차 구간 묶음(SOS) 형태로 바꾸는 것을 AI 담당과 검토할 만합니다(결과가 조금 바뀌므로 정확도 실험과 함께).

## 앱에서 실제로 쓰는 순서 (2026-11-16)

```csharp
var recorder = OnDeviceSetup.CreateRecorder();            // 앱: Platforms/Android/OnDeviceSetup.cs (가슴 움직임 = OpenCV Farneback)
camera.SampleReady += (sample, chest) => recorder.Add(sample, chest);
recorder.Start(camera.TargetFps);                         // 30초가 차면 recorder.Completed
capture.OnDevice = await recorder.FinishAsync();
var outcome = await AppServices.Analysis.AnalyzeAsync(capture);   // DeviceReport.Build → 서버에 결과 저장
```

- 가슴 움직임은 카메라 스레드가 아닌 별도 작업 스레드에서 프레임 쌍마다 바로 계산합니다(쌍당 약 0.4ms). 촬영이 끝나면 거의 다 계산돼 있고, 메모리에는 바로 앞 이미지 1장만 둡니다.
- 구간 안에서 가슴을 쓸 수 있던 프레임이 절반에 못 미치면 그 구간 호흡은 "얼굴 인식 부족"(`ROI_LOST`)으로 보류합니다(심박은 그대로).
- 계산이 바뀌면 DB 모델 행 추가 → 백엔드 `DeviceAnalysis:CodeVersion` → `OnDeviceEngine.Version`을 함께 올립니다. 테스트가 백엔드 값과 같은지 확인합니다.

## 아직 안 한 것

- 메인 측정 화면 연결(백엔드 담당이 진행, `app/docs/ONDEVICE.md`)
- 휴대폰에서 얼굴 영역 정하기(지금은 서버처럼 얼굴 검출 결과를 넣거나, 넣지 않으면 모든 구간을 얼굴이 있는 것으로 봄)
- ~~휴대폰용 호흡 신호~~ → 2026-11-13 결정: 서버와 같은 가슴 optical flow(OpenCV 4.14.0 Farneback, 폰과 서버 값 차이 약 1e-8)
  - 2026-11-13 실험: 실제 정답지 3개에서 **얼굴 색만으로는 호흡수를 잴 수 없었음**. 서버(가슴 움직임) 16~22회/분인데 밝기·초록·POS 원신호는 6.6~12.7회/분(호흡이 아니라 느린 조명·자세 변화를 잡음). 휴대폰에서도 얼굴 아래(가슴) 영역의 움직임을 직접 재야 함

# 시험판: 기기 안 프레임 분석 (proto/on-device)

> **이 브랜치는 `main`에 병합하지 않습니다.**

> **2026-11-16 변경: 측정 흐름 자리 바꿈.** 아래 2~5장의 "온디바이스 시험" 화면(파일 공유·시험표 한 줄 복사)은 없어졌습니다.
> - **홈의 측정 버튼** → 측정 준비 → **실시간 측정(기기 안 분석, `Pages/Measure/MeasuringPage.cs`)** → 결과 / 측정 품질 확인 화면.
>   녹화·업로드 없이 30초 동안 얼굴 원 색 + 가슴 상자를 모아 휴대폰에서 심박수·호흡수를 계산합니다.
>   결과 화면의 '측정 안정도'(유효 구간 수)도 휴대폰 계산값입니다. 계산 기록은 logcat `WaveEye/rr`와 디버그 출력 `[WaveEye] on-device:`.
> - **로고 3초 안에 7번** (로그인 상태) → 예전 **서버 분석 측정**(`ServerMeasuringPage`: 녹화 → 업로드 → 분석 서버). 화면 제목에 "(서버 분석)"이 붙습니다.
> - 휴대폰 결과는 **서버에 저장되지 않습니다**(결과를 올리는 API가 아직 없음). "결과 저장하기"를 누르면 앱을 켜 둔 동안만 기록 탭에 보입니다.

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
| ③ 얼굴 원 + 가슴 상자 | 위쪽 점선 원 안의 평균 R·G·B, 초록 값 그래프(최근 5초). 아래 **어깨·가슴 상자**를 흑백 96×48로 줄인 그림(머리 쪽이 위면 방향 정상). 기록 중 **쌓인 장수·가장 긴 간격·끊김 횟수** |
| ④ 파일 | 30초가 끝나면 자동 저장(`rgb.csv` + `meta.json` + `chest_u8.bin` zip) → **파일 공유** 버튼으로 팀 채팅에 올리기 |
| ⑤ 심박수 + 걸린 시간 | 결과 카드에 심박수와 **촬영 종료 → 결과까지 걸린 시간** |
| ⑥ 시험표 | **시험표 한 줄 복사** → 아래 표에 붙여 넣기 |

끊김 기준: 프레임 간격이 보통 간격의 2.5배를 넘으면 1회로 셉니다. 시간은 카메라 센서 시각 기준이라, 화면이 잠깐 버벅여도 값은 끊기지 않고 쌓입니다.

## 3. 파일 형식 (정답지 형식에 맞춤)

분석 담당의 정답지 도구(`ai/tools/export_golden.py`)가 영상마다 만드는 폴더와 같은 모양입니다.
**파일 공유**를 누르면 `waveeye_ondevice_{기기}_{시각}.zip` 하나가 나가고, 안에 두 파일이 있습니다.

| 파일 | 내용 |
|---|---|
| `rgb.csv` | `frame, t_sec, r, g, b` — 정답지 `rgb.csv`와 **같은 열, 같은 숫자 표기, 머리말 없음** |
| `meta.json` | 정답지 `meta.json`과 같은 이름의 값(`device`, `fps`, `n_frames`, `width`, `height`, `duration_sec`, `reference_hr`, `note`) + `on_device`(목표 fps, 원 크기, 끊김, 프레임당 계산 시간) |

```text
frame,t_sec,r,g,b
0,0.0,150.0,120.0248668584157,100.0
1,0.016666667,150.0,120.0862743378567,100.0
```

정답지와 다른 점 (같은 코드로 읽을 수 있지만 값의 뜻이 조금 다름)

| | 정답지 | 휴대폰 시험판 |
|---|---|---|
| `t_sec` | `frame / fps` (일정 간격) | 카메라 센서 시각, 첫 프레임 = 0 (끊김이 있으면 실제 시각이 보임) |
| `r, g, b` | 얼굴 상자를 72×72로 줄인 뒤 평균(float32) | 화면 가운데 원 안 평균(2픽셀 간격, double), 얼굴 검출 없음 |
| `fps` | 영상 fps | 실제 평균 fps |

파이썬에서 읽기: `pandas.read_csv("rgb.csv")` (정답지와 같음)

## 3-1. 가슴 상자 (호흡수용)

카메라 화면을 아래로 늘려(높이 432dp) 얼굴 원은 위로 올리고, 그 아래에 **어깨·가슴 상자**를 그렸습니다.
상자 위치는 서버 엔진 `_chest_box`와 같은 규칙입니다(얼굴 상자 = 원을 감싸는 정사각형 기준).

| | 규칙 | 화면(dp, 원 반지름 80) |
|---|---|---|
| 위 | 턱 끝 = 얼굴 상자 아래 | 원 아래 끝 |
| 아래 | 얼굴 위에서 얼굴 높이 × 2.2 | 원 아래로 192 |
| 좌우 | 얼굴 폭 양쪽으로 0.2배씩(전체 1.4배) | 224 |

프레임마다 이 상자를 **흑백 96×48**(가로×세로, 엔진 `cv2.resize(g, (96, 48))`과 같음)로 줄여 넘깁니다.

- **방향 맞추기:** 카메라 프레임은 센서 방향(보통 옆으로 누운 채, `rotation=270`)으로 들어옵니다. 화면 좌표 → 바로 세운 프레임 → 원래 프레임 순서로 바꿔서 **가슴 그림의 위·아래 = 화면의 위·아래**가 되게 했습니다. 미리보기의 거울(좌우 반전)도 풀어서 녹화 영상과 같은 방향입니다. 계산은 `Services/OnDevice/FrameGeometry.cs`.
- **계산 확인:** 회전 0·90·180·270도 모두에서 OpenCV(`cvtColor` → `resize`)로 만든 결과와 비교해 픽셀 값 차이 최대 1(반올림 차이)이었습니다.
- **휴대폰에서 확인:** 정보 카드의 작은 흑백 그림이 화면과 같은 방향(머리 쪽이 위)이면 정상입니다.
- **파일:** `chest_u8.bin` = 프레임 수 × 48 × 96 uint8(상자가 화면 밖이던 프레임은 0). `meta.json`의 `on_device.chest`에 크기·규칙·상자 위치가 있습니다.

```python
import numpy as np
chest = np.fromfile("chest_u8.bin", np.uint8).reshape(-1, 48, 96)   # rgb.csv와 같은 프레임 순서
# 엔진과 같은 호흡 신호: engine._chest_signal(list(chest))
```

- **호흡수 라이브러리 자리:** `IRespirationEstimator`를 구현해 `OnDeviceRespiration.Estimator = new (어댑터)();`로 연결하면 결과 카드에 호흡수가 나옵니다. 연결 전에는 "호흡수 · 라이브러리 연결 전 (가슴 상자 N장 모음)"으로 표시됩니다.

## 4. 심박수 라이브러리 (5번, 연결됨)

백엔드가 만든 `shared/WaveEye.Analysis`(서버 엔진의 심박 계산을 C#으로 옮긴 것)를 연결했습니다.

| 파일 | 내용 |
|---|---|
| `WaveEye.csproj` | `..\shared\WaveEye.Analysis\WaveEye.Analysis.csproj` 참조 추가 |
| `Services/OnDevice/BackendHrAdapter.cs` | 원 안 평균 색 → 라이브러리 입력(`Rgb`)으로 바꿔 `RppgAnalyzer.Analyze` 호출, HR 평균 반환 |
| `MauiProgram.cs` | `OnDeviceHeartRate.Estimator = new BackendHrAdapter();` 한 줄 |

- 30초 기록이 끝나면 결과 카드에 심박수와 "촬영 종료 → 결과까지 N ms (파일 Xms + 계산 Yms)"가 나옵니다.
- 3개 구간(20초 창, 5초 간격) 중 "유효"가 하나도 없으면 "계산 불가"로 나옵니다.
- 얼굴 검출 결과는 아직 넣지 않습니다(라이브러리는 모든 구간을 얼굴이 있는 것으로 봄). 호흡수는 계산하지 않습니다.
- 계산은 화면이 멈추지 않도록 백그라운드에서 실행됩니다.

## 5. 시험표 (6번: 기기 3대 × 3회 이상)

"시험표 한 줄 복사"로 나온 줄을 그대로 붙여 넣으면 됩니다.
2026-11-13부터 복사되는 줄에 **호흡수** 칸이 들어갑니다(심박수 다음). 그 전에 기록한 줄은 호흡수를 재지 않아 `-`로 두었습니다. "종료→결과(ms)"는 전과 같이 파일 저장 + 심박수 계산 시간이고, 호흡수 계산 시간은 결과 카드에 따로 나옵니다.

| 기기 | 회차 | 시각 | 목표 fps | 평균 fps | 쌓인 장수 | 가장 긴 간격(ms) | 끊김(회) | 파일 | 심박수(bpm) | 호흡수(회/분) | 종료→결과(ms) | 비고 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| SM-S948N | 1 |  |  |  |  |  |  |  |  |  |  |  |
| SM-S948N | 2 |  |  |  |  |  |  |  |  |  |  |  |
| SM-S948N | 3 |  |  |  |  |  |  |  |  |  |  |  |
| SM-F711N | 1 | 11-13 09:44 | 30 | 30.0 | 900 | 67 | 0 | O | 88.5 | - | 295 |
| SM-F711N | 2 | 11-13 10:03 | 30 | 29.9 | 898 | 67 | 0 | O | 86.5 | - | 222 |
| SM-F711N | 3 | 11-13 10:04 | 30 | 30.0 | 900 | 67 | 0 | O | 86.4 | - | 93 |
| SM-F966N | 1 | 11-13 10:12 | 60 | 59.3 | 1780 | 83 | 3 | O | 74.8 | - | 106 |
| SM-F966N | 2 | 11-13 10:18 | 60 | 59.3 | 1778 | 83 | 3 | O | 77.3 | - | 79 |
| SM-F966N | 3 | 11-13 10:20 | 60 | 58.8 | 1765 | 100 | 5 | O | 74.4 | - | 53 |

비고에는 조명(실내등/창가), 거리, 움직임 여부를 적어 두면 나중에 비교하기 좋습니다.

## 바뀐 파일

| 파일 | 내용 |
|---|---|
| `Platforms/Android/FrameAnalysisCamera.cs` (새) | 시험 화면 전용 카메라: 미리보기 + 프레임 분석(녹화 없음), 원 안 평균 색 |
| `Services/OnDevice/OnDeviceTrace.cs` (새) | 30초 기록기, 끊김 통계, 파일 형식(정답지 형식), 심박수 라이브러리 자리 |
| `Pages/Proto/OnDeviceTestPage.cs` (새) | 숨은 시험 화면 |
| `MauiProgram.cs` | 시험 화면 카메라 등록 1줄 |
| `Design/Ui.cs` | 로고 7번 누르기 → 시험 화면 (모양 변화 없음) |
| `Services/OnDevice/BackendHrAdapter.cs` (새) | 백엔드 분석 라이브러리 연결 어댑터 |
| `WaveEye.csproj` | 분석 라이브러리 참조 1줄 |
| `Platforms/Android/OpenCvFlow.cs` (새, 백엔드) | 휴대폰 호흡수용 OpenCV Farneback 직접 호출 (설명: `docs/OPENCV_SPIKE.md`) |
| `scripts/get-opencv.ps1` (새, 백엔드) | OpenCV 파일(123MB, Git 제외) 내려받기 — **처음 한 번 실행** |
| `Services/OnDevice/FrameGeometry.cs` (새) | 화면 ↔ 카메라 프레임 좌표 변환(회전·거울), 가슴 상자 흑백 96×48 축소 |
| `Platforms/Android/BackendRrAdapter.cs` (새, 백엔드) | **호흡수 어댑터**: 가슴 상자 프레임 쌍마다 OpenCV Farneback(서버와 같은 설정, 여러 코어로 동시 계산) → 카메라 시각으로 끊김 보정 → 라이브러리 호흡 계산(engine-0.2). 가슴 상자가 화면 밖이던 프레임이 구간의 절반을 넘으면 그 구간은 "얼굴 인식 부족". 구간별 값은 logcat `WaveEye/rr` |
| `MauiProgram.cs` | 호흡수 어댑터 연결 1줄 (`OnDeviceRespiration.Estimator`) |

### 2026-11-16 자리 바꿈으로 바뀐 파일

| 파일 | 내용 |
|---|---|
| `Pages/Measure/MeasuringPage.cs` (새로 작성) | 홈 측정 버튼의 실시간 측정: 기기 안 분석 카메라 + 얼굴 원·가슴 상자 안내 + 진행률 → 휴대폰 계산 → 결과 화면 |
| `Pages/Measure/ServerMeasuringPage.cs` (이름 바꿈) | 예전 `MeasuringPage`(녹화 → 업로드 → 서버 분석). 로고 7번으로만 들어감 |
| `Pages/Proto/OnDeviceTestPage.cs` (삭제) | 시험 화면 |
| `Services/OnDevice/OnDeviceAnalysis.cs` (새) | 심박·호흡 계산 결과 → 결과 화면 모델(`MeasurementRecord`), 서버 결과와 같은 판단 보류 규칙 |
| `Services/OnDevice/OnDeviceTrace.cs` | 계산기가 평균값만이 아니라 구간 수·보류 사유도 돌려줌(`SignalEstimate`) |
| `Pages/Measure/PrepPage.cs`, `ResultPages.cs`, `Pages/Main/MainTabsPage.cs`, `Design/Ui.cs` | 측정 준비·다시 측정이 어느 흐름(기기 안 / 서버)인지 이어받음 |
| `Services/ServerServices.cs`, `Services/Models.cs` | 휴대폰 결과(`OnDevice`)는 서버 삭제를 부르지 않고, 저장하면 앱을 켜 둔 동안 기록에 남김 |
| `Design/LiveCameraStage.cs` (새, 11-16) | 실시간 측정 카메라 화면(크기 432 + 얼굴 원 + 어깨·가슴 상자)을 부품 하나로 묶음. **측정 준비 화면과 실시간 측정 화면이 같이 써서** 크기·비율·보조선이 똑같음. 준비 화면 조도 확인은 얼굴 원 안 밝기로 함 |
| `Pages/Measure/PrepPage.cs` (11-16) | 실시간 측정이면 `LiveCameraStage`, 서버 분석(로고 7번)이면 예전 `CameraPreview`(서버 분석 측정 화면과 같은 모양) |

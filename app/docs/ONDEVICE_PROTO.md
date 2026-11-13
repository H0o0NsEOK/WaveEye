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
| ④ 파일 | 30초가 끝나면 자동 저장(`rgb.csv` + `meta.json` zip) → **파일 공유** 버튼으로 팀 채팅에 올리기 |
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

| 기기 | 회차 | 시각 | 목표 fps | 평균 fps | 쌓인 장수 | 가장 긴 간격(ms) | 끊김(회) | 파일 | 심박수(bpm) | 종료→결과(ms) | 비고 |
|---|---|---|---|---|---|---|---|---|---|---|---|
| SM-S948N | 1 |  |  |  |  |  |  |  |  |  |  |
| SM-S948N | 2 |  |  |  |  |  |  |  |  |  |  |
| SM-S948N | 3 |  |  |  |  |  |  |  |  |  |  |
| SM-F711N | 1 | 11-13 09:44 | 30 | 30.0 | 900 | 67 | 0 | O | 88.5 | 295 |
| SM-F711N | 2 | 11-13 10:03 | 30 | 29.9 | 898 | 67 | 0 | O | 86.5 | 222 |
| SM-F711N | 3 | 11-13 10:04 | 30 | 30.0 | 900 | 67 | 0 | O | 86.4 | 93 |
| SM-F966N | 1 | 11-13 10:12 | 60 | 59.3 | 1780 | 83 | 3 | O | 74.8 | 106 |
| SM-F966N | 2 | 11-13 10:18 | 60 | 59.3 | 1778 | 83 | 3 | O | 77.3 | 79 |
| SM-F966N | 3 | 11-13 10:20 | 60 | 58.8 | 1765 | 100 | 5 | O | 74.4 | 53 |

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

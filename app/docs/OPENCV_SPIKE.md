# 앱에서 OpenCV Farneback 직접 호출 (휴대폰 호흡수용)

> 시험판 `proto/on-device`에서 확인하고, 실제 기능 브랜치 `feature/on-device-analysis`로 옮겼습니다(2026-11-16).
> 휴대폰 호흡수를 서버와 같은 방법(OpenCV Farneback, 서버 엔진 `_chest_signal`)으로 계산하기 위한 부분입니다.
> 처음 확인은 시험 브랜치 `proto/opencv-spike`에서 했고(2026-11-13), 그중 OpenCV 호출 부분만 이 브랜치로 옮겼습니다.
> 앱이 켜질 때 돌던 자체 시험 코드(`OpenCvSpike.cs`)는 옮기지 않았습니다(시험 브랜치에 기록으로 남아 있음).

## 확인 결과 (2026-11-13, 시험 브랜치)

| 확인 | 결과 |
|---|---|
| 바인딩 없이 OpenCV 넣기 | 성공. AAR을 `Bind="false"`로 넣고, 필요한 함수 4개(Mat 만들기, put/get, Farneback, 불러오기)만 JNI로 직접 호출 |
| OpenCV 버전 | 4.14.0 (서버 Colab과 같음) |
| 내 폰 (SM-S948N) Farneback 1회 (96×48) | **평균 0.44ms**, 최대 약 6ms |
| 에뮬레이터 | 평균 0.9ms |
| 합성 가슴 영상 호흡수 (정답 15) | **14.7 / 14.7 / 14.7** (15fps·60fps 모두) |
| 서버 OpenCV(파이썬)와 비교 | 프레임별 움직임 값 차이 1e-8 수준, **호흡수 같음** |
| APK 크기 | 31MB → 63.8MB (폰용 arm64 + 에뮬레이터용 x86_64). 폰용만 넣으면 줄어듦 |

## 파일

| 파일 | 내용 |
|---|---|
| `Platforms/Android/OpenCvFlow.cs` | OpenCV 직접 호출. `MedianVerticalFlow(prev, curr, w, h)` = 서버 `_chest_signal`의 한 프레임 쌍(설정 0.5, 3, 15, 3, 5, 1.2, 0 + 세로 움직임 중앙값) |
| `WaveEye.csproj` | `libs/opencv-4.14.0.aar`이 있을 때만 넣음(없으면 OpenCV 없이 빌드됨) |
| `scripts/get-opencv.ps1` | AAR 내려받기(123MB, GitHub 100MB 제한 때문에 Git 제외) + SHA-1 확인 |

## 처음 한 번: OpenCV 파일 받기

```powershell
powershell -ExecutionPolicy Bypass -File .\app\scripts\get-opencv.ps1
```

`app/libs/opencv-4.14.0.aar`이 생기면 평소처럼 빌드하면 됩니다. 파일이 없으면 앱은 빌드되지만, `OpenCvFlow`를 부르면 OpenCV를 찾지 못해 오류가 납니다.

## 쓰는 법 (호흡수 연결 때)

```csharp
using WaveEye.Platforms.Android;

// 카메라 프레임마다: 가슴 상자를 흑백 96×48로 줄인 byte[] (행 순서로 펼친 것)
float motion = OpenCvFlow.MedianVerticalFlow(prevChest, currChest, 96, 48);
// 30초 동안 모은 motion 값들 → 라이브러리 AnalysisInput.ChestMotion (길이 = 프레임 수 - 1) → 호흡수
```

- 서버는 모든 프레임(초당 60장)으로 계산한다. 1회 0.44ms라 초당 60장이면 1초에 약 26ms라서 폰에서도 모든 프레임으로 계산한다(서버와 결과를 맞추기 쉬움).
- 처음 부를 때 OpenCV를 불러온다(약 6ms). 미리 `OpenCvFlow.EnsureLoaded()`를 불러 두어도 된다.

## 막혔던 것

- **`dlopen failed: library "libopencv_java4.so" not found`**: C# 작업 스레드에서 `System.loadLibrary`를 바로 부르면 안드로이드가 호출한 앱을 몰라 앱 라이브러리 폴더를 찾지 않는다. → OpenCV의 자바 도우미 `OpenCVLoader.initLocal()`을 JNI로 불러 해결(실패 시 전체 경로로 `System.load`).

## 다음

1. ~~시험 화면: 얼굴 원 위로, 가슴 상자 안내~~ → 완료(앱 담당, 2026-11-13)
2. ~~카메라: 가슴 상자 흑백 96×48~~ → 완료(앱 담당, 2026-11-13, `Services/OnDevice/FrameGeometry.cs`)
3. ~~프레임마다 `MedianVerticalFlow` → 라이브러리 `ChestMotion` → 호흡수~~ → **완료(2026-11-13)**: `Platforms/Android/BackendRrAdapter.cs`, 시험 화면 결과 카드에 호흡수 표시
4. 실제 측정으로 서버 호흡수와 비교 (기기 3대), 11-21 결정
5. 팀원용 APK는 폰용(arm64)만 넣어 크기 줄이기

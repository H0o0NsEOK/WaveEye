# 시험: 앱에서 OpenCV Farneback 직접 호출 (proto/opencv-spike)

> **main에 병합하지 않는 시험 브랜치입니다.** 휴대폰 호흡수를 서버와 같은 방법(OpenCV Farneback)으로 계산할 수 있는지 확인했습니다.

## 결론 (2026-11-13)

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
| `Platforms/Android/OpenCvFlow.cs` | OpenCV 직접 호출. `MedianVerticalFlow(prev, curr, w, h)` = 서버 `_chest_signal`의 한 프레임 쌍 |
| `Platforms/Android/OpenCvSpike.cs` | 앱 시작 3초 뒤 자체 시험(화면·카메라 안 씀). 결과는 logcat 태그 `WaveEye/opencv` |
| `Platforms/Android/MainApplication.cs` | 자체 시험 호출 1줄 |
| `WaveEye.csproj` | `libs/opencv-4.14.0.aar`이 있을 때만 넣음 |
| `scripts/get-opencv.ps1` | AAR 내려받기(123MB, Git 제외) + SHA-1 확인 |

## 해 보는 법

```powershell
powershell -ExecutionPolicy Bypass -File .\app\scripts\get-opencv.ps1     # 처음 한 번
cd app
dotnet publish WaveEye.csproj -f net10.0-android -c Release -p:AndroidPackageFormats=apk -p:JsonSerializerIsReflectionEnabledByDefault=true
adb install -r bin\Release\net10.0-android\com.waveeye.app-Signed.apk
adb logcat -c; adb shell monkey -p com.waveeye.app -c android.intent.category.LAUNCHER 1
adb logcat -s WaveEye/opencv     # 약 5초 뒤 결과
```

## 막혔던 것

- **`dlopen failed: library "libopencv_java4.so" not found`**: C# 작업 스레드에서 `System.loadLibrary`를 바로 부르면 안드로이드가 호출한 앱을 몰라 앱 라이브러리 폴더를 찾지 않는다. → OpenCV의 자바 도우미 `OpenCVLoader.initLocal()`을 JNI로 불러 해결(실패 시 전체 경로로 `System.load`).

## 다음 (진행하기로 하면)

1. 카메라 프레임에서 가슴 상자를 흑백 96×48로 줄여 프레임마다 `MedianVerticalFlow` → 라이브러리 `AnalysisInput.ChestMotion`
2. 화면: 얼굴 원을 위로 올리고 가슴 상자 안내
3. 실제 측정으로 서버 호흡수와 비교 (기기 3대)
4. APK 크기: 폰용(arm64)만 넣기

# WaveEye 수정 사항

- `Resources/AppIcon/appicon.png`를 MAUI 앱 아이콘의 단일 기준 파일로 유지했습니다.
- `Resources/Images/waveeye_appimage.png`와 `waveeye_logo.png`는 앱 아이콘과 바이트 단위로 동일하여 제거했습니다. `Resources/AppIcon/appicon.png` 한 파일을 앱 아이콘과 웰컴 화면 이미지로 함께 사용하도록 설정했습니다. 아이콘 PNG는 1,053,999바이트에서 약 56KB로 최적화했습니다.
- 측정 준비 페이지 진입 즉시 카메라를 열던 코드를 제거했습니다. 카메라 권한 확인과 `CameraView` 생성/연결을 사용자가 프리뷰 시작 버튼을 누른 뒤 수행하도록 변경했습니다. 이로써 페이지 진입 시 카메라 네이티브 핸들러가 즉시 초기화되며 발생할 수 있는 강제 종료 가능성을 줄였습니다.

## 앱 아이콘 적용 확인

Android 런처는 설치된 앱의 아이콘을 캐시할 수 있습니다. 수정본을 빌드하기 전 `bin` 및 `obj`를 삭제하고, 에뮬레이터에서 기존 WaveEye 앱을 제거한 다음 다시 설치해 확인하세요.

```powershell
Remove-Item -Recurse -Force .\bin, .\obj -ErrorAction SilentlyContinue
dotnet build .\WaveEye.csproj -f net10.0-android
dotnet build .\WaveEye.csproj -t:Run -f net10.0-android
```

앱 아이콘을 확인할 때 기존 앱이 설치되어 있다면 에뮬레이터에서 WaveEye를 먼저 제거하세요. 아이콘 변경과 앱 내부의 스플래시 화면은 서로 다른 설정입니다.

## 주의

이 실행 환경에는 Windows Android SDK/에뮬레이터가 없어 빌드와 기기 실행을 직접 검증하지 못했습니다. 카메라 프리뷰는 `카메라 권한 및 프리뷰 시작` 버튼을 눌렀을 때 시도됩니다. 실제 심박수/호흡수 분석 알고리즘은 포함되지 않습니다.

# WaveEye 수정 사항

## 적용한 변경
- 앱 시작 화면을 `WelcomePage`에서 Figma 초안의 홈 화면(`MainPage`)으로 변경했습니다.
- 첫 실행 상태에 맞게 홈 화면의 심박수/호흡수 카드를 빈 기록 상태로 바꿨습니다. 임의의 72 BPM / 16 회/분 값을 첫 화면에 실제 기록처럼 표시하지 않습니다.
- 측정 준비/실시간 측정 카메라 프리뷰 위에 얼굴·상체 위치를 맞추기 위한 가이드 프레임을 추가했습니다.
- 사용되지 않는 `Resources/Images/waveeye_appimage.png` 중복 이미지를 제거했습니다.
- 앱 아이콘 원본을 1024×1024로 최적화하고, 화면 내 로고 이미지는 256×256으로 축소했습니다.
- `bin`, `obj`, `.git` 등 빌드 산출물과 Git 메타데이터를 ZIP에서 제외해 배포/공유 용량을 줄였습니다.

## 현재 구현 범위 및 검증 필요
- 카메라 프리뷰는 `CommunityToolkit.Maui.Camera`의 `CameraView`로 실제 전면 카메라를 시작하도록 구성되어 있습니다. Android 에뮬레이터/실기기에서 권한 허용 후 프리뷰가 나오는지 확인해야 합니다.
- 얼굴 검출, 조도/구도 자동 판정, RGB 영상 기반 심박수·호흡수 분석 알고리즘 및 영구 데이터베이스는 연결되어 있지 않습니다. 측정 완료 화면의 값과 그래프는 예시 데이터입니다.
- 이 실행 환경에는 .NET SDK가 없어 여기서 Android 빌드를 실행하지 못했습니다. Windows 개발 환경에서 아래 명령으로 빌드 및 실행을 확인해 주세요.

```powershell
dotnet build .\WaveEye.csproj -f net10.0-android
dotnet build .\WaveEye.csproj -t:Run -f net10.0-android
```

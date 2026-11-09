# WaveEye – Android 앱 (.NET MAUI)

스마트폰 전면 카메라로 심박수(HR)·호흡수(RR)를 추정하는 웰니스 앱의 프론트엔드입니다.
화면은 피그마 **WaveEye_UIUX_초안**(35개 화면)을 기준으로 구현했습니다.

## 실행

```powershell
Remove-Item -Recurse -Force .\bin, .\obj -ErrorAction SilentlyContinue
dotnet build .\WaveEye.csproj -f net10.0-android
dotnet build .\WaveEye.csproj -t:Run -f net10.0-android
```

> 에뮬레이터에서 카메라를 쓰려면 AVD 설정 → *Advanced Settings* → **Front camera를 `Webcam0`(PC 웹캠) 또는 `Emulated`** 로 지정해야 합니다.
> `None`이면 프리뷰가 나오지 않고 '카메라를 시작하지 못했어요' 안내가 표시됩니다.

## 폴더 구조

| 폴더 | 내용 |
|---|---|
| `Design/` | 색상 토큰(`Theme.cs`), 벡터 아이콘(`Icons.cs`), 공통 부품(`Ui.cs`), 일러스트·그래프·캘린더(`Drawables.cs`), 카메라 프리뷰(`CameraPreview.cs`) |
| `Services/` | 데이터 모델, 로그인·기록·프로필 저장소, 분석 서비스, 화면 전환 |
| `Pages/Auth/` | 스플래시, 서비스 소개, 로그인, 회원가입, 약관, 프로필 설정 |
| `Pages/Main/` | 하단 탭, 홈, 기록(캘린더), 마이페이지(+로그아웃 시트) |
| `Pages/Measure/` | 카메라 권한, 측정 준비, 실시간 측정, 결과, 저장 완료, 판단 보류 |
| `Pages/History/` | 추이 분석, 기록 상세, 건강 리포트(+PDF) |
| `Pages/My/` | 프로필 수정·저장, 앱 사용 가이드, 개인정보, 고객 지원, 공지사항 |

화면 클래스마다 `[피그마 N]` 주석으로 피그마 페이지 번호를 적어 두었습니다.

## 백엔드 연결 지점 (팀원용)

`Services/AppServices.cs`에서 구현체만 교체하면 화면 코드는 바꿀 필요가 없습니다.

| 인터페이스 | 현재 구현(기기 내 저장) | 교체 대상 |
|---|---|---|
| `IAuthService` | `LocalAuthService` (비밀번호는 해시로만 저장) | Supabase Auth |
| `IRecordRepository` | `LocalRecordRepository` | `measurement_sessions` / `measurement_summaries` 조회 |
| `IAnalysisService` | `LocalAnalysisService` | 영상 업로드 + `analysis_jobs` 상태 조회 API |

⚠ `LocalAnalysisService`는 서버 연결 전 화면 흐름 확인용으로 **영상을 분석하지 않고** 안정 시 범위의 값을 만듭니다.
발표·배포 전에 반드시 서버 분석 구현으로 교체하세요. (카메라 프레임이 없으면 판단 보류 화면으로 이동합니다.)

데이터 필드 이름은 DB 요구사항 정의서와 맞췄습니다: `MeasuredAt`↔`measured_at`, `HrBpm/RrPerMin`↔`mean_value`, `HrValidRatio`↔`valid_ratio`, `HoldReason`↔`hold_reason`.

## 설정값

- 측정 시간: `Services/Models.cs` → `MeasurementConfig.DurationSeconds` (팀 결정 30초, 서버는 25~35초 허용)
- 고객 지원 이메일: `Pages/My/MyPages.cs` → `SupportPage.SupportEmail` (입력하면 '이메일로 문의하기' 카드 표시)
- 약관 문구: `Pages/Auth/TermsPage.cs` → `LegalTexts` (법무 검토 후 확정 문구로 교체)

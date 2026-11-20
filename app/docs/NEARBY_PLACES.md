# 주변 병원·약국·응급실 찾기 ('지도' 탭)

하단 탭 가운데(측정과 기록 사이)의 **지도** 탭. 내 근처에서 지금 연 병원·약국·응급실을 지도 마커와 목록으로 보여 준다.

```
위치 허용 → [병원 | 약국 | 응급실] → 지도 마커 + 가까운 순 목록 → 전화 / 지도 / 길찾기
```

| 부분 | 하는 일 | 어디에 |
|---|---|---|
| 목록·영업 여부 | 국립중앙의료원 공공데이터(위치 기준 가까운 순) → 최대 20곳(거리 제한 없음, 응급실은 멀 수 있음), 오늘 영업시간으로 "영업 중" 계산(한국 시간) | 백엔드 `POST /places/nearby` |
| 지도 | 카카오 지도 웹 SDK를 앱 안 WebView로 띄움, 종류별 색 마커(병원 파랑·약국 초록·응급실 빨강), 글자는 세부 종류(의·병·종·한·치 / 약 / 응) | 앱 `Resources/Raw/places_map.html` |
| 키 | 공공데이터 키는 **서버에만**, 카카오 JavaScript 키는 서버가 내려줌 | 백엔드 `Places` 설정 |

- 위치는 검색할 때만 서버로 **요청 본문**에 담아 보내고(주소에 넣으면 요청 기록에 남을 수 있음), 앱·서버 어디에도 저장하지 않는다(서버 로그에도 남기지 않음, 공공데이터 호출 HttpClient의 로그도 끔).
- 같은 위치(약 100m)·같은 종류 결과는 서버가 5분 동안 메모리에 저장해 공공데이터 호출을 줄인다. "영업 중"은 매번 지금 시각으로 다시 계산한다.
- 지도를 못 불러와도(도메인 미등록·네트워크) 목록·전화·길찾기는 동작한다.
- 응급실은 영업시간 대신 "24시간"으로 표시한다. 응급실 전용 전화(`dutyTel3`)는 위치 검색 응답에 없어(2026-11-19 실제 응답 확인) 대표 전화로 건다.
- 응급실 탭은 전체 검색 범위를 유지하면서 지도만 기본 맞춤보다 한 단계 확대해 보여 준다.

## 처음 한 번: 준비할 것

### 1. 공공데이터포털 키 (무료)

[data.go.kr](https://www.data.go.kr)에서 아래 3개를 **활용신청**한다(같은 계정이면 인증키는 하나).

- 국립중앙의료원_전국 병·의원 찾기 서비스
- 국립중앙의료원_전국 약국 정보 조회 서비스
- 국립중앙의료원_전국 응급의료기관 정보 조회 서비스

마이페이지 → 개발계정에서 **일반 인증키(Decoding)** 를 복사한다. (Encoding 키를 넣으면 두 번 바뀌어 `SERVICE_KEY_IS_NOT_REGISTERED` 오류)

### 2. 카카오 콘솔

[내 애플리케이션](https://developers.kakao.com/console/app) → WaveEye 앱

1. **카카오맵 → 사용 설정 ON**
2. **앱 키 → JavaScript 키** 복사
3. **플랫폼 → Web(JavaScript SDK 도메인)** 에 지도 페이지의 기준 주소를 등록한다. 앱은 지도 페이지를 서버 주소를 기준으로 연다(`AppConfig.ApiBaseUrl`).
   - `https://waveeye-api.onrender.com` (일반 빌드)
   - `http://localhost:5268` (`-p:LocalApi=true` 시험 빌드를 쓸 때만)

### 3. 서버에 키 넣기 (비밀값: Git에 올리지 않음)

내 PC(개발):

```powershell
cd backend/WaveEye.Api
dotnet user-secrets set "PublicData:ServiceKey" "<공공데이터 Decoding 키>"
dotnet user-secrets set "Kakao:JavaScriptKey" "<카카오 JavaScript 키>"
```

Render(배포): Environment에 `PublicData__ServiceKey`(2026-11-19 넣음), `Kakao__JavaScriptKey` 추가 → 저장하면 다시 배포된다.

키가 없으면 `/places/*`만 503 `PLACES_NOT_CONFIGURED`이고 서버의 다른 기능은 그대로다(공공데이터 키 없음 → `/places/nearby`, 카카오 키 없음 → `/places/config`).

## API

자세한 모양은 `docs/백엔드_API_명세.md` "주변 병원·약국·응급실"(서버는 백엔드 담당이 관리).

| 요청 | 응답 |
|---|---|
| `GET /places/config` | `{ kakaoJavaScriptKey }` |
| `POST /places/nearby` 본문 `{ "type": "hospital", "latitude": 37.5665, "longitude": 126.9780 }` | `{ type, checkedAt, source, items: [{ id, name, kind, address, phone, latitude, longitude, distanceKm, openStatus, todayHours }] }` |

- 로그인 필요(다른 API와 같음). 오류: 400 `INVALID_PLACE_TYPE`·`INVALID_LOCATION`(국내 좌표 아님) / 503 `PLACES_NOT_CONFIGURED`(서버 키 없음)·`PLACES_UNAVAILABLE`(공공데이터 오류·지연, 10초 제한)
- `openStatus`: `OPEN`(영업 중) / `CLOSED`(영업 종료) / `ALWAYS`(24시간) / `UNKNOWN`(영업시간 정보 없음). 자정을 넘기는 영업(예: 18:00~02:00)도 계산한다. `todayHours`는 **오늘 요일** 시간(2026-11-19 월·목 시간이 다른 약국 5곳으로 확인).
- 설정(appsettings.json): `PublicData`(`MaxResults` 20, `CacheMinutes` 5, `TimeoutSeconds` 10), 키는 `PublicData:ServiceKey`·`Kakao:JavaScriptKey`.

## 서버 구현이 두 벌이었던 것 (2026-11-19 정리)

같은 날 백엔드 담당(main, `POST /places/nearby`, PR #34 배포)과 가을(이 브랜치, `GET /places/nearby`·`/places/config`)이 서버를 따로 만들어 하나로 합쳤다(PR #35).
가을 쪽에서 `/places/config`, 응답 모양(items·distanceKm·todayHours 문자열), `PLACES_NOT_CONFIGURED`, `no-store`를, main 쪽에서 위치를 본문으로 받기·HttpClient 로그 끄기·정확한 위치로 거리 계산·20곳을 택했다. 5km 거리 제한은 두지 않았다(응급실은 더 멀 수 있음). 앱은 `ApiClient.GetNearbyPlacesAsync`만 POST로 바뀌었다.

## 파일

| 파일 | 내용 |
|---|---|
| `backend/WaveEye.Api/Controllers/PlacesController.cs` | `GET /places/config`, `POST /places/nearby` |
| `backend/WaveEye.Api/Services/PlacesService.cs` | 입력 검사, 좌표 반올림, 5분 메모리 저장, 거리·정렬, 영업 중 계산 |
| `backend/WaveEye.Api/Clients/MedicalPlacesClient.cs` | 공공데이터 호출·XML 읽기(이 HttpClient는 로그를 끔: 키·좌표가 주소에 들어감) |
| `backend/WaveEye.Api/Options/PublicDataOptions.cs`, `KakaoOptions.cs`, `Models/Dtos/PlacesDtos.cs` | 설정, 응답 모양 |
| `backend/WaveEye.Api.Tests/PlacesTests.cs` | 38개(영업 중 계산·좌표 검사·캐시·오류·XML·로그 끄기·앱 응답 모양) |
| `app/Pages/Main/MapView.cs` | 지도 탭 화면 |
| `app/Resources/Raw/places_map.html` | 카카오 지도 페이지 |
| `app/Services/Places.cs`, `ApiClient.cs` | 응답 모양, API 호출 2개 |
| `app/Pages/Main/MainTabsPage.cs` | 탭 5개(홈·측정·**지도**·기록·마이페이지) |
| `app/Design/Icons.cs` | 아이콘 `map-pin`·`phone`·`navigation` |
| `app/Platforms/Android/AndroidManifest.xml` | 위치 권한, 전화 앱·길찾기 열기 |

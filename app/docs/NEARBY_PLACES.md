# 주변 병원·약국·응급실 찾기 ('지도' 탭)

하단 탭 가운데(측정과 기록 사이)의 **지도** 탭. 내 근처에서 지금 연 병원·약국·응급실을 지도 마커와 목록으로 보여 준다.

```
위치 허용 → [병원 | 약국 | 응급실] → 지도 마커 + 가까운 순 목록 → 전화 / 지도 / 길찾기
```

| 부분 | 하는 일 | 어디에 |
|---|---|---|
| 목록·영업 여부 | 국립중앙의료원 공공데이터(위치 기준 가까운 순) → 5km 안 최대 30곳, 오늘 영업시간으로 "영업 중" 계산(한국 시간) | 백엔드 `GET /places/nearby` |
| 지도 | 카카오 지도 웹 SDK를 앱 안 WebView로 띄움, 종류별 색 마커(병원 파랑·약국 초록·응급실 빨강), 글자는 세부 종류(의·병·종·한·치 / 약 / 응) | 앱 `Resources/Raw/places_map.html` |
| 키 | 공공데이터 키는 **서버에만**, 카카오 JavaScript 키는 서버가 내려줌 | 백엔드 `Places` 설정 |

- 위치는 검색할 때만 서버로 보내고, 앱·서버 어디에도 저장하지 않는다(서버 로그에도 남기지 않음).
- 같은 위치(약 100m)·같은 종류 결과는 서버가 5분 동안 메모리에 저장해 공공데이터 호출을 줄인다. "영업 중"은 매번 지금 시각으로 다시 계산한다.
- 지도를 못 불러와도(도메인 미등록·네트워크) 목록·전화·길찾기는 동작한다.
- 응급실은 영업시간 대신 "24시간"으로, 전화는 응급실 전화(`dutyTel3`)가 있으면 그 번호로 건다.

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
dotnet user-secrets set "Places:PublicDataServiceKey" "<공공데이터 Decoding 키>"
dotnet user-secrets set "Places:KakaoJavaScriptKey" "<카카오 JavaScript 키>"
```

Render(배포): Environment에 `Places__PublicDataServiceKey`, `Places__KakaoJavaScriptKey` 추가 → 저장하면 다시 배포된다.

키가 없으면 `/places/*`만 503 `PLACES_NOT_CONFIGURED`이고 서버의 다른 기능은 그대로다.

## API

| 요청 | 응답 |
|---|---|
| `GET /places/config` | `{ kakaoJavaScriptKey }` |
| `GET /places/nearby?type=hospital\|pharmacy\|emergency&lat=37.5665&lng=126.9780` | `{ type, checkedAt, source, items: [{ id, name, kind, address, phone, emergencyPhone, latitude, longitude, distanceKm, openStatus, todayHours }] }` |

- 로그인 필요(다른 API와 같음). 오류: 400 `INVALID_PLACE_TYPE`·`INVALID_LOCATION`(국내 좌표 아님) / 503 `PLACES_NOT_CONFIGURED`·`PLACES_UNAVAILABLE`(공공데이터 오류·지연, 10초 제한)
- `openStatus`: `OPEN`(영업 중) / `CLOSED`(영업 종료) / `ALWAYS`(24시간) / `UNKNOWN`(영업시간 정보 없음). 시작=끝, 시작·끝이 뒤바뀐 자료는 `UNKNOWN`으로 두어 "영업 중"이라고 단정하지 않는다. 자정을 넘기는 영업(예: 20:00~02:00)은 인정한다.
- 설정 `Places`(appsettings.json): `MaxResults` 30, `MaxDistanceKm` 5, `CacheSeconds` 300, `BaseUrl`.

## 처음 실제 키로 확인할 것

이 기능은 공공데이터 문서 페이지에 접속할 수 없는 환경에서 만들었다. 기능 이름(`getHsptlMdcncLcinfoInqire`·`getParmacyLcinfoInqire`·`getEgytLcinfoInqire`)과 응답 항목 이름(`dutyName`, `dutyAddr`, `dutyTel1`, `dutyTel3`, `dutyDivName`, `latitude`, `longitude`, `startTime`, `endTime`, `hpid`)은 국립중앙의료원 API의 알려진 이름으로 맞췄고, 같은 뜻의 다른 이름(`wgs84Lat`, `dutyDivNam` 등)도 함께 읽는다. 키를 넣은 뒤 각 종류를 한 번씩 불러 목록·영업 여부가 나오는지 확인하고, 다르면 `backend/WaveEye.Api/Services/PlaceRules.cs`의 이름만 고치면 된다. 서버 로그(`공공데이터 ... 오류 코드`)에 공공데이터 쪽 오류 코드가 남는다.

## 파일

| 파일 | 내용 |
|---|---|
| `backend/WaveEye.Api/Controllers/PlacesController.cs` (새) | `GET /places/config`, `GET /places/nearby` |
| `backend/WaveEye.Api/Services/PlaceService.cs` (새) | 입력 검사, 5분 메모리 저장, 거리 제한·정렬 |
| `backend/WaveEye.Api/Services/PlaceRules.cs` (새) | 응답 XML 읽기, 영업 중 판단, 거리 계산(테스트 대상) |
| `backend/WaveEye.Api/Clients/PublicMedicalClient.cs` (새) | 공공데이터 호출(키는 주소에만, 로그에 주소를 남기지 않음) |
| `backend/WaveEye.Api/Options/PlacesOptions.cs`, `Models/Dtos/PlaceDtos.cs` (새) | 설정, 응답 모양 |
| `backend/WaveEye.Api/Program.cs`, `appsettings.json` | 등록, `Places` 설정(키는 빈칸) |
| `backend/WaveEye.Api.Tests/PlaceRulesTests.cs` (새) | 31개(응답 읽기·오류 코드·영업 중 13가지·거리·국내 좌표·설정에 키가 없는지) |
| `app/Pages/Main/MapView.cs` (새) | 지도 탭 화면 |
| `app/Resources/Raw/places_map.html` (새) | 카카오 지도 페이지 |
| `app/Services/Places.cs` (새), `ApiClient.cs` | 응답 모양, API 호출 2개 |
| `app/Pages/Main/MainTabsPage.cs` | 탭 5개(홈·측정·**지도**·기록·마이페이지) |
| `app/Design/Icons.cs` | 아이콘 `map-pin`·`phone`·`navigation` |
| `app/Platforms/Android/AndroidManifest.xml` | 위치 권한, 전화 앱·길찾기 열기 |

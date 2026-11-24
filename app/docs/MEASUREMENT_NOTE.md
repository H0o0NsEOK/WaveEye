# 측정 메모 (상황 태그 + 컨디션) 앱 연결

2026-11-24 팀 결정. 결과 화면에서 상황 태그(여러 개)와 컨디션(1~5)을 고르고, 기록 상세에서 고칠 수 있다.
서버 API·저장은 끝났고(`PUT /measurements/{id}/note`, PR #67), 앱에서는 아래 함수만 부르면 된다. 화면(칩·5단계 선택)은 가을 담당.

## 코드와 화면 이름

`shared/WaveEye.Analysis/MeasurementNote.cs` 한 곳에만 있다(서버 허용 값과 같은지 백엔드 테스트가 확인).

| 코드 | 화면 이름 |
|---|---|
| `EXERCISE` | 운동 후 |
| `CAFFEINE` | 커피 |
| `SLEEP_LACK` | 잠 부족 |
| `TENSE` | 긴장 |
| `AFTER_MEAL` | 식사 후 |
| `RESTED` | 편히 쉰 뒤 |

```csharp
foreach (var t in WaveEye.Analysis.MeasurementNote.Tags)   // 칩: t.Code, t.Label (화면 순서)
string name = WaveEye.Analysis.MeasurementNote.ConditionLabel(3);   // "보통" (1 아주 나쁨 ~ 5 아주 좋음)
string label = WaveEye.Analysis.MeasurementNote.TagLabel("CAFFEINE"); // "커피"
```

## 저장

```csharp
await AppServices.Records.SaveNoteAsync(AppServices.UserEmail, record, selectedCodes, condition /* 1~5 또는 null */);
```

- **결과 화면**: [결과 저장하기]를 누를 때, 고른 것이 있으면(태그 1개 이상 또는 컨디션) 부른다. 결과는 측정이 끝날 때 이미 서버에 저장돼 있어서 메모만 덧붙는다.
- **기록 상세**: 메모를 고친 뒤 같은 함수를 부른다. 보낼 때마다 통째로 덮어쓴다(지우기 = 빈 목록 + `null`).
- 성공하면 `record.Tags`(코드 목록, 화면 순서)와 `record.Condition`이 서버에 저장된 값으로 바뀌고, 기록 목록 캐시도 함께 바뀐다.
- 실패하면 `ApiException`이 난다. **결과·기록은 그대로**이므로 저장 흐름은 막지 말고 "메모를 저장하지 못했어요. 기록 상세에서 다시 남길 수 있어요." 정도로 알린다.
  - `MEASUREMENT_NOT_COMPLETED`(409): 분석이 끝나지 않은 측정. 휴대폰 분석은 결과 화면에 왔으면 이미 완료라 보통 나오지 않는다.

## 읽기

- 기록 목록(`AppServices.Records.All(...)`)의 각 기록에 `Tags`·`Condition`이 들어 있다(서버 목록 응답에 포함).
- 기록 상세가 결과를 다시 받을 때(`ServerMapping.ApplyCounts`)도 채워진다.
- `record.HasNote`: 태그나 컨디션이 하나라도 있는지.

## 남은 일

- 결과 화면 "바로 피드백"(태그를 고르면 같은 태그 기록의 평균을 한 줄로): 계산 규칙은 석훈 쪽에서 `shared`에 추가 예정.
- AI 리포트 해설 v8(상황·컨디션별 패턴): 재홍 작업 후 서버 반영.

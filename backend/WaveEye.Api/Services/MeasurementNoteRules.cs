using WaveEye.Api.Errors;

namespace WaveEye.Api.Services;

/// <summary>
/// 측정 메모(2026-11-24 팀 결정): 결과 화면에서 사용자가 고르는 상황 태그(여러 개)와 컨디션(1~5).
/// 고르는 방식이라 자유 글은 받지 않는다(AI 해설에 그대로 넘겨도 지시문이 섞일 수 없다).
/// 허용 값은 DB 제약 ck_measurements_5·6과 같아야 한다(테스트가 SQL 파일과 비교).
/// </summary>
public static class MeasurementNoteRules
{
    /// <summary>상황 태그 코드(화면 순서). 앱 화면: 운동 후 · 커피 · 잠 부족 · 긴장 · 식사 후 · 편히 쉰 뒤</summary>
    public static readonly string[] Tags = ["EXERCISE", "CAFFEINE", "SLEEP_LACK", "TENSE", "AFTER_MEAL", "RESTED"];

    /// <summary>
    /// 태그 코드 → 앱 화면 이름(AI 리포트 해설 v8 상황별_평균에 이 이름으로 보낸다, 재홍 지시문 규칙 11의 이름과 같음).
    /// 앱 shared/WaveEye.Analysis/MeasurementNote.cs의 이름과 같아야 한다(테스트가 비교).
    /// </summary>
    public static string Label(string code) => code switch
    {
        "EXERCISE" => "운동 후",
        "CAFFEINE" => "커피",
        "SLEEP_LACK" => "잠 부족",
        "TENSE" => "긴장",
        "AFTER_MEAL" => "식사 후",
        "RESTED" => "편히 쉰 뒤",
        _ => code,
    };

    /// <summary>컨디션 값 → 앱 화면 이름(운영 현황 표시용, 앱 MeasurementNote.ConditionLabel과 같음)</summary>
    public static string ConditionLabel(int condition) => condition switch
    {
        1 => "아주 나쁨",
        2 => "나쁨",
        3 => "보통",
        4 => "좋음",
        5 => "아주 좋음",
        _ => condition.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    /// <summary>컨디션: 1 아주 나쁨 · 2 나쁨 · 3 보통 · 4 좋음 · 5 아주 좋음</summary>
    public const int ConditionMin = 1, ConditionMax = 5;

    /// <summary>
    /// 받은 태그를 검사해 저장할 모양으로 바꾼다: null이면 빈 목록(= 지우기), 겹친 것은 하나로, 순서는 <see cref="Tags"/> 순서.
    /// 모르는 코드가 하나라도 있으면 400 INVALID_TAG(대소문자도 정확히 같아야 한다 — 앱은 고정 코드만 보낸다).
    /// </summary>
    public static string[] NormalizeTags(IEnumerable<string>? tags)
    {
        if (tags is null) return [];
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tag in tags)
        {
            if (tag is null || Array.IndexOf(Tags, tag) < 0)
            {
                throw ApiException.BadRequest("INVALID_TAG", $"tags는 {string.Join(", ", Tags)} 중에서만 고를 수 있습니다.");
            }
            set.Add(tag);
        }
        return Tags.Where(set.Contains).ToArray();
    }

    /// <summary>컨디션은 없음(null) 또는 1~5. 밖이면 400 INVALID_CONDITION</summary>
    public static short? ValidateCondition(int? condition)
    {
        if (condition is null) return null;
        if (condition is < ConditionMin or > ConditionMax)
        {
            throw ApiException.BadRequest("INVALID_CONDITION", $"condition은 {ConditionMin}~{ConditionMax} 또는 null이어야 합니다.");
        }
        return (short)condition.Value;
    }
}

namespace WaveEye.Analysis;

/// <summary>
/// 측정 메모(2026-11-24 팀 결정): 결과 화면에서 고르는 상황 태그(여러 개)와 컨디션(1~5).
/// 코드는 서버(backend MeasurementNoteRules, DB 제약 ck_measurements_5·6)와 같아야 한다 → 백엔드 테스트가 이 파일과 비교한다.
/// 화면 이름·순서도 여기 하나에만 둔다(결과 화면·기록 상세·추이·바로 피드백이 같이 쓴다).
/// </summary>
public static class MeasurementNote
{
    public sealed record TagInfo(string Code, string Label);

    /// <summary>상황 태그(화면 순서)</summary>
    public static readonly TagInfo[] Tags =
    [
        new("EXERCISE", "운동 후"),
        new("CAFFEINE", "커피"),
        new("SLEEP_LACK", "잠 부족"),
        new("TENSE", "긴장"),
        new("AFTER_MEAL", "식사 후"),
        new("RESTED", "편히 쉰 뒤"),
    ];

    public const int ConditionMin = 1, ConditionMax = 5;

    /// <summary>컨디션 이름(1~5)</summary>
    public static string ConditionLabel(int condition) => condition switch
    {
        1 => "아주 나쁨",
        2 => "나쁨",
        3 => "보통",
        4 => "좋음",
        5 => "아주 좋음",
        _ => throw new ArgumentOutOfRangeException(nameof(condition), condition, "컨디션은 1~5"),
    };

    /// <summary>태그 코드 → 화면 이름(모르는 코드면 코드 그대로)</summary>
    public static string TagLabel(string code) => Tags.FirstOrDefault(t => t.Code == code)?.Label ?? code;

    /// <summary>서버에 보낼 모양으로: 모르는 코드는 빼고, 겹친 것은 하나로, 화면 순서대로(서버도 같은 규칙으로 저장)</summary>
    public static List<string> Normalize(IEnumerable<string>? codes)
    {
        var set = new HashSet<string>(codes ?? [], StringComparer.Ordinal);
        return Tags.Where(t => set.Contains(t.Code)).Select(t => t.Code).ToList();
    }
}

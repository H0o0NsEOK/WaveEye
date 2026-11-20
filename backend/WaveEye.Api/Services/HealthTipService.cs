using System.Text.Json;
using WaveEye.Api.Models.Dtos;

namespace WaveEye.Api.Services;

/// <summary>
/// 오늘의 건강 상식(앱 홈 카드, GET /tips/today).
///
/// 상식은 DB가 아니라 파일(<c>Data/health_tips.json</c>)에 둔다(2026-11-20 결정, A안).
///   - 자주 바뀌지 않는 글이라 고칠 때 PR → main 병합(= 자동 배포)이면 충분하고, 고친 내역이 Git에 남는다.
///   - 새 테이블이 없으니 DB 명세서를 고칠 필요가 없다.
///   - 테스트(HealthTipTests)가 같은 검사(<see cref="Validate"/>)로 길이·출처·금지 표현을 확인한다.
///
/// 고르는 방법: 한국 날짜의 일련번호(DayNumber)를 상식 개수로 나눈 나머지 → 그날은 모든 사용자에게 같은 상식,
/// 자정(한국 시간)이 지나면 다음 상식, 끝까지 가면 처음부터 다시. 따로 바꿔 주는 작업이 필요 없다.
/// Claude를 부르지 않는다: 사람이 쓰고 검토한 문장만 보여 준다(AI가 만든 건강 정보가 틀릴 위험을 피함).
///
/// 서버가 시작할 때 파일을 한 번 읽어 메모리에 둔다(싱글턴). 파일이 없거나 검사에 걸리면 서버가 시작하지 않는다
/// → Render는 새 버전이 뜨지 않으면 이전 버전을 계속 쓰므로, 잘못 고친 파일이 사용자에게 나가지 않는다.
/// </summary>
public class HealthTipService
{
    public const string FileName = "health_tips.json";
    public const int MaxTipLength = 80, MaxQuestionLength = 50, MaxExplanationLength = 90;
    public static readonly string[] Topics = ["심박", "호흡", "수면", "마음", "운동", "식습관", "측정 요령"];

    /// <summary>진단·치료처럼 들리는 말은 쓰지 않는다(웰니스 앱, 의료기기 아님)</summary>
    public static readonly string[] ForbiddenWords = ["진단", "치료", "처방", "완치", "복용", "질환", "질병", "부정맥", "위험"];

    private static readonly TimeZoneInfo Korea = TimeZoneInfo.FindSystemTimeZoneById("Asia/Seoul");
    private readonly IReadOnlyList<HealthTip> _tips;
    private readonly TimeProvider _time;

    public HealthTipService(TimeProvider time, ILogger<HealthTipService> logger)
        : this(Load(Path.Combine(AppContext.BaseDirectory, "Data", FileName)), time)
    {
        logger.LogInformation("건강 상식 {Count}개를 읽었습니다.", _tips.Count);
    }

    internal HealthTipService(IReadOnlyList<HealthTip> tips, TimeProvider time)
    {
        var problems = Validate(tips);
        if (problems.Count > 0)
            throw new InvalidOperationException($"{FileName} 검사 실패: {string.Join(" / ", problems.Take(5))}");
        _tips = tips;
        _time = time;
    }

    /// <summary>오늘(한국 날짜)의 상식</summary>
    public TodayTipResponse GetToday()
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_time.GetUtcNow(), Korea).DateTime);
        var tip = _tips[PickIndex(today, _tips.Count)];
        return new TodayTipResponse(
            today.ToString("yyyy-MM-dd"), tip.Id, tip.Topic, tip.Tip,
            new TipQuiz(tip.Quiz.Question, tip.Quiz.Answer, tip.Quiz.Explanation), tip.Source);
    }

    /// <summary>날짜 → 몇 번째 상식인지. 날마다 1씩 늘고, 개수만큼 지나면 처음으로 돌아온다.</summary>
    internal static int PickIndex(DateOnly date, int count) => date.DayNumber % count;

    internal static IReadOnlyList<HealthTip> Load(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException($"건강 상식 파일이 없습니다: {FileName}", path);
        var file = JsonSerializer.Deserialize<HealthTipFile>(File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web))
                   ?? throw new InvalidOperationException($"{FileName}을 읽지 못했습니다.");
        return file.Tips ?? [];
    }

    /// <summary>상식 목록 검사. 문제가 없으면 빈 목록. 서버 시작과 테스트가 같이 쓴다.</summary>
    internal static List<string> Validate(IReadOnlyList<HealthTip> tips)
    {
        var problems = new List<string>();
        if (tips.Count == 0) { problems.Add("상식이 하나도 없음"); return problems; }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var texts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in tips)
        {
            string who = string.IsNullOrWhiteSpace(t.Id) ? "(id 없음)" : t.Id;
            if (string.IsNullOrWhiteSpace(t.Id)) problems.Add("id 없음");
            else if (!ids.Add(t.Id)) problems.Add($"{who}: id 중복");
            if (!Topics.Contains(t.Topic)) problems.Add($"{who}: 주제가 목록에 없음({t.Topic})");
            if (string.IsNullOrWhiteSpace(t.Source)) problems.Add($"{who}: 출처 없음");

            CheckText(problems, who, "상식", t.Tip, MaxTipLength);
            if (!string.IsNullOrWhiteSpace(t.Tip) && !texts.Add(t.Tip.Trim())) problems.Add($"{who}: 같은 상식이 이미 있음");

            if (t.Quiz is null) { problems.Add($"{who}: 퀴즈 없음"); continue; }
            CheckText(problems, who, "퀴즈", t.Quiz.Question, MaxQuestionLength);
            CheckText(problems, who, "설명", t.Quiz.Explanation, MaxExplanationLength);
            if (t.Quiz.Answer is not ("O" or "X")) problems.Add($"{who}: 정답은 O 또는 X");
        }
        return problems;
    }

    private static void CheckText(List<string> problems, string who, string what, string? text, int max)
    {
        if (string.IsNullOrWhiteSpace(text)) { problems.Add($"{who}: {what} 비어 있음"); return; }
        if (text.Length > max) problems.Add($"{who}: {what}이 {max}자를 넘음({text.Length}자)");
        if (text.Contains('\n')) problems.Add($"{who}: {what}에 줄바꿈");
        if (!text.TrimEnd().EndsWith('.')) problems.Add($"{who}: {what}이 마침표로 끝나지 않음");
        foreach (var w in ForbiddenWords)
            if (text.Contains(w, StringComparison.Ordinal)) problems.Add($"{who}: {what}에 쓰지 않는 말({w})");
    }
}

/// <summary>health_tips.json 한 줄(상식 하나)</summary>
public sealed class HealthTip
{
    public string Id { get; set; } = "";
    public string Topic { get; set; } = "";
    public string Tip { get; set; } = "";
    public HealthTipQuiz? Quiz { get; set; }
    public string Source { get; set; } = "";
}

public sealed class HealthTipQuiz
{
    public string Question { get; set; } = "";
    public string Answer { get; set; } = "";   // "O" 또는 "X"
    public string Explanation { get; set; } = "";
}

internal sealed class HealthTipFile
{
    public List<HealthTip>? Tips { get; set; }
}

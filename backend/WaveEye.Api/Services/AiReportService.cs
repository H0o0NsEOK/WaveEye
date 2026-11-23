using Microsoft.Extensions.Options;
using WaveEye.Api.Clients;
using WaveEye.Api.Errors;
using WaveEye.Api.Models;
using WaveEye.Api.Models.Dtos;
using WaveEye.Api.Options;
using WaveEye.Api.Repositories;

namespace WaveEye.Api.Services;

/// <summary>해설 만들기 결과. Store = DB에 저장할지(호출 실패로 만든 기본 문구는 저장하지 않아 다음에 다시 시도한다)</summary>
internal record AiGenerateResult(string Text, string Source, bool Store);

/// <summary>
/// AI 리포트 해설(POST /reports/ai-summary). 순서:
///   ① 기간·시간대 검사 → ② AI_SUMMARY 동의 확인 → ③ 기간 통계(숫자)로 입력 만들기
///   → ④ 측정 3번 미만·범위 밖 값이면 Claude 없이 고정 문장 → ⑤ 같은 기록의 저장된 해설이 있으면 그대로(한도에 세지 않음)
///   → ⑥ 하루 한도(1인 5회·전체 200회) → ⑦ Claude 호출 + 출력 검사, 걸리면 1번 더, 그래도 걸리면 기본 문구(팀 결정 2026-11-20)
///   → ⑧ 저장 후 응답
/// Claude에는 숫자 JSON만 보낸다(메모·이메일·사용자 ID 없음). 답변 내용은 로그에 남기지 않는다(검사 이유 코드만).
/// </summary>
public class AiReportService(
    AiReportRepository repository,
    ConsentService consentService,
    IAiSummaryModel model,
    IOptions<AiReportOptions> options,
    IOptions<AdminOptions> adminOptions,
    ILogger<AiReportService> logger)
{
    public const int MaxDays = 92;
    private readonly AiReportOptions _options = options.Value;

    /// <summary>
    /// 기간 또는 고른 날짜로 해설. dates가 있으면 from·to는 무시하고 고른 날짜의 측정만 쓴다.
    /// wholeMonth: 기록 탭 [이번 달 전체 선택]으로 고름 → 기간종류 "이번달전체", 지난달과 비교(1일부터 같은 달 안일 때만, 아니면 선택기간)
    /// </summary>
    public Task<AiSummaryResponse> GetSummaryAsync(Guid userId, DateOnly? from, DateOnly? to, IReadOnlyList<DateOnly>? dates, string? timeZone, CancellationToken ct, bool wholeMonth = false)
    {
        if (dates is { Count: > 0 }) return GetSummaryForDatesAsync(userId, dates, timeZone, wholeMonth, ct);
        if (from is null || to is null)
            throw ApiException.BadRequest("INVALID_PERIOD", "from·to(기간) 또는 dates(고른 날짜)를 보내야 합니다.");
        return GetSummaryAsync(userId, from.Value, to.Value, timeZone, ct, wholeMonth);
    }

    /// <summary>고른 날짜(하루씩)로 해설. 빈틈없이 이어진 날짜면 기간과 똑같이 처리한다(저장된 해설·비교 공유)</summary>
    async Task<AiSummaryResponse> GetSummaryForDatesAsync(Guid userId, IReadOnlyList<DateOnly> dates, string? timeZone, bool wholeMonth, CancellationToken ct)
    {
        var sorted = ValidateDates(dates);
        if (AiReportRules.IsContiguous(sorted)) return await GetSummaryAsync(userId, sorted[0], sorted[^1], timeZone, ct, wholeMonth);
        var tz = ValidatePeriod(sorted[0], sorted[^1], timeZone, MaxDatesSpanDays);
        await EnsureConsentAsync(userId, ct);
        var current = await repository.GetMeansForDatesAsync(userId, sorted, tz, ct);
        // 사용자는 보통 기록이 있는 날(점 찍힌 날)만 누른다. 사이에 빠진 날에 기록이 하나도 없으면
        // 이어서 고른 것과 결과가 같으므로 기간으로 처리한다(직전 같은 기간과 비교, 저장된 해설 공유). 2026-11-23
        if (sorted[^1].DayNumber - sorted[0].DayNumber + 1 <= MaxDays)
        {
            var whole = await repository.GetMeansAsync(userId, sorted[0], sorted[^1], tz, ct);
            if (GapsAreEmpty(current.Count, whole.Count))
                return await GetSummaryAsync(userId, sorted[0], sorted[^1], timeZone, ct, wholeMonth);
        }
        // 빠진 날에 기록이 있으면(그 측정은 빼고 해설) "같은 기간"이 없어 비교하지 않는다
        var input = AiReportRules.BuildInput(current, null, PeriodKinds.Selected, AiReportRules.FormatPeriod(sorted[0], sorted[^1]));
        var datesKey = string.Join(",", sorted.Select(d => d.ToString("yyyy-MM-dd")));
        return await SummarizeAsync(userId, sorted[0], sorted[^1], input, AiReportRules.Hash(sorted[0], sorted[^1], input, datesKey), ct);
    }

    /// <summary>
    /// 고른 날짜의 측정 수가 첫날~마지막 날 전체의 측정 수와 같으면 빠진 날에는 기록이 없다.
    /// 두 조회는 날짜 조건만 다르고 나머지 조건(분석 완료·삭제 제외)이 같아서, 수가 같으면 같은 측정들이다.
    /// </summary>
    internal static bool GapsAreEmpty(int pickedCount, int rangeCount) => pickedCount == rangeCount;

    /// <summary>띄엄띄엄 고른 날짜는 최대 92개, 첫날~마지막 날은 1년 안</summary>
    public const int MaxDatesSpanDays = 366;

    internal static IReadOnlyList<DateOnly> ValidateDates(IReadOnlyList<DateOnly> dates)
    {
        var sorted = dates.Distinct().Order().ToList();
        if (sorted.Count > MaxDays)
            throw ApiException.BadRequest("INVALID_PERIOD", $"AI 해설은 날짜를 최대 {MaxDays}개까지 고를 수 있습니다.");
        return sorted;
    }

    async Task EnsureConsentAsync(Guid userId, CancellationToken ct)
    {
        var active = await consentService.GetActiveAsync(userId, ct);
        if (!active.Any(c => c.Purpose == ConsentPurposes.AiSummary))
        {
            throw ApiException.Forbidden("AI_CONSENT_REQUIRED", "AI 해설을 보려면 측정 통계를 Anthropic에 보내는 데 동의해야 합니다(AI_SUMMARY).");
        }
    }

    public async Task<AiSummaryResponse> GetSummaryAsync(Guid userId, DateOnly from, DateOnly to, string? timeZone, CancellationToken ct, bool wholeMonth = false)
    {
        var tz = ValidatePeriod(from, to, timeZone);

        await EnsureConsentAsync(userId, ct);

        var current = await repository.GetMeansAsync(userId, from, to, tz, ct);
        // 비교 기간(전달서 v6): 이번 달 전체 → 지난달 전체, 그 밖 → 바로 앞 같은 길이(5일을 골랐으면 바로 앞 5일)
        var kind = IsWholeMonth(from, to, wholeMonth) ? PeriodKinds.WholeMonth : PeriodKinds.Selected;
        var (prevFrom, prevTo, basis) = ComparePeriod(from, to, kind);
        var previous = await repository.GetMeansAsync(userId, prevFrom, prevTo, tz, ct);
        var input = AiReportRules.BuildInput(current, previous, kind, AiReportRules.FormatPeriod(from, to), basis, _options.MinMeasurements);
        return await SummarizeAsync(userId, from, to, input, AiReportRules.Hash(from, to, input), ct);
    }

    /// <summary>이번 달 전체로 볼지: 앱이 그렇게 골랐고, 1일부터 같은 달 안이어야 한다</summary>
    internal static bool IsWholeMonth(DateOnly from, DateOnly to, bool wholeMonth) =>
        wholeMonth && from.Day == 1 && from.Year == to.Year && from.Month == to.Month;

    /// <summary>비교 기간과 그 이름(이번 달 전체 → 지난달 1일~말일, 그 밖 → 바로 앞 같은 길이)</summary>
    internal static (DateOnly From, DateOnly To, string Basis) ComparePeriod(DateOnly from, DateOnly to, string kind)
    {
        if (kind == PeriodKinds.WholeMonth) return (from.AddMonths(-1), from.AddDays(-1), CompareBases.LastMonth);
        int days = to.DayNumber - from.DayNumber + 1;
        return (from.AddDays(-days), from.AddDays(-1), CompareBases.PreviousSame);
    }

    /// <summary>입력이 정해진 뒤의 공통 흐름: 고정 문장 → 저장된 해설 → 한도 → Claude → 저장</summary>
    async Task<AiSummaryResponse> SummarizeAsync(Guid userId, DateOnly from, DateOnly to, AiReportInput input, string hash, CancellationToken ct)
    {
        if (input.Count < _options.MinMeasurements) return Fixed(AiReportRules.NotEnoughText, input);
        if (AiReportRules.HasOutOfRange(input)) return Fixed(AiReportRules.OutOfRangeText, input);

        if (await repository.FindAsync(userId, hash, _options.PromptVersion, ct) is { } saved)
        {
            return new AiSummaryResponse(saved.Summary, saved.Source, true, ToUtc(saved.CreatedAt), input.Count);
        }

        if (!model.IsConfigured)
        {
            logger.LogWarning("Anthropic:ApiKey가 비어 있어 AI 해설을 만들 수 없습니다.");
            throw ApiException.ServiceUnavailable("AI_SUMMARY_UNAVAILABLE", "지금은 AI 해설을 만들 수 없습니다. 잠시 후 다시 시도해 주세요.");
        }

        var (userToday, totalToday) = await repository.CountTodayAsync(userId, ct);
        // 관리자 목록(Admin:UserIds)의 계정은 시험을 위해 1인 하루 한도를 받지 않는다(2026-11-20 사용자 요청). 전체 하루 한도는 그대로
        if (ExceedsUserLimit(userToday, _options.DailyLimitPerUser, adminOptions.Value.GetUserIdSet().Contains(userId)))
        {
            throw ApiException.TooManyRequests("AI_SUMMARY_LIMIT", $"AI 해설은 하루 {_options.DailyLimitPerUser}번까지 새로 만들 수 있어요. 내일 다시 시도해 주세요.");
        }
        if (totalToday >= _options.DailyLimitTotal)
        {
            logger.LogWarning("AI 해설 전체 하루 한도({Limit}회)에 도달했습니다.", _options.DailyLimitTotal);
            throw ApiException.TooManyRequests("AI_SUMMARY_LIMIT", "오늘은 AI 해설을 더 만들 수 없어요. 내일 다시 시도해 주세요.");
        }

        var result = await GenerateAsync(model, input, logger, ct);
        if (!result.Store)
        {
            return new AiSummaryResponse(result.Text, result.Source, false, DateTimeOffset.UtcNow, input.Count);
        }
        var row = await repository.InsertAsync(userId, from, to, hash, AiReportRules.ToJson(input),
            result.Text, result.Source, model.ModelName, _options.PromptVersion, ct);
        return new AiSummaryResponse(row.Summary, row.Source, false, ToUtc(row.CreatedAt), input.Count);
    }

    /// <summary>1인 하루 한도를 넘었는지. 관리자(시험용)는 넘지 않은 것으로 본다</summary>
    internal static bool ExceedsUserLimit(int userToday, int limit, bool isAdmin) => !isAdmin && userToday >= limit;

    /// <summary>시간대·기간 검사(기본 최대 92일). 날짜별 평균 API와 같은 오류 코드를 쓴다</summary>
    internal static string ValidatePeriod(DateOnly from, DateOnly to, string? timeZone, int maxDays = MaxDays)
    {
        var tz = string.IsNullOrWhiteSpace(timeZone) ? MeasurementService.DefaultTimeZone : timeZone.Trim();
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(tz, out _))
        {
            throw ApiException.BadRequest("INVALID_TIME_ZONE", "timeZone은 Asia/Seoul 같은 IANA 시간대 이름이어야 합니다.");
        }
        if (from > to)
        {
            throw ApiException.BadRequest("INVALID_PERIOD", "from은 to보다 늦을 수 없습니다.");
        }
        if (to.DayNumber - from.DayNumber + 1 > maxDays)
        {
            throw ApiException.BadRequest("INVALID_PERIOD", $"AI 해설 기간은 최대 {maxDays}일입니다.");
        }
        return tz;
    }

    /// <summary>
    /// Claude 호출 + 출력 검사(최대 2번). 검사 이유 코드만 로그에 남기고 답변 내용은 남기지 않는다.
    ///   - 통과 → AI(저장)
    ///   - 두 번 모두 검사에 걸림(거절 포함) → 기본 문구 FALLBACK(저장: 같은 기록으로 또 비용을 쓰지 않게)
    ///   - 호출 자체가 실패(한도·네트워크·시간 초과) → 기본 문구 FALLBACK(저장 안 함: 다음에 다시 시도)
    /// </summary>
    internal static async Task<AiGenerateResult> GenerateAsync(IAiSummaryModel model, AiReportInput input, ILogger logger, CancellationToken ct)
    {
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            AiModelReply reply;
            try
            {
                reply = await model.GenerateAsync(AiReportRules.SystemPrompt, AiReportRules.UserMessage(input), ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Claude 호출 실패({Attempt}번째): {Error}", attempt, ex.GetType().Name);
                return new AiGenerateResult(AiReportRules.FallbackText(input), "FALLBACK", Store: false);
            }

            var reason = reply.StopReason == "refusal" ? "REFUSAL" : AiReportRules.Validate(reply.Text, input);
            if (reason is null) return new AiGenerateResult(reply.Text.Trim(), "AI", Store: true);
            logger.LogWarning("AI 해설 검사에 걸림({Attempt}번째): {Reason}, stop_reason={StopReason}", attempt, reason, reply.StopReason);
        }
        return new AiGenerateResult(AiReportRules.FallbackText(input), "FALLBACK", Store: true);
    }

    private static AiSummaryResponse Fixed(string text, AiReportInput input) =>
        new(text, "FIXED", false, DateTimeOffset.UtcNow, input.Count);

    private static DateTimeOffset ToUtc(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}

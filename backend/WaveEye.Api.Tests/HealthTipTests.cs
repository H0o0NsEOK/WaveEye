using WaveEye.Api.Services;

namespace WaveEye.Api.Tests;

/// <summary>
/// 오늘의 건강 상식: 실제 Data/health_tips.json의 내용 검사 + 날짜별로 고르는 규칙.
/// 상식을 고치다 길이·출처·금지 표현 규칙을 어기면 이 테스트가 실패한다(서버도 같은 검사로 시작을 멈춘다).
/// </summary>
public class HealthTipTests
{
    private static readonly IReadOnlyList<HealthTip> Tips =
        HealthTipService.Load(Path.Combine(AppContext.BaseDirectory, "Data", HealthTipService.FileName));

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static HealthTipService At(string utc) => new(Tips, new FixedTime(DateTimeOffset.Parse(utc)));

    [Fact]
    public void Real_file_passes_all_checks()
    {
        Assert.Empty(HealthTipService.Validate(Tips));
    }

    [Fact]
    public void Real_file_has_two_months_of_tips_with_both_answers()
    {
        Assert.True(Tips.Count >= 60, $"상식 {Tips.Count}개");
        int o = Tips.Count(t => t.Quiz!.Answer == "O");
        // 한쪽 정답만 많으면 퀴즈가 뻔해진다 → O·X 모두 30% 이상
        Assert.InRange(o, Tips.Count * 3 / 10, Tips.Count * 7 / 10);
    }

    [Fact]
    public void Same_topic_does_not_come_two_days_in_a_row()
    {
        for (int i = 1; i < Tips.Count; i++)
            Assert.True(Tips[i].Topic != Tips[i - 1].Topic, $"{Tips[i - 1].Id} → {Tips[i].Id}");
    }

    [Fact]
    public void Day_changes_at_korean_midnight()
    {
        // 한국 2026-11-20 23:59 (UTC 14:59)과 한국 11-21 00:00 (UTC 15:00)
        var before = At("2026-11-20T14:59:00Z").GetToday();
        var after = At("2026-11-20T15:00:00Z").GetToday();
        Assert.Equal("2026-11-20", before.Date);
        Assert.Equal("2026-11-21", after.Date);
        Assert.NotEqual(before.Id, after.Id);
    }

    [Fact]
    public void Same_day_gives_same_tip_to_everyone()
    {
        Assert.Equal(At("2026-11-20T00:10:00Z").GetToday(), At("2026-11-20T09:00:00Z").GetToday(), new SameTip());
    }

    [Fact]
    public void Tips_rotate_through_whole_list_without_repeating()
    {
        var start = new DateOnly(2026, 11, 20);
        var picked = Enumerable.Range(0, Tips.Count).Select(i => HealthTipService.PickIndex(start.AddDays(i), Tips.Count)).ToList();
        Assert.Equal(Tips.Count, picked.Distinct().Count());
        Assert.Equal(picked[0], HealthTipService.PickIndex(start.AddDays(Tips.Count), Tips.Count));   // 다 돌면 처음부터
    }

    [Fact]
    public void Validate_catches_bad_tips()
    {
        var bad = new List<HealthTip>
        {
            new() { Id = "a", Topic = "심박", Tip = "이 앱으로 진단할 수 있어요.", Source = "x",
                Quiz = new() { Question = "질문.", Answer = "예", Explanation = "설명." } },
            new() { Id = "a", Topic = "기타", Tip = new string('가', 81) + ".", Source = "",
                Quiz = new() { Question = "마침표 없음", Answer = "O", Explanation = "설명." } },
        };
        var problems = HealthTipService.Validate(bad);
        Assert.Contains(problems, p => p.Contains("진단"));
        Assert.Contains(problems, p => p.Contains("O 또는 X"));
        Assert.Contains(problems, p => p.Contains("id 중복"));
        Assert.Contains(problems, p => p.Contains("주제"));
        Assert.Contains(problems, p => p.Contains("80자"));
        Assert.Contains(problems, p => p.Contains("출처"));
        Assert.Contains(problems, p => p.Contains("마침표"));
        Assert.Throws<InvalidOperationException>(() => new HealthTipService(bad, TimeProvider.System));
    }

    private sealed class SameTip : IEqualityComparer<Models.Dtos.TodayTipResponse>
    {
        public bool Equals(Models.Dtos.TodayTipResponse? x, Models.Dtos.TodayTipResponse? y) => x?.Id == y?.Id && x?.Date == y?.Date;
        public int GetHashCode(Models.Dtos.TodayTipResponse obj) => obj.Id.GetHashCode();
    }
}

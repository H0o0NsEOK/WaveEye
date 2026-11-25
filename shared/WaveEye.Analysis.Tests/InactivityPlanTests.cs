namespace WaveEye.Analysis.Tests;

/// <summary>잊지 않게 알림(미접속 알림, 2026-11-25): 마지막 사용일 +3일·+7일 저녁 8시에 한 번씩.</summary>
public class InactivityPlanTests
{
    private static readonly DateTime LastUsed = new(2026, 11, 25, 14, 30, 0);   // 수요일 오후 2:30에 마지막으로 씀

    [Fact]
    public void 첫_알림은_3일째_저녁_8시()
    {
        Assert.Equal(new DateTime(2026, 11, 28, 20, 0, 0), InactivityPlan.NextTrigger(LastUsed, LastUsed));
    }

    [Fact]
    public void 첫_알림이_지나면_7일째_저녁_8시_그다음은_없음()
    {
        Assert.Equal(new DateTime(2026, 12, 2, 20, 0, 0), InactivityPlan.NextTrigger(LastUsed, new DateTime(2026, 11, 28, 20, 0, 0)));
        Assert.Null(InactivityPlan.NextTrigger(LastUsed, new DateTime(2026, 12, 2, 20, 0, 0)));
    }

    [Fact]
    public void 밤늦게_마지막으로_써도_시각은_저녁_8시로_고정()
    {
        var late = new DateTime(2026, 11, 25, 23, 50, 0);
        Assert.Equal(new DateTime(2026, 11, 28, 20, 0, 0), InactivityPlan.NextTrigger(late, late));
    }

    [Theory]
    [InlineData("2026-11-28 20:00", 1)]
    [InlineData("2026-11-28 19:45", 1)]   // 조금 일찍 울려도 같은 회차
    [InlineData("2026-11-28 21:10", 1)]   // 조금 늦게 울려도 같은 회차
    [InlineData("2026-12-02 20:00", 2)]
    [InlineData("2026-11-27 20:00", 0)]   // 3일이 안 됨
    [InlineData("2026-12-05 20:00", 0)]   // 마지막 회차가 한참 지남(휴대폰이 꺼져 있었음) → 보내지 않음
    public void 울린_때로_몇_번째_알림인지_정한다(string now, int expected)
    {
        Assert.Equal(expected, InactivityPlan.StageAt(LastUsed, DateTime.Parse(now)));
    }

    [Fact]
    public void 문구는_측정만_권하고_상태를_판단하지_않는다()
    {
        string[] banned = ["위험", "이상", "정상", "비정상", "스트레스", "질환", "진단", "걱정"];
        foreach (var stage in new[] { 1, 2 })
        {
            var (title, text) = InactivityPlan.Message(stage);
            foreach (var word in banned)
            {
                Assert.DoesNotContain(word, title);
                Assert.DoesNotContain(word, text);
            }
            Assert.Contains("30초", text);
        }
        Assert.NotEqual(InactivityPlan.Message(1).Title, InactivityPlan.Message(2).Title);
    }
}

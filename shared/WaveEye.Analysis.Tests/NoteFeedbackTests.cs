namespace WaveEye.Analysis.Tests;

/// <summary>결과 화면 "바로 피드백"(NoteFeedback, 2026-11-24): 같은 태그·컨디션을 고른 예전 측정의 평균 한 줄.</summary>
public class NoteFeedbackTests
{
    private static readonly DateTime Now = new(2026, 11, 24, 21, 0, 0);

    private static NoteHistoryItem H(int daysAgo, double? hr, double? rr, string[]? tags = null, int? condition = null) =>
        new(Now.AddDays(-daysAgo), hr, rr, tags ?? [], condition);

    private static readonly List<NoteHistoryItem> History =
    [
        H(1, 80, 16, ["CAFFEINE"]),
        H(3, 84, 17, ["CAFFEINE", "TENSE"], 2),
        H(5, 82, 15, ["CAFFEINE"], 4),
        H(6, 72, 14, ["RESTED"], 5),
        H(8, 74, 14, [], 4),
        H(40, 120, 25, ["CAFFEINE"]),     // 30일보다 오래됨
    ];

    [Fact]
    public void 같은_태그_기록이_3번이면_평균을_보여_준다()
    {
        var line = Assert.Single(NoteFeedback.Evaluate(Now, ["CAFFEINE"], null, History, usualHr: 76));
        Assert.True(line.Ready);
        Assert.Equal((3, 82, 16, 76), (line.Count, line.HrAvg, line.RrAvg, line.UsualHr));
        Assert.Equal("커피 기록(최근 30일 3번): 평균 심박 82 (평소 76) · 호흡 16", line.Text);
    }

    [Fact]
    public void 기록이_3번_미만이면_쌓이면_비교한다고_안내()
    {
        var line = Assert.Single(NoteFeedback.Evaluate(Now, ["TENSE"], null, History));
        Assert.False(line.Ready);
        Assert.Null(line.HrAvg);
        Assert.Equal("긴장 기록이 3번 쌓이면 비교해 드려요 (지금 1번)", line.Text);
    }

    [Fact]
    public void 평소_값이_없으면_평균만()
    {
        var line = NoteFeedback.Evaluate(Now, ["CAFFEINE"], null, History)[0];
        Assert.Equal("커피 기록(최근 30일 3번): 평균 심박 82 · 호흡 16", line.Text);
    }

    [Fact]
    public void 여러_태그는_화면_순서대로_한_줄씩()
    {
        var lines = NoteFeedback.Evaluate(Now, ["RESTED", "CAFFEINE", "COFFEE"], null, History);
        Assert.Equal(["CAFFEINE", "RESTED"], lines.Select(l => l.Key));   // 모르는 코드는 빠짐
    }

    [Fact]
    public void 컨디션은_세_묶음으로_본다()
    {
        // 좋음 묶음(4~5): 5일 전 4, 6일 전 5, 8일 전 4 → 3번
        var line = Assert.Single(NoteFeedback.Evaluate(Now, null, 5, History));
        Assert.Equal(("CONDITION_HIGH", 3, 76), (line.Key, line.Count, line.HrAvg));
        Assert.StartsWith("컨디션 좋음(4~5) 기록(최근 30일 3번)", line.Text);
        Assert.Equal("CONDITION_LOW", NoteFeedback.Bucket(1).Key);
        Assert.Equal("CONDITION_MID", NoteFeedback.Bucket(3).Key);
    }

    [Fact]
    public void 이번_측정과_그_뒤_기록은_세지_않는다()
    {
        var history = new List<NoteHistoryItem>(History) { new(Now, 200, 30, ["CAFFEINE"], null), new(Now.AddHours(1), 200, 30, ["CAFFEINE"], null) };
        Assert.Equal(82, NoteFeedback.Evaluate(Now, ["CAFFEINE"], null, history)[0].HrAvg);
    }

    [Fact]
    public void 심박과_호흡은_따로_3번을_센다()
    {
        var history = new List<NoteHistoryItem> { H(1, 80, null, ["EXERCISE"]), H(2, 90, null, ["EXERCISE"]), H(3, 100, 20, ["EXERCISE"]) };
        var line = NoteFeedback.Evaluate(Now, ["EXERCISE"], null, history)[0];
        Assert.Equal((90, (int?)null), (line.HrAvg, line.RrAvg));
        Assert.Equal("운동 후 기록(최근 30일 3번): 평균 심박 90", line.Text);
    }

    [Fact]
    public void 고른_것이_없으면_아무것도_보여_주지_않는다()
    {
        Assert.Empty(NoteFeedback.Evaluate(Now, null, null, History));
        Assert.Empty(NoteFeedback.Evaluate(Now, [], null, History));
    }

    [Fact]
    public void 원인이나_상태를_판단하는_말을_쓰지_않는다()
    {
        string[] banned = ["때문", "탓", "원인", "정상", "비정상", "위험", "스트레스", "진단"];
        var all = MeasurementNote.Tags.Select(t => t.Code).ToArray();
        var texts = NoteFeedback.Evaluate(Now, all, 1, History, 76).Concat(NoteFeedback.Evaluate(Now, all, 5, History)).Select(l => l.Text);
        foreach (var t in texts)
            foreach (var w in banned)
                Assert.DoesNotContain(w, t);
    }
}

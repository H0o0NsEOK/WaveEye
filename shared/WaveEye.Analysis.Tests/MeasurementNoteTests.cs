namespace WaveEye.Analysis.Tests;

/// <summary>측정 메모 코드·이름(MeasurementNote, 2026-11-24). 서버 코드와 같은지는 백엔드 테스트가 이 라이브러리 파일과 비교한다.</summary>
public class MeasurementNoteTests
{
    [Fact]
    public void 태그는_6개이고_화면_이름이_있다()
    {
        Assert.Equal(["EXERCISE", "CAFFEINE", "SLEEP_LACK", "TENSE", "AFTER_MEAL", "RESTED"], MeasurementNote.Tags.Select(t => t.Code));
        Assert.Equal(["운동 후", "커피", "잠 부족", "긴장", "식사 후", "편히 쉰 뒤"], MeasurementNote.Tags.Select(t => t.Label));
    }

    [Fact]
    public void 보낼_때는_모르는_코드를_빼고_겹친_것은_하나로_화면_순서로()
    {
        Assert.Equal(["CAFFEINE", "TENSE"], MeasurementNote.Normalize(["TENSE", "COFFEE", "CAFFEINE", "TENSE"]));
        Assert.Empty(MeasurementNote.Normalize(null));
    }

    [Theory]
    [InlineData(1, "아주 나쁨")]
    [InlineData(3, "보통")]
    [InlineData(5, "아주 좋음")]
    public void 컨디션_이름(int condition, string label)
    {
        Assert.Equal(label, MeasurementNote.ConditionLabel(condition));
    }

    [Fact]
    public void 범위_밖_컨디션은_이름이_없다()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => MeasurementNote.ConditionLabel(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => MeasurementNote.ConditionLabel(6));
    }

    [Fact]
    public void 모르는_태그_코드는_코드_그대로_보여_준다()
    {
        Assert.Equal("커피", MeasurementNote.TagLabel("CAFFEINE"));
        Assert.Equal("NEW_TAG", MeasurementNote.TagLabel("NEW_TAG"));
    }
}

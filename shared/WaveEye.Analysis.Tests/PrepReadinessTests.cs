namespace WaveEye.Analysis.Tests;

/// <summary>측정 준비: 실제로 준비가 됐을 때만 측정 시작(PrepReadiness, 2026-11-24).</summary>
public class PrepReadinessTests
{
    private static readonly FaceObservation Good = new(true, 0.2, 0.7);

    private static PrepState Run(double? luma, params FaceObservation[] faces)
    {
        var p = new PrepReadiness();
        foreach (var f in faces) p.Add(f);
        return p.Evaluate(luma, faceCheckAvailable: true);
    }

    [Theory]
    [InlineData(null, PrepState.Checking)]
    [InlineData(40.0, PrepState.Dark)]
    [InlineData(250.0, PrepState.Bright)]
    public void 조도가_맞지_않으면_얼굴이_있어도_준비_전(double? luma, PrepState expected)
    {
        Assert.Equal(expected, Run(luma, Good, Good));
    }

    [Fact]
    public void 얼굴이_2번_연속_원에_맞으면_준비_완료()
    {
        Assert.Equal(PrepState.Ready, Run(120, Good, Good));
        Assert.Equal(PrepState.Checking, Run(120, Good));                      // 한 번은 부족
        Assert.Equal(PrepState.Checking, Run(120, FaceObservation.None, Good)); // 방금 맞춘 참
    }

    [Theory]
    [InlineData(false, 0, 0, PrepState.NoFace)]
    [InlineData(true, 0.7, 0.7, PrepState.OffCenter)]
    [InlineData(true, 0.1, 0.2, PrepState.TooFar)]
    [InlineData(true, 0.1, 1.5, PrepState.TooClose)]
    public void 얼굴이_없거나_원에_맞지_않으면_이유를_알려_준다(bool found, double offset, double eye, PrepState expected)
    {
        var f = new FaceObservation(found, offset, eye);
        Assert.Equal(expected, Run(120, f, f));
    }

    [Fact]
    public void 준비_완료_뒤_한_번_놓친_것으로는_해제하지_않는다()
    {
        var p = new PrepReadiness();
        p.Add(Good); p.Add(Good);
        Assert.Equal(PrepState.Ready, p.Evaluate(120, true));
        p.Add(FaceObservation.None);
        Assert.Equal(PrepState.Ready, p.Evaluate(120, true));    // 한 번 놓침 → 그대로
        p.Add(FaceObservation.None);
        Assert.Equal(PrepState.NoFace, p.Evaluate(120, true));   // 두 번 연속 → 해제
    }

    [Fact]
    public void 준비_완료_뒤라도_조도가_나빠지면_바로_해제()
    {
        var p = new PrepReadiness();
        p.Add(Good); p.Add(Good);
        Assert.Equal(PrepState.Ready, p.Evaluate(120, true));
        Assert.Equal(PrepState.Dark, p.Evaluate(30, true));
        Assert.Equal(PrepState.Ready, p.Evaluate(120, true));   // 조명을 고치고 얼굴이 그대로면 다시 준비 완료
    }

    [Fact]
    public void 얼굴_찾기를_못_쓰는_휴대폰은_조도만_본다()
    {
        var p = new PrepReadiness();
        Assert.Equal(PrepState.Ready, p.Evaluate(120, faceCheckAvailable: false));
        Assert.Equal(PrepState.Dark, p.Evaluate(30, faceCheckAvailable: false));
    }

    [Fact]
    public void 다시_들어오면_처음부터()
    {
        var p = new PrepReadiness();
        p.Add(Good); p.Add(Good);
        Assert.Equal(PrepState.Ready, p.Evaluate(120, true));
        p.Reset();
        Assert.Equal(PrepState.Checking, p.Evaluate(120, true));
    }

    [Fact]
    public void 상태마다_안내_문구가_있다()
    {
        foreach (var s in Enum.GetValues<PrepState>())
        {
            var (title, body) = PrepReadiness.Message(s);
            Assert.False(string.IsNullOrWhiteSpace(title));
            Assert.False(string.IsNullOrWhiteSpace(body));
        }
    }
}

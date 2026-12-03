namespace WaveEye.Analysis.Tests;

/// <summary>
/// 운동 직후 모드(재홍 PR #118, stream.py hr_post_exercise). 입력·기대값은 ai/engine/test_hr_post_exercise.py와 같다:
/// 30fps 25초, 60bpm(센 방해) + 120bpm(진폭 0.6배 → 세기 0.36배)이 섞인 얼굴 신호, 평균 밝기 = level.
/// 꺼짐(기본) → 센 쪽 60, 켬 → 120, 껐다 켜기 → 꺼짐, 중간(12초)에 켜면 그 뒤 계산부터 120, 밝아도(밝기 조건부 켜짐) 모드가 우선.
/// 다른 점: 앱 POS는 R=G=B 회색 입력에서 0÷0이 되므로 <see cref="HrPickBrightTests"/>처럼 맥박을 초록에 크게 실은 피부색 신호를 쓴다.
/// </summary>
public class HrPostExerciseTests
{
    private const double Fps = 30;

    private static double? Run(bool on = false, StreamOptions? options = null, double level = 80, double? toggleAt = null, double secs = 25)
    {
        int n = (int)(secs * Fps);
        var t = new long[n]; var rgb = new Rgb[n]; var present = new bool[n]; var motion = new double[n - 1];
        for (int i = 0; i < n; i++)
        {
            double s = i / Fps;
            double k = 0.03 * (Math.Sin(2 * Math.PI * (60 / 60.0) * s) + 0.6 * Math.Sin(2 * Math.PI * (120 / 60.0) * s));
            t[i] = (long)Math.Round(i * 1e9 / Fps);
            rgb[i] = new Rgb((float)(1.2 * level * (1 + 0.3 * k)), (float)(level * (1 + k)), (float)(0.8 * level * (1 + 0.2 * k)));
            present[i] = true;
        }
        var monitor = new StreamRateMonitor(options);
        if (on) monitor.SetPostExercise();
        double? last = null;
        for (int sec = 1; sec <= (int)secs - 1; sec++)
        {
            if (toggleAt is { } at && sec == (int)at) monitor.SetPostExercise();
            int count = (int)(sec * Fps) + 1;
            var data = new OnDeviceCaptureData(DateTime.Now, t[..count], rgb[..count], motion[..(count - 1)], present[..count], 30);
            var r = monitor.Update(data, sec);
            if (r.Hr.Bpm is { } v) last = v;
        }
        return last;
    }

    [Fact]
    public void 기본은_꺼져_있다()
    {
        Assert.Null(StreamOptions.Default.HrPostExercise);
        Assert.Null(new StreamRateMonitor().PostExercise);
    }

    [Fact]
    public void 꺼져_있으면_센_쪽을_쓴다() => Assert.InRange(Run()!.Value, 56, 64);

    [Fact]
    public void 켜면_80_미만을_빼고_고른다() => Assert.InRange(Run(on: true)!.Value, 116, 124);

    [Fact]
    public void 껐다_켜기와_설정값()
    {
        var m = new StreamRateMonitor();
        m.SetPostExercise(true);
        Assert.Equal(new PostExerciseOptions(80.0, 0.7), m.PostExercise);
        m.SetPostExercise(false);
        Assert.Null(m.PostExercise);
        m.SetPostExercise(true, floor: 90.0, frac: 0.5);
        Assert.Equal(new PostExerciseOptions(90.0, 0.5), m.PostExercise);
        Assert.InRange(Run(options: StreamOptions.Default with { HrPostExercise = null })!.Value, 56, 64);
    }

    [Fact]
    public void 설정으로_켜도_같다() =>
        Assert.InRange(Run(options: StreamOptions.Default with { HrPostExercise = new PostExerciseOptions() })!.Value, 116, 124);

    [Fact]
    public void 중간에_켜면_그_뒤_계산부터_적용된다() => Assert.InRange(Run(toggleAt: 12)!.Value, 114, 126);

    [Fact]
    public void 밝아도_운동_직후_모드가_우선이다() => Assert.InRange(Run(on: true, level: 150)!.Value, 116, 124);
}

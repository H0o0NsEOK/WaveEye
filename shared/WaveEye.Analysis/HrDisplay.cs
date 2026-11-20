namespace WaveEye.Analysis;

/// <summary>
/// 화면에 보일 실시간 심박 값 — 재홍의 ai/engine/stream.py <c>HrDisplay</c>(PR #38, 2026-11-20) C# 이식. 규칙이 같아야 한다.
///   ① (선택) 리듬 뚜렷함이 <c>ratioMin</c>보다 낮은 순간의 값은 빼고
///   ② 최근 <c>smoothN</c>개 계산값의 중앙값을 구한 뒤
///   ③ (선택) 점프 제한: 중앙값이 지금 화면 값과 <c>jumpBpm</c> 넘게 다르면 바로 바꾸지 않고,
///      같은 방향(오름/내림)으로 <c>holdSec</c>초 계속될 때만 바꾼다. 그동안은 화면 값을 그대로 둔다(Held).
/// 왜: 2026-11-19 가만히 측정에서 계산값이 15~18초에 128~134로 잠깐 튀어 흐린 숫자가 4초 보였다(최종 73.8 정상).
///     순간 튐은 무시하고, 진짜로 오르거나 내린 것은 5초 늦게 따라간다.
/// </summary>
public sealed class HrDisplay(int smoothN = 5, double? jumpBpm = 15.0, double holdSec = 5.0, double? ratioMin = null)
{
    private readonly List<double> _hist = new();
    private double? _shown;
    private int _pendDir;
    private double? _pendSince;

    /// <param name="Bpm">화면 값(아직 없으면 null)</param>
    /// <param name="Median">점프 제한 전 중앙값</param>
    /// <param name="Held">점프 제한으로 화면 값을 붙잡아 둔 상태</param>
    /// <param name="Excluded">이번 값이 뚜렷함이 낮아 빠졌는지</param>
    public readonly record struct Result(double? Bpm, double? Median, bool Held, bool Excluded);

    /// <param name="sec">지금 시각(초, 측정 시작부터)</param>
    /// <param name="bpm">이번 계산값</param>
    /// <param name="ratio">이번 리듬 뚜렷함(0~1)</param>
    public Result Update(double sec, double bpm, double? ratio)
    {
        bool excluded = ratioMin is { } rmin && ratio is { } r && r < rmin;
        if (!excluded) _hist.Add(bpm);
        if (_hist.Count == 0) return new(null, null, false, excluded);

        double med = Median(_hist.Skip(Math.Max(0, _hist.Count - smoothN)));
        bool held = false;
        if (_shown is not { } shown || jumpBpm is not { } jump || Math.Abs(med - shown) <= jump)
        {
            _shown = med; _pendDir = 0; _pendSince = null;
        }
        else
        {
            int d = med > shown ? 1 : -1;
            if (d != _pendDir) { _pendDir = d; _pendSince = sec; }
            if (sec - _pendSince!.Value >= holdSec) { _shown = med; _pendDir = 0; _pendSince = null; }
            else held = true;
        }
        return new(_shown, med, held, excluded);
    }

    // numpy.median과 같음(짝수 개면 가운데 두 값의 평균)
    private static double Median(IEnumerable<double> values)
    {
        var a = values.OrderBy(v => v).ToArray();
        int m = a.Length / 2;
        return a.Length % 2 == 1 ? a[m] : (a[m - 1] + a[m]) / 2.0;
    }
}

namespace WaveEye.Analysis;

/// <summary>프레임 하나의 얼굴 영역 평균 색. 파이썬 엔진과 같게 float(32비트)로 다룬다.</summary>
public readonly record struct Rgb(float R, float G, float B);

/// <summary>
/// POS 방식으로 맥박 신호(BVP) 만들기. rPPG-Toolbox의 POS_WANG과 같은 계산.
/// (Wang et al., "Algorithmic principles of remote PPG", IEEE TBME 2017)
///
/// 원리: 심장이 뛸 때마다 얼굴 피부의 색이 아주 조금 바뀐다(초록이 가장 크게).
///       1.6초씩 창을 옮기며 색을 평균으로 나눠 정규화하고, 두 가지 색 조합
///         S0 = G - B,  S1 = -2R + G + B
///       을 표준편차 비율로 섞으면, 움직임·조명 때문에 생긴 변화는 서로 지워지고 맥박만 남는다.
///
/// 이어서 추세 제거(λ=100) → 1차 대역 필터(0.75~3Hz) 순서로 정리한다.
/// </summary>
public static class Pos
{
    public const double WindowSec = 1.6;
    public const double DetrendLambda = 100;

    /// <summary>단계별 결과 (정답지의 hr_segK.csv 열과 같은 이름)</summary>
    public sealed record Stages(double[] Raw, double[] Detrended, double[] Bvp, int WindowFrames, double[] FilterB, double[] FilterA);

    /// <summary>맥박 신호(BVP)만 필요할 때</summary>
    public static double[] Compute(ReadOnlySpan<Rgb> rgb, double fps) => ComputeStages(rgb, fps).Bvp;

    public static Stages ComputeStages(ReadOnlySpan<Rgb> rgb, double fps)
    {
        int n = rgb.Length;
        int l = (int)Math.Ceiling(WindowSec * fps);
        var raw = new double[n];
        var s0 = new double[Math.Max(l, 0)];
        var s1 = new double[Math.Max(l, 0)];
        var h = new double[Math.Max(l, 0)];
        float lf = l;

        for (int t = 0; t < n; t++)
        {
            int m = t - l;
            if (m < 0) continue;

            // 창 [m, t)의 채널별 평균. 파이썬처럼 float로 앞에서부터 더하고 float로 나눈다
            float sr = 0f, sg = 0f, sb = 0f;
            for (int i = m; i < t; i++)
            {
                sr += rgb[i].R;
                sg += rgb[i].G;
                sb += rgb[i].B;
            }
            float mr = sr / lf, mg = sg / lf, mb = sb / lf;

            for (int j = 0; j < l; j++)
            {
                // 정규화(float) → 두 가지 색 조합(double)
                double cr = rgb[m + j].R / mr;
                double cg = rgb[m + j].G / mg;
                double cb = rgb[m + j].B / mb;
                s0[j] = cg - cb;
                s1[j] = (-2.0 * cr + cg) + cb;
            }

            double alpha = NumPyMath.Std(s0) / NumPyMath.Std(s1);
            for (int j = 0; j < l; j++) h[j] = s0[j] + alpha * s1[j];
            double meanH = NumPyMath.Mean(h);
            for (int j = 0; j < l; j++) raw[m + j] += h[j] - meanH;
        }

        var detrended = Detrend.SmoothnessPriors(raw, DetrendLambda);
        var (b, a) = Butterworth.Bandpass(1, 0.75 / fps * 2, 3.0 / fps * 2);
        var bvp = Filters.FiltFilt(b, a, detrended);
        return new Stages(raw, detrended, bvp, l, b, a);
    }
}

namespace WaveEye.Analysis;

/// <summary>
/// 추세 제거(smoothness priors detrending, λ=100). rPPG-Toolbox utils.detrend와 같은 식.
/// 조명이 천천히 바뀌거나 얼굴이 조금씩 움직여서 생기는 "느린 흐름"을 빼고, 빠르게 오르내리는 박동만 남긴다.
///
/// 식: 결과 = (I - (I + λ²·DᵀD)⁻¹) · x   (D = 2차 차분 행렬, 각 행이 [1, -2, 1])
///
/// 파이썬은 (n×n) 역행렬을 직접 구한다. 30초·60fps 구간이면 1200×1200이라 휴대폰에서는 느리다.
/// 여기서는 같은 식을 "(I + λ²·DᵀD)·y = x를 풀고 결과 = x - y"로 바꿔 계산한다.
/// 이 행렬은 대각선 주변 5줄만 0이 아니라서(띠 행렬) 숄레스키 분해로 n에 비례하는 시간에 풀린다.
/// 수학적으로 같은 값이며, 차이는 반올림 오차 수준이다(정답지 테스트로 확인).
/// </summary>
public static class Detrend
{
    public static double[] SmoothnessPriors(ReadOnlySpan<double> x, double lambda)
    {
        int n = x.Length;
        var result = new double[n];
        if (n < 3) return result;                    // D의 행이 없으면 A = I → 결과 0 (파이썬과 같음)

        double l2 = lambda * lambda;
        // A = I + λ²·DᵀD 의 띠: d0 = 대각선, d1 = 한 칸 옆, d2 = 두 칸 옆
        var d0 = new double[n];
        var d1 = new double[n - 1];
        var d2 = new double[n - 2];
        for (int i = 0; i < n; i++) d0[i] = 1.0;
        ReadOnlySpan<double> c = [1.0, -2.0, 1.0];
        for (int r = 0; r < n - 2; r++)
        {
            for (int p = 0; p < 3; p++)
            {
                d0[r + p] += l2 * c[p] * c[p];
                if (p + 1 < 3) d1[r + p] += l2 * c[p] * c[p + 1];
                if (p + 2 < 3) d2[r + p] += l2 * c[p] * c[p + 2];
            }
        }

        // 숄레스키 분해 A = L·Lᵀ (L은 대각선과 아래 두 줄만 있음)
        var g0 = new double[n];   // L[i][i]
        var g1 = new double[n];   // L[i][i-1]
        var g2 = new double[n];   // L[i][i-2]
        for (int i = 0; i < n; i++)
        {
            g2[i] = i >= 2 ? d2[i - 2] / g0[i - 2] : 0.0;
            g1[i] = i >= 1 ? (d1[i - 1] - g2[i] * g1[i - 1]) / g0[i - 1] : 0.0;
            g0[i] = Math.Sqrt(d0[i] - g1[i] * g1[i] - g2[i] * g2[i]);
        }

        // L·z = x (앞에서부터), Lᵀ·y = z (뒤에서부터)
        var z = new double[n];
        for (int i = 0; i < n; i++)
        {
            double s = x[i];
            if (i >= 1) s -= g1[i] * z[i - 1];
            if (i >= 2) s -= g2[i] * z[i - 2];
            z[i] = s / g0[i];
        }
        var y = new double[n];
        for (int i = n - 1; i >= 0; i--)
        {
            double s = z[i];
            if (i + 1 < n) s -= g1[i + 1] * y[i + 1];
            if (i + 2 < n) s -= g2[i + 2] * y[i + 2];
            y[i] = s / g0[i];
        }

        for (int i = 0; i < n; i++) result[i] = x[i] - y[i];
        return result;
    }
}

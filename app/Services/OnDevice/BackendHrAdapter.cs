using WaveEye.Analysis;

namespace WaveEye.Services.OnDevice;

/// <summary>
/// [5번] 백엔드 C# 분석 라이브러리(shared/WaveEye.Analysis, 서버 엔진 이식)를 시험 화면에 연결하는 어댑터.
/// 시험 화면이 모은 "원 안 평균 색"을 라이브러리 입력(Rgb)으로 바꿔 넣고, 심박수(HR) 평균을 돌려준다.
/// 얼굴 검출 결과는 아직 없으므로 넣지 않는다(라이브러리는 모든 구간을 얼굴이 있는 것으로 본다).
/// </summary>
public sealed class BackendHrAdapter : IHeartRateEstimator
{
    public string Name => "WaveEye.Analysis (엔진 이식)";

    public double? EstimateBpm(IReadOnlyList<RgbSample> samples, double fps)
    {
        var rgb = samples.Select(s => new Rgb((float)s.R, (float)s.G, (float)s.B)).ToArray();
        // 카메라 센서 시각(초, 첫 프레임 = 0)을 함께 넘기면 라이브러리가 끊김·간격 흔들림을 보정해 1/fps 간격으로 다시 채운 뒤 계산한다
        var times = samples.Select(s => (s.TimestampNs - samples[0].TimestampNs) / 1e9).ToArray();
        var result = RppgAnalyzer.Analyze(new AnalysisInput(fps, rgb.Length, rgb, TimestampsSec: times));
        // 분석 실패(너무 짧음 등)면 Summary가 비어 있을 수 있어 FirstOrDefault로 받는다 → 화면에 "계산 불가"
        return result.Summary.FirstOrDefault(x => x.SignalType == "HR")?.MeanValue;
    }
}

namespace WaveEye.Analysis;

/// <summary>
/// 심박(HR) 또는 호흡(RR) 한 가지의 판정 기준. 엔진 DEFAULT_CONFIG의 "hr"/"rr"과 같다.
/// </summary>
/// <param name="BandLowHz">대역 필터 아래쪽(Hz). 심박 0.7 = 분당 42회</param>
/// <param name="BandHighHz">대역 필터 위쪽(Hz). 심박 3.0 = 분당 180회</param>
/// <param name="RateMin">인정하는 최솟값(분당 횟수)</param>
/// <param name="RateMax">인정하는 최댓값(분당 횟수)</param>
/// <param name="PeakWidthHz">최고점 주변 몇 Hz까지를 "최고점 힘"으로 볼지</param>
/// <param name="PeakRatioMin">전체 힘 중 최고점 힘의 비율이 이보다 낮으면 "신호가 약함"</param>
public sealed record BandConfig(
    double BandLowHz, double BandHighHz,
    double RateMin, double RateMax,
    double PeakWidthHz, double PeakRatioMin);

/// <summary>
/// 분석 설정. 기본값은 실제 분석 서버와 같다:
/// 엔진 DEFAULT_CONFIG + 분석 서버 SEGMENT_CONFIG(구간 20초 · 간격 5초 · 최소 20초, ai/worker/worker.py).
/// </summary>
public sealed record AnalysisConfig(
    double WinSec, double HopSec, double MinSegSec, double FaceDetOkMin,
    BandConfig Hr, BandConfig Rr)
{
    public static AnalysisConfig Default { get; } = new(
        WinSec: 20.0, HopSec: 5.0, MinSegSec: 20.0, FaceDetOkMin: 0.5,
        Hr: new BandConfig(0.7, 3.0, 40, 180, 0.15, 0.25),
        Rr: new BandConfig(0.1, 0.5, 8, 28, 0.05, 0.25));
}

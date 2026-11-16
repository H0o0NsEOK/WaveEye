namespace WaveEye.Services.OnDevice;

/// <summary>
/// 기기 안 분석 결과. Outcome이 있으면 결과·품질 확인 화면으로, FailureCode가 있으면 "분석하지 못했어요" 안내.
/// </summary>
public sealed record OnDeviceOutcome(AnalysisOutcome? Outcome, string? FailureCode);

/// <summary>
/// 30초 동안 모은 프레임 값 → 심박수·호흡수 → 화면 모델(MeasurementRecord).
/// 서버 결과를 화면 모델로 바꾸는 ServerMapping.ToOutcome과 같은 규칙을 쓴다:
///   - 둘 중 하나라도 값이 있으면 결과 화면, 둘 다 없으면 품질 확인(판단 보류) 화면
///   - 보류 사유 코드(ROI_LOST 등)는 ServerMapping.ToHoldReason으로 화면 사유로 바꾼다
/// </summary>
public static class OnDeviceAnalysis
{
    public static async Task<OnDeviceOutcome> AnalyzeAsync(
        IReadOnlyList<RgbSample> samples, IReadOnlyList<byte[]?> chest, double fps, DateTime startedAt)
    {
        var hrEstimator = OnDeviceHeartRate.Estimator;
        var rrEstimator = OnDeviceRespiration.Estimator;

        // 계산은 수백 ms~수 초 걸리므로 화면이 멈추지 않게 다른 스레드에서 한다. 심박·호흡은 서로 독립이라 동시에 돌린다.
        var hrTask = Task.Run(() => hrEstimator?.EstimateHr(samples, fps) ?? SignalEstimate.Failed("ANALYSIS_ERROR"));
        var rrTask = Task.Run(() => rrEstimator?.EstimateRr(chest, samples, fps) ?? SignalEstimate.Failed("ANALYSIS_ERROR"));
        SignalEstimate hr, rr;
        try { hr = await hrTask; } catch (Exception ex) { Log("HR", ex); hr = SignalEstimate.Failed("ANALYSIS_ERROR"); }
        try { rr = await rrTask; } catch (Exception ex) { Log("RR", ex); rr = SignalEstimate.Failed("ANALYSIS_ERROR"); }

        // 둘 다 분석 자체가 실패(너무 짧음 등)면 품질 문제가 아니라 다시 측정해야 하는 경우
        if (hr.ErrorCode is not null && rr.ErrorCode is not null)
            return new OnDeviceOutcome(null, hr.ErrorCode);

        var record = new MeasurementRecord
        {
            SessionId = Guid.NewGuid(),
            MeasuredAt = startedAt,
            OnDevice = true,
            HrBpm = Round(hr.Mean),
            RrPerMin = Round(rr.Mean),
            HrValidCount = hr.ValidCount, HrTotalCount = hr.TotalCount,
            RrValidCount = rr.ValidCount, RrTotalCount = rr.TotalCount,
            HrValidRatio = Ratio(hr), RrValidRatio = Ratio(rr),
            HrHoldReason = hr.HoldReason, RrHoldReason = rr.HoldReason,
        };
        var outcome = record.IsValid
            ? new AnalysisOutcome { Record = record }
            : new AnalysisOutcome { HoldReason = ServerMapping.ToHoldReason(record.HrHoldReason ?? record.RrHoldReason) };
        return new OnDeviceOutcome(outcome, null);
    }

    static double? Round(double? v) => v is null ? null : Math.Round(v.Value, 1);
    static double Ratio(SignalEstimate s) => s.TotalCount > 0 ? Math.Round((double)s.ValidCount / s.TotalCount, 2) : 0;
    static void Log(string what, Exception ex) => System.Diagnostics.Debug.WriteLine($"[WaveEye] on-device {what} failed: {ex}");
}

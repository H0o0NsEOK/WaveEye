using System.Diagnostics;
using WaveEye.Analysis;

namespace WaveEye.Services.OnDevice;

/// <summary>
/// 휴대폰 분석 (메인 화면 측정, 팀 결정 2026-11-13). 영상을 올리지 않는다.
///   ① 휴대폰에서 계산: 모은 얼굴 색·가슴 움직임 → 구간 6개(심박 3 + 호흡 3) 판정 (shared/WaveEye.Analysis, 서버 engine-0.2와 같은 계산)
///   ② 서버에 측정 등록: POST /measurements { analysisMode: "DEVICE" }
///   ③ 결과 저장: POST /measurements/{id}/device-result → 서버가 평균을 계산해 바로 "분석 완료" 결과를 돌려준다
///   ④ 그 결과를 서버 분석과 같은 방법(ServerMapping.ToOutcome)으로 화면 모델로 바꾼다
///      → 결과 화면·기록·추이가 서버 분석 결과와 똑같이 동작한다.
///
/// 다시 시도해도 안전하다: 계산 결과는 capture에 보관해 다시 계산하지 않고, ②는 같은 clientRequestId라
/// 같은 측정을 돌려받고, ③은 이미 저장됐으면 저장된 결과를 그대로 돌려받는다.
/// </summary>
public sealed class DeviceAnalysisService : IAnalysisService
{
    public const string AnalysisMode = "DEVICE";

    public async Task<AnalysisOutcome> AnalyzeAsync(MeasurementCapture capture, CancellationToken ct = default)
    {
        var data = capture.OnDevice;
        if (data is null || data.FrameCount < 2)
            return new AnalysisOutcome { HoldReason = HoldReason.LowSnr };   // 카메라 프레임이 들어오지 않음 → 신호 부족 안내

        // ① 계산 (수백 ms, 화면이 멈추지 않도록 작업 스레드에서)
        if (capture.DeviceResult is null)
        {
            capture.OnStatus?.Invoke("측정 결과를 계산하고 있어요");
            var watch = Stopwatch.StartNew();
            capture.DeviceResult = await Task.Run(() => DeviceReport.Build(data), ct);
            Debug.WriteLine($"[WaveEye/ondevice] 계산 {watch.ElapsedMilliseconds}ms · 프레임 {data.FrameCount} · {Describe(capture.DeviceResult.Result)}");
        }

        var (result, report) = capture.DeviceResult;
        if (report is null)
        {
            // 너무 짧음 등: 서버에 남길 결과가 없다. 서버 분석의 실패와 같은 안내를 쓴다.
            if (ServerMapping.IsSystemFailure(result.ErrorCode))
                throw new ApiException(422, "ANALYSIS_FAILED", "측정 결과를 계산하지 못했어요. 다시 측정해 주세요.");
            return new AnalysisOutcome { HoldReason = ServerMapping.ToHoldReason(result.ErrorCode) };
        }

        // ② 측정 등록 → ③ 결과 저장
        capture.OnStatus?.Invoke("측정 결과를 저장하고 있어요");
        var m = await ApiClient.CreateMeasurementAsync(capture.ClientRequestId, AnalysisMode);
        capture.Attempted = m.MeasurementId;
        ct.ThrowIfCancellationRequested();
        var saved = await ApiClient.SaveDeviceResultAsync(m.MeasurementId, report);

        // ④ 화면 모델로
        return ServerMapping.ToOutcome(saved, capture.StartedAt);
    }

    /// <summary>개발 기록용 한 줄 요약(숫자만, 개인 정보 없음)</summary>
    static string Describe(AnalysisResult r) => r.Status != "SUCCEEDED"
        ? $"실패 {r.ErrorCode}"
        : string.Join(" · ", r.Summary.Select(s => $"{s.SignalType} {s.MeanValue?.ToString("0.0") ?? "-"} ({s.ValidCount}/{s.TotalCount})"));
}

/// <summary>
/// 측정마다 분석 방식을 고른다. 휴대폰 분석용 데이터(capture.OnDevice)가 있으면 휴대폰 분석,
/// 없으면(영상만 있으면) 기존 서버 분석. 메인 화면은 휴대폰 분석, 개발자 메뉴의 서버 측정은 영상을 녹화하므로
/// 화면 쪽에서는 어떤 서비스를 부를지 신경 쓰지 않고 AppServices.Analysis 하나만 부르면 된다.
/// </summary>
public sealed class RoutingAnalysisService(IAnalysisService device, IAnalysisService server) : IAnalysisService
{
    public Task<AnalysisOutcome> AnalyzeAsync(MeasurementCapture capture, CancellationToken ct = default) =>
        capture.OnDevice is not null ? device.AnalyzeAsync(capture, ct) : server.AnalyzeAsync(capture, ct);
}

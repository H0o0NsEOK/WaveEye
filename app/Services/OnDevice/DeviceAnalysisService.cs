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
    const string LogTag = "WaveEye/ondevice";

    /// <summary>서버가 받는 측정 길이의 최솟값(백엔드 DeviceAnalysis:MinDurationSec = 25초, 최대 305초)</summary>
    const double MinSeconds = 25;

    public async Task<AnalysisOutcome> AnalyzeAsync(MeasurementCapture capture, CancellationToken ct = default)
    {
        var data = capture.OnDevice;
        if (data is null || data.FrameCount < 2)
            return new AnalysisOutcome { HoldReason = HoldReason.LowSnr };   // 카메라 프레임이 들어오지 않음 → 신호 부족 안내

        // 카메라 프레임이 중간에 끊겨 25초도 못 모은 기록: 서버는 25초 이상만 받으므로 보내지 않고 "끊김" 안내
        // (1·3·5분 측정이 중간에 끊겨도 25초 이상 모였으면 모은 만큼 계산해 저장한다)
        double seconds = data.TimesSec()[^1];
        if (seconds < MinSeconds)
        {
            global::Android.Util.Log.Warn(LogTag, $"기록이 짧아 분석하지 않음: {seconds:0.0}초");
            return new AnalysisOutcome { HoldReason = HoldReason.FrameDrop };
        }

        // ① 계산 (수백 ms, 화면이 멈추지 않도록 작업 스레드에서)
        if (capture.DeviceResult is null)
        {
            capture.OnStatus?.Invoke("측정 결과를 계산하고 있어요");
            var watch = Stopwatch.StartNew();
            capture.DeviceResult = await Task.Run(() => DeviceReport.Build(data), ct);
            global::Android.Util.Log.Info(LogTag, $"계산 {watch.ElapsedMilliseconds}ms · 프레임 {data.FrameCount} · {Describe(capture.DeviceResult.Result)}");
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
        var m = await ApiClient.CreateMeasurementAsync(capture.ClientRequestId, AnalysisMode, capture.StartedAt);
        capture.Attempted = m.MeasurementId;
        ct.ThrowIfCancellationRequested();
        var saved = await ApiClient.SaveDeviceResultAsync(m.MeasurementId, report);

        // ④ 화면 모델로 (결과 화면의 "다시 측정하기"가 휴대폰 분석으로 돌아가도록 표시)
        var outcome = ServerMapping.ToOutcome(saved, capture.StartedAt);
        if (outcome.Record is not null) outcome.Record.OnDevice = true;
        return outcome;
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

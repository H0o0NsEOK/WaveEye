namespace WaveEye.Services;

/// <summary>
/// 촬영 영상 → HR·RR 분석. 팀 아키텍처상 실제 분석은 서버(ASP.NET Core API + Python 엔진)가 담당한다.
/// 서버 연결 시 업로드 → analysis_jobs 상태 조회 → measurement_summaries 결과 수신 구현으로 교체한다.
/// </summary>
public interface IAnalysisService
{
    Task<AnalysisOutcome> AnalyzeAsync(MeasurementCapture capture, CancellationToken ct = default);
}

/// <summary>
/// 서버 분석 연결 전, 화면 흐름(결과·저장·기록·추이)을 끝까지 동작시키기 위한 기기 내 구현.
/// ⚠ 개발자 참고: 여기서 만드는 HR·RR 값은 영상 신호를 분석한 값이 아니다(안정 시 일반 범위 내 값 생성).
///   발표·배포 전에는 반드시 서버 분석 구현으로 교체할 것. 화면에는 별도 표시를 하지 않는다.
/// 카메라 프레임이 들어오지 않은 경우에는 판단 보류(신호 부족)로 처리해 측정 품질 확인 화면을 보여 준다.
/// </summary>
public sealed class LocalAnalysisService : IAnalysisService
{
    public async Task<AnalysisOutcome> AnalyzeAsync(MeasurementCapture capture, CancellationToken ct = default)
    {
        await Task.Delay(1200, ct);   // 분석 대기 UI 확인용
        try
        {
            if (!capture.PreviewRunning)
                return new AnalysisOutcome { HoldReason = HoldReason.LowSnr };

            var rnd = new Random(capture.ClientRequestId.GetHashCode());
            var record = new MeasurementRecord
            {
                SessionId = capture.ClientRequestId,
                MeasuredAt = capture.StartedAt,
                HrBpm = Math.Round(64 + rnd.NextDouble() * 14),
                RrPerMin = Math.Round(13 + rnd.NextDouble() * 4),
                HrValidRatio = Math.Round(0.82 + rnd.NextDouble() * 0.15, 2),
                RrValidRatio = Math.Round(0.80 + rnd.NextDouble() * 0.15, 2),
                HrValidCount = 3, HrTotalCount = 3,
                RrValidCount = rnd.Next(1, 4), RrTotalCount = 3,
            };
            return new AnalysisOutcome { Record = record };
        }
        finally
        {
            // 기본 보관 정책(TEMPORARY): 분석이 끝나면 원본 영상을 기기에서 삭제한다.
            TryDelete(capture.VideoPath);
        }
    }

    static void TryDelete(string? path)
    {
        try { if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path); } catch { }
    }
}

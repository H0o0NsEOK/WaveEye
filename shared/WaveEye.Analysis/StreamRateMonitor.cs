namespace WaveEye.Analysis;

/// <summary>
/// 스트리밍 엔진 설정. 값은 재홍의 ai/engine/stream.py CFG(PR #33, 2026-11-19, 초안 v0.1)와 같다.
/// 심박·호흡 판정 기준(대역·범위·뚜렷함)은 stream.py가 analyze.DEFAULT_CONFIG를 쓰는 것처럼 <see cref="OnDeviceEngine.Config"/>를 쓴다.
/// </summary>
/// <param name="HrWinSec">심박 창(초). 10초가 차면(9.5초부터) 1초마다 계산한다</param>
/// <param name="HrSmoothCount">화면 심박 = 최근 몇 번의 계산값의 중앙값인지</param>
/// <param name="HrSpreadCount">심박 "퍼짐"(최댓값 - 최솟값)을 볼 최근 계산 횟수</param>
/// <param name="HrSpreadOk">
/// 심박 퍼짐이 이 값(회/분) 이하면 안정(진한 숫자). PR #48(2026-11-23) 5 → 10:
/// 재홍 UBFC 6명에서 흔들림 표시 32% → 18%, 틀린 창 잡는 비율 75% → 57%
/// </param>
/// <param name="HrPickFrac">
/// 심박 봉우리 고르기(PR #45, 2026-11-23): 가장 센 봉우리 대신, 가장 센 것의 이 비율 이상인 봉우리 중 가장 빠른 것을 쓴다.
/// 리듬 뚜렷함(peak ratio)은 가장 센 봉우리 기준 그대로. null = 예전 방식. 재홍 UBFC 6명 평균 오차 5.32 → 4.42, 낮게 나오는 창 17% → 13%
/// 2026-11-25 재홍 PR #73으로 기본 꺼짐(null): 조정에 쓰지 않은 4TU 13개 영상에서 오히려 나빠짐(앱 표시 기준 영상 평균 9.69 → 끄면 8.11). 켜려면 0.7
/// </param>
/// <param name="HrFuseGreen">
/// 심박 신호 융합(재홍 PR #87, 2026-11-25 stream.py hr_fuse_green): POS 신호와 얼굴 평균 초록 채널을 각각 대역 필터(3차, 앞뒤로)·표준화해 더한 신호로
/// 표시 심박을 계산한다(파형·박동 카운터는 POS 그대로). 어두운 피부에서 POS는 빨강·파랑 잡음을 키우고, 초록만 쓰면 움직임·조명에 약해서 둘을 더한다.
/// 재홍 4TU 21개 영상 평균 오차 10.52 → 5.96, 조정에 안 쓴 8개 10.85 → 7.83, UBFC 6명 3.67 → 3.74(거의 같음). 한계: 아주 어두운 조명, 큰 움직임.
/// false = 예전처럼 POS만. 30초 최종 결과와는 무관.
/// </param>
/// <param name="HrJumpBpm">심박 점프 제한(PR #38): 새 중앙값이 화면 값과 이만큼(회/분) 넘게 다르면 바로 바꾸지 않는다. null = 끔</param>
/// <param name="HrHoldSec">점프가 같은 방향으로 이 시간(초) 계속될 때만 화면 값을 바꾼다</param>
/// <param name="HrRatioMin">리듬 뚜렷함이 이보다 낮은 순간의 값은 중앙값 계산에서 뺀다. null = 끔(stream.py 기본값)</param>
/// <param name="RrUpdateSec">호흡: 13초 첫 값 → 15초 → 이후 이 간격(초)마다 다시 계산</param>
/// <param name="RrSpreadFromWinSec">호흡 창이 이 길이(초) 이상일 때만 퍼짐을 본다(그 전은 "대략")</param>
/// <param name="RrSpreadCount">호흡 퍼짐을 볼 최근 계산 횟수</param>
/// <param name="RrSpreadOk">호흡 퍼짐이 이 값(회/분) 이하면 안정</param>
/// <param name="BeatF">박동 카운터: 봉우리 사이 최소 간격 = BeatF × 박동 주기(현재 심박 기준)</param>
/// <param name="RrLivePeakWeight">
/// 실시간 호흡의 최고점 가중(PR #42, 2026-11-20). 실시간은 움직임을 누적한 "가슴 위치" 신호라 이미 낮은 주파수가 커서,
/// 최종 분석처럼 1/f 가중(peak_weight 1.0)을 또 걸면 대역 아래쪽(분당 7~10)으로 쏠린다 → 0(가중 없음).
/// 재홍 VRWi 4명 시험: 20초 오차 0.96 → 0.36. null이면 엔진 설정(Rr.PeakWeight)을 그대로 쓴다. 30초 최종 결과와는 무관.
/// </param>
/// <param name="BreathDistSec">호흡 카운터: 봉우리 사이 최소 간격(초)</param>
/// <param name="HrPickBrightFrac">
/// 밝기 조건부 봉우리 고르기(재홍 PR #101, 2026-12-02 stream.py hr_pick_bright, 기본 켜짐): 얼굴이 충분히 밝을 때(<see cref="HrPickBrightMin"/> 이상)만
/// <see cref="HrPickFrac"/>와 같은 방식(가장 센 것의 이 비율 이상인 봉우리 중 가장 빠른 것)을 쓴다. 어두우면 예전처럼 가장 센 봉우리.
/// HrPickFrac이 켜져 있으면 그쪽이 우선. null = 끔. 재홍 UBFC 42명 평균 오차 3.69 → 2.83, 4TU 21개 5.93 → 5.93(어두운 영상은 그대로),
/// 자체 휴대폰 영상 9개 25.3 → 18.9, 나빠진 영상 없음. 한계: 휴대폰의 어두운 장면은 아직 검증 못 함, 움직임·운동 직후는 여전히 크게 틀림.
/// </param>
/// <param name="HrPickBrightMin">위 기능을 쓰는 얼굴 밝기 기준(0~255, 얼굴 평균 색의 R·G·B 평균을 60초 이동평균한 값)</param>
/// <param name="HrPostExercise">
/// 운동 직후 모드(재홍 PR #118, 2026-12-03 stream.py hr_post_exercise, **기본 꺼짐 null**): 사용자가 "방금 운동했다"를 고른 경우에만 켠다
/// (<see cref="StreamRateMonitor.SetPostExercise"/>). 스펙트럼 상위 5개 봉우리 중 Floor(회/분) 미만을 빼고, 남은 것 중 가장 센 것의 Frac배 이상인
/// 봉우리 중 가장 빠른 것을 쓴다(다 빠지면 원래 값). 켜져 있으면 밝기 조건부 고르기보다 우선. 뚜렷함은 가장 센 봉우리 기준 그대로.
/// 근거: 운동 직후 영상에서 틀린 1등의 54%가 분당 50~70에 몰려 있었음. 재홍 MCD-rPPG 운동 직후 40명 평균 오차 29.2 → 10.6(±10 이내 30% → 62%),
/// 팀 운동 직후 3개 33.2 → 15.9. 위험: 가만히 있을 때 켜면 크게 나빠짐(운동 전 ±10 이내 64% → 27%) — 그래서 기본 꺼짐. 30초 최종 결과와는 무관.
/// </param>
public sealed record StreamOptions(
    double HrWinSec = 10.0, int HrSmoothCount = 5, int HrSpreadCount = 5, double HrSpreadOk = 10.0,
    double? HrJumpBpm = 15.0, double HrHoldSec = 5.0, double? HrRatioMin = null, double? HrPickFrac = null,
    double RrUpdateSec = 5.0, double RrSpreadFromWinSec = 20.0, int RrSpreadCount = 3, double RrSpreadOk = 2.0,
    double? RrLivePeakWeight = 0.0,
    double BeatF = 0.7, double BeatDistMinSec = 0.3, double BeatDistMaxSec = 1.2, double BeatProm = 0.05, double BeatLowHz = 0.7, double BeatHighHz = 3.0,
    double BreathDistSec = 1.5, double BreathProm = 0.3, double BreathLowHz = 0.1, double BreathHighHz = 0.7,
    double HrWaveSec = 6.0, double RrWaveSec = 15.0, double WaveStdSec = 10.0,
    bool HrFuseGreen = true,
    double? HrPickBrightFrac = 0.7, double HrPickBrightMin = 110.0,
    PostExerciseOptions? HrPostExercise = null)
{
    public static StreamOptions Default { get; } = new();

    /// <summary>
    /// 호흡 창(초): 첫 값 13초(팀 결정 2026-11-19) → 15 → 20 → 25 → 30. 그때까지 찍은 시간 안에서 가장 긴 창을 쓴다.
    /// 25초 창은 재홍 2026-11-25 stream.py 09088ee: 25초 시점에 20초 창을 5초 밀어 쓰는 것보다 오차가 작음(VRWi 7명 1.46 → 0.93회/분).
    /// </summary>
    public double[] RrWinsSec { get; init; } = [13.0, 15.0, 20.0, 25.0, 30.0];

    public double RrFirstSec => RrWinsSec[0];

    /// <summary>기록기에서 꺼낼 구간(초). 박동·호흡 카운터와 파형은 측정 시작부터 전부 쓰므로 측정 전체(30초)보다 길게</summary>
    public double SnapshotSec => 40;
}

/// <summary>운동 직후 모드 설정. stream.py hr_post_exercise를 켤 때 값 {"floor": 80.0, "frac": 0.7}과 같다</summary>
/// <param name="Floor">이 값(회/분) 미만인 봉우리는 뺀다</param>
/// <param name="Frac">남은 봉우리 중 가장 센 것의 이 비율 이상인 것 중 가장 빠른 것을 쓴다</param>
public sealed record PostExerciseOptions(double Floor = 80.0, double Frac = 0.7);

/// <summary>실시간 읽기 한 번의 결과(스트리밍 엔진). 퍼짐·창은 로그용</summary>
/// <param name="Beats">측정 중 센 박동 수(첫 심박 값이 나온 뒤부터)</param>
/// <param name="Breaths">측정 중 센 호흡 수(측정 시작부터)</param>
/// <param name="HrSpread">최근 5번 심박 계산값의 퍼짐(5번이 안 쌓였으면 null)</param>
/// <param name="RrSpread">최근 3번 호흡 계산값의 퍼짐(창 20초 미만이면 null)</param>
/// <param name="RrWindowSec">지금 보여 주는 호흡 값을 계산한 창 길이(초)</param>
/// <param name="HrMedian">점프 제한 전 중앙값(로그용, 화면 값과 다르면 제한 중)</param>
/// <param name="HrHeld">점프 제한으로 화면 심박을 직전 값에 붙잡아 둔 상태인지(로그용)</param>
/// <param name="HrIssue">이번 계산의 심박 문제 코드(<see cref="MeasurementIssue"/>, 없으면 null). stream.py 이벤트의 hr.issue</param>
/// <param name="RrIssue">이번 계산의 호흡 문제 코드. stream.py 이벤트의 rr.issue</param>
/// <param name="Brightness">얼굴 밝기(0~255, 60초 이동평균, 로그용). 밝기 조건부 봉우리 고르기(<see cref="StreamOptions.HrPickBrightFrac"/>) 판단에 쓴다</param>
public sealed record StreamReading(LiveValue Hr, LiveValue Rr, int Beats, int Breaths, double? HrSpread, double? RrSpread, double? RrWindowSec,
    double? HrMedian = null, bool HrHeld = false, string? HrIssue = null, string? RrIssue = null, double? Brightness = null);

/// <summary>
/// 측정 중 나온 문제 코드 요약(stream.py finish()의 issues, PR #44). Main = 마지막 상태에서 가장 심각한 문제(없으면 null),
/// Counts = 문제가 나온 횟수(1초에 한 번 세므로 대략 초 수, 로그·분석용). 마지막에 회복하면 Main은 null이고 횟수는 남는다.
/// </summary>
public sealed record StreamIssues(string? Main, string? LastHr, string? LastRr,
    IReadOnlyDictionary<string, int> HrCounts, IReadOnlyDictionary<string, int> RrCounts);

/// <summary>
/// 측정 중 실시간 심박수·호흡수 — 재홍의 스트리밍 엔진(ai/engine/stream.py, PR #33) C# 이식.
/// 화면이 1초마다 기록기의 측정 전체(<see cref="OnDeviceRecorder.SnapshotRecent"/>)를 넘겨 부른다.
///
/// 규칙(stream.py와 같음)
///   - 심박: 최근 10초 창, 9.5초부터 1초마다 계산(POS). 화면 값 = 최근 5번 계산값의 중앙값.
///           계산값은 가장 센 봉우리(PR #45의 "높은 봉우리 고르기"는 PR #73으로 기본 꺼짐, <see cref="StreamOptions.HrPickFrac"/>).
///           단, 얼굴 밝기가 110 이상이면 센 봉우리(70% 이상) 중 가장 빠른 것(PR #101, <see cref="StreamOptions.HrPickBrightFrac"/>).
///           운동 직후 모드(PR #118, 기본 꺼짐, <see cref="SetPostExercise"/>)를 켜면 상위 5개 봉우리 중 80 미만을 빼고 고른다(밝기 조건보다 우선).
///           단, 중앙값이 화면 값과 15회/분 넘게 다르면 같은 방향으로 5초 계속될 때만 바꾼다(<see cref="HrDisplay"/>, PR #38, 2026-11-20).
///           최근 5번의 퍼짐이 5회/분 이하면 "안정"(진한 숫자), 아니면 흐린 숫자("추정 중").
///   - 호흡: 13초 첫 값(창 13초) → 15초(창 15초) → 20·25초(창 20초) → 30초(창 30초). 사이에는 마지막 값을 유지.
///           가슴 세로 움직임을 누적한 "가슴 위치" 신호로 계산한다(analyze.py는 움직임 자체를 쓴다).
///           대역·범위는 엔진 설정(0.12~0.5Hz, 8~28)과 같고, 최고점 가중만 0으로 쓴다(PR #42, <see cref="StreamOptions.RrLivePeakWeight"/>).
///           창 20초 미만은 "대략"(흐린 숫자), 20초 이상에서 최근 3번의 퍼짐이 2회/분 이하면 진한 숫자.
///   - 리듬 뚜렷함·허용 범위로 숫자를 숨기지 않는다(stream.py: "VALID 판정은 쓰지 않는다"). 판정 결과는 로그(Reason)로만 남긴다.
///   - 문제 코드(PR #44): 1초마다 심박·호흡의 문제(<see cref="MeasurementIssue"/>: 계산 실패·범위 밖·리듬 약함·흔들림, 앱은 가슴 상자도)를 정하고
///     마지막 값과 횟수를 모은다(<see cref="FinalIssues"/>). 화면 숫자에는 영향 없음.
///   - 박동 수·호흡 수 카운터: 측정 시작부터의 신호에서 봉우리를 센다(앞쪽만 보는 필터라 지난 결과가 거의 바뀌지 않음).
///
/// 휴대폰에 맞춘 점(stream.py와 다른 곳)
///   - 얼굴 찾기(처음 5초 Haar 검출 후 고정)는 하지 않는다. 앱은 화면의 얼굴 원·가슴 상자를 쓰므로 0초부터 바로 계산한다.
///   - 프레임 시각이 고르지 않을 수 있어 최종 분석과 같이 일정 간격으로 다시 채운 뒤(Resampler) 계산한다.
///   - 가슴 상자를 쓸 수 있던 프레임이 절반 미만이면 호흡은 "가슴을 상자에"(ROI_LOST)로 알린다(stream.py에는 가슴 상자 판단이 없음).
///
/// 이 값은 저장하지 않는다. 30초 최종 결과(RppgAnalyzer, 20초 구간 3개)와 서버 저장은 그대로다.
/// 측정 1회마다 새로 만든다. 한 스레드에서만 부른다.
/// </summary>
public sealed class StreamRateMonitor(StreamOptions? options = null, AnalysisConfig? config = null)
{
    private readonly StreamOptions _opt = options ?? StreamOptions.Default;
    private readonly AnalysisConfig _cfg = config ?? OnDeviceEngine.Config;
    private BandConfig? _rrLive;

    /// <summary>실시간 호흡에 쓰는 기준: 엔진 설정 + 실시간 가중(<see cref="StreamOptions.RrLivePeakWeight"/>)</summary>
    internal BandConfig RrLive => _rrLive ??= _opt.RrLivePeakWeight is { } w ? _cfg.Rr with { PeakWeight = w } : _cfg.Rr;
    private readonly List<double> _hrHist = new();
    private HrDisplay? _hrDisplay;
    private readonly List<double> _rrHist = new();
    private (double Value, double Win, double Ratio, string? Reason)? _rrLast;
    private bool _rrRoiLost;
    private double? _nextRr;
    private double? _beatFromSec;
    private int _beats, _breaths;
    private string? _issueHr, _issueRr;
    private readonly Dictionary<string, int> _issueCountHr = new(), _issueCountRr = new();

    public StreamOptions Options => _opt;

    private PostExerciseOptions? _postExercise = (options ?? StreamOptions.Default).HrPostExercise;

    /// <summary>지금 운동 직후 모드가 켜져 있으면 그 설정(꺼져 있으면 null)</summary>
    public PostExerciseOptions? PostExercise => _postExercise;

    /// <summary>
    /// 운동 직후 모드를 켜고 끈다(stream.py set_post_exercise, PR #118). 사용자가 직접 골랐을 때만 켠다.
    /// 다음 심박 계산부터 적용되고, 끄면 원래 고르기(밝기 조건부 등)로 돌아간다.
    /// </summary>
    public void SetPostExercise(bool on = true, double floor = 80.0, double frac = 0.7) =>
        _postExercise = on ? new PostExerciseOptions(floor, frac) : null;

    /// <summary>
    /// 한 번 계산한다. all = 측정 시작부터의 기록(SnapshotRecent(Options.SnapshotSec)), elapsedSec = 측정 시작부터 지난 시간.
    /// 계산이 수 ms 걸리므로 화면 스레드가 아닌 곳에서 부른다.
    /// </summary>
    public StreamReading Update(OnDeviceCaptureData? all, double elapsedSec)
    {
        var waitHr = LiveValue.Collecting(_opt.HrWinSec - elapsedSec);
        var waitRr = LiveValue.Collecting(_opt.RrFirstSec - elapsedSec);
        if (all is null || all.FrameCount < 3) { NoteIssue(null, null); return new(waitHr, waitRr, _beats, _breaths, null, null, null); }
        var times = all.TimesSec();
        double span = times[^1];
        if (!(span > 0)) { NoteIssue(null, null); return new(waitHr, waitRr, _beats, _breaths, null, null, null); }
        double fps = (all.FrameCount - 1) / span;
        double brightness = FaceBrightness(times, all.Rgb);

        // ---- 심박: 10초가 차면 1초마다
        LiveValue hr;
        double? hrSpread = null, hrMedian = null;
        bool hrHeld = false;
        string? hrIssue = null, rrIssue = null;   // stream.py와 같음: 아직 모으는 중이면 문제 아님
        if (elapsedSec < _opt.HrWinSec - 0.5)
        {
            hr = waitHr;
        }
        else
        {
            var est = EstimateHr(all, times, fps, brightness);
            if (est?.Rate is not { } raw)
            {
                hr = LiveValue.Unclear(HoldReason.AnalysisError);
                hrIssue = MeasurementIssue.AnalysisError;
            }
            else
            {
                // stream.py와 같은 순서: 화면 값(HrDisplay: 뚜렷함 낮은 값 빼기 → 중앙값 → 점프 제한) → 뺀 값이 아니면 퍼짐 기록에 추가
                _hrDisplay ??= new HrDisplay(_opt.HrSmoothCount, _opt.HrJumpBpm, _opt.HrHoldSec, _opt.HrRatioMin);
                var d = _hrDisplay.Update(elapsedSec, raw, est.PeakRatio);
                if (!d.Excluded) _hrHist.Add(raw);
                if (d.Bpm is not { } shown)
                {
                    hr = LiveValue.Unclear(HoldReason.LowPeriodicity);
                    hrIssue = MeasurementIssue.LowPeriodicity;
                }
                else
                {
                    hrSpread = Spread(_hrHist, _opt.HrSpreadCount);
                    hrMedian = d.Median;
                    hrHeld = d.Held;
                    bool stable = hrSpread <= _opt.HrSpreadOk;
                    string? why = JudgeReason(est, _cfg.Hr);
                    hr = (stable ? LiveValue.Of(shown, raw) : LiveValue.PreviewOf(shown, raw)) with { Ratio = est.PeakRatio, Reason = why };
                    // 퍼짐이 아직 없으면(5번 전) 흔들림은 판단하지 않는다(stream.py stable = None)
                    hrIssue = MeasurementIssue.Of(raw, why, hrSpread is null ? null : stable, _cfg.Hr);
                }
            }
        }

        // ---- 호흡: 13초 첫 값 → 15초 → 이후 5초마다, 창은 가능한 가장 긴 것
        LiveValue rr;
        double? rrSpread = null, rrWin = null;
        if (elapsedSec < _opt.RrFirstSec - 0.5)
        {
            rr = waitRr;
        }
        else
        {
            bool first = _nextRr is null;
            // 마지막 창(30초): 측정이 30초에 끝나므로 예정 시각(첫 값 + 17초 ≈ 30.2초)을 기다리면 계산되지 않는다(2026-11-19 실기기 3회 모두 창 20초로 끝남).
            // 1초 전부터(29초대) 지금까지 찍은 전부로 한 번 계산한다. stream.py에서 30초 창 = 측정 전체이므로 같은 뜻이다
            double finalWin = _opt.RrWinsSec[^1];
            bool finalDue = !first && _rrLast is { } prev && prev.Win < finalWin && elapsedSec >= finalWin - 1.0;
            // 화면이 정확히 1초 간격으로 부르지 않으므로 0.25초 여유를 둔다
            if (first || finalDue || elapsedSec + 0.25 >= _nextRr)
            {
                double step = first ? 2.0 : _opt.RrUpdateSec;
                double next = (first ? elapsedSec : _nextRr!.Value) + step;
                _nextRr = next > elapsedSec ? next : elapsedSec + step;   // 계산을 건너뛴 적이 있어도 밀리지 않게
                double win = finalDue ? finalWin : _opt.RrWinsSec.Where(w => w <= elapsedSec + 0.5).DefaultIfEmpty(_opt.RrFirstSec).Max();
                var est = EstimateRr(all, times, fps, win, out bool roiLost);
                _rrRoiLost = roiLost;
                if (!roiLost && est?.Rate is { } value)
                {
                    _rrHist.Add(value);
                    _rrLast = (value, win, est.PeakRatio, JudgeReason(est, RrLive));
                }
            }

            if (_rrRoiLost)
            {
                rr = LiveValue.Unclear(HoldReason.RoiLost);
                rrIssue = MeasurementIssue.NoChest;
            }
            else if (_rrLast is not { } last)
            {
                rr = LiveValue.Unclear(HoldReason.AnalysisError);
                rrIssue = MeasurementIssue.AnalysisError;
            }
            else
            {
                rrWin = last.Win;
                rrSpread = last.Win >= _opt.RrSpreadFromWinSec ? Spread(_rrHist, _opt.RrSpreadCount) : null;
                bool stable = rrSpread <= _opt.RrSpreadOk;
                rr = (stable ? LiveValue.Of(last.Value, last.Value) : LiveValue.PreviewOf(last.Value, last.Value)) with { Ratio = last.Ratio, Reason = last.Reason };
                rrIssue = MeasurementIssue.Of(last.Value, last.Reason, rrSpread is null ? null : stable, RrLive);
            }
        }

        NoteIssue(hrIssue, rrIssue);
        UpdateCounters(all, times, fps);
        return new StreamReading(hr, rr, _beats, _breaths, hrSpread, rrSpread, rrWin, hrMedian, hrHeld, hrIssue, rrIssue, brightness);
    }

    /// <summary>
    /// 얼굴 밝기(stream.py PR #101): 프레임마다 얼굴 평균 색의 R·G·B 평균(stream.py는 얼굴 크롭 전체 평균 = 같은 값)을
    /// 시간 상수 60초로 이동평균한다(첫 프레임은 그 값 그대로, 이후 b += (새 값 - b) × min(1, 지난 시간/60)).
    /// 측정 시작부터의 기록을 받아 처음부터 다시 계산한다(30초면 수천 프레임이라 가볍다).
    /// </summary>
    internal static double FaceBrightness(double[] times, Rgb[] rgb)
    {
        double b = (rgb[0].R + rgb[0].G + rgb[0].B) / 3.0;
        for (int i = 1; i < rgb.Length; i++)
        {
            double v = (rgb[i].R + rgb[i].G + rgb[i].B) / 3.0;
            b += (v - b) * Math.Min(1.0, Math.Max(times[i] - times[i - 1], 0.0) / 60.0);
        }
        return b;
    }

    /// <summary>이번 계산의 문제 코드를 기록한다(마지막 값, 횟수). stream.py _note_issue</summary>
    private void NoteIssue(string? hr, string? rr)
    {
        _issueHr = hr;
        _issueRr = rr;
        if (hr is not null) _issueCountHr[hr] = _issueCountHr.GetValueOrDefault(hr) + 1;
        if (rr is not null) _issueCountRr[rr] = _issueCountRr.GetValueOrDefault(rr) + 1;
    }

    /// <summary>측정 끝에 부른다: 문제 코드 요약(stream.py finish()["issues"]). 결과 화면 안내는 최종 구간으로 정하고(<see cref="MeasurementGuide"/>), 이것은 로그·분석용</summary>
    public StreamIssues FinalIssues() => new(MeasurementIssue.Worse(_issueHr, _issueRr), _issueHr, _issueRr,
        new Dictionary<string, int>(_issueCountHr), new Dictionary<string, int>(_issueCountRr));

    /// <summary>
    /// 박동·호흡 카운터(stream.py _update_signals). 측정 시작부터의 신호로 매번 처음부터 다시 세고, 줄어들지는 않게 한다.
    /// 박동은 첫 심박 값이 나온 뒤부터, 그 심박으로 정한 최소 간격으로 센다(낮은 심박에서 두 번 세지 않게).
    /// </summary>
    private void UpdateCounters(OnDeviceCaptureData all, double[] times, double fps)
    {
        if (all.FrameCount < 30) return;
        if (_hrHist.Count > 0 && times[^1] >= 2.0)
        {
            try
            {
                var bvp = Pos.Compute(Resampler.ToUniform(times, all.Rgb, fps), fps);
                _beatFromSec ??= times[^1];
                double current = Median(Last(_hrHist, _opt.HrSmoothCount));
                double dist = Math.Clamp(_opt.BeatF * 60.0 / current, _opt.BeatDistMinSec, _opt.BeatDistMaxSec);
                var peaks = PeakIndex(bvp, fps, _opt.BeatLowHz, _opt.BeatHighHz, dist, _opt.BeatProm);
                int count = peaks.Count(k => k / fps >= _beatFromSec.Value - 1e-9);   // 일정 간격 k번째 = k/fps초
                _beats = Math.Max(_beats, count);
            }
            catch (Exception)
            {
                // 카운터는 보조 정보라 실패해도 값 표시는 계속한다
            }
        }
        try
        {
            if (ChestPosition(all, times, fps, 0) is { } pos)
                _breaths = Math.Max(_breaths, PeakIndex(pos, fps, _opt.BreathLowHz, _opt.BreathHighHz, _opt.BreathDistSec, _opt.BreathProm).Length);
        }
        catch (Exception)
        {
        }
    }

    /// <summary>심박: 최근 HrWinSec초의 얼굴 색 → 일정 간격으로 다시 채움 → POS → 주파수 분석</summary>
    private RateEstimator.Estimate? EstimateHr(OnDeviceCaptureData data, double[] times, double fps, double brightness)
    {
        // stream.py와 같음: hr_pick이 꺼져 있고 얼굴이 충분히 밝으면 hr_pick_bright의 비율을 쓴다
        double? pickFrac = _opt.HrPickFrac
            ?? (_opt.HrPickBrightFrac is { } bf && brightness >= _opt.HrPickBrightMin ? bf : null);
        int i0 = FirstIndexFrom(times, times[^1] - _opt.HrWinSec);
        int count = times.Length - i0;
        if (count < 3) return null;
        try
        {
            var rgb = Resampler.ToUniform(new ArraySegment<double>(times, i0, count), new ArraySegment<Rgb>(data.Rgb, i0, count), fps);
            var bvp = Pos.Compute(rgb, fps);
            if (_opt.HrFuseGreen) bvp = FuseGreen(bvp, rgb, fps, _cfg.Hr.BandLowHz, _cfg.Hr.BandHighHz);
            var est = RateEstimator.Run(bvp, fps, _cfg.Hr);
            // stream.py와 같음: 운동 직후 모드가 켜져 있으면 그것만 쓴다(못 고르면 가장 센 봉우리 그대로, 밝기 조건부로 넘어가지 않음)
            if (_postExercise is { } pe)
            {
                if (est.Rate is { } r0 && double.IsFinite(r0) && RateEstimator.PostExerciseRate(est, pe.Floor, pe.Frac) is { } pick)
                    est = est with { Rate = pick, PeakFreqHz = pick / 60.0 };
            }
            // 값은 센 봉우리 중 가장 빠른 것으로 바꾸고, 뚜렷함은 그대로(판정은 바꾼 값으로)
            else if (pickFrac is { } frac && est.Rate is { } r && double.IsFinite(r) && RateEstimator.HighPeakRate(est, frac) is { } high)
                est = est with { Rate = high, PeakFreqHz = high / 60.0 };
            return est;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// stream.py _fuse_green: POS 신호(bvp)와 얼굴 평균 초록 채널(평균으로 나누고 1을 뺌)을 각각 3차 대역 필터(앞뒤로 걸기)·표준화해 더한다.
    /// rgb는 POS에 넣은 것과 같은 일정 간격 값이라 길이가 같다.
    /// </summary>
    internal static double[] FuseGreen(double[] bvp, Rgb[] rgb, double fps, double lowHz, double highHz)
    {
        var g = new double[rgb.Length];
        for (int i = 0; i < g.Length; i++) g[i] = rgb[i].G;
        double gMean = Math.Max(NumPyMath.Mean(g), 1e-9);
        for (int i = 0; i < g.Length; i++) g[i] = g[i] / gMean - 1.0;
        var (b, a) = Butterworth.Bandpass(3, lowHz / (fps / 2), highHz / (fps / 2));
        var zb = ZScore(Filters.FiltFilt(b, a, bvp));
        var zg = ZScore(Filters.FiltFilt(b, a, g));
        var fused = new double[zb.Length];
        for (int i = 0; i < fused.Length; i++) fused[i] = zb[i] + zg[i];
        return fused;
    }

    private static double[] ZScore(double[] x)
    {
        double mean = NumPyMath.Mean(x), sd = Math.Max(NumPyMath.Std(x), 1e-9);
        var z = new double[x.Length];
        for (int i = 0; i < x.Length; i++) z[i] = (x[i] - mean) / sd;
        return z;
    }

    /// <summary>호흡: 최근 win초의 가슴 움직임 → 누적(가슴 위치) → 주파수 분석. 가슴을 쓸 수 있던 프레임이 절반 미만이면 roiLost</summary>
    private RateEstimator.Estimate? EstimateRr(OnDeviceCaptureData data, double[] times, double fps, double win, out bool roiLost)
    {
        roiLost = false;
        int i0 = FirstIndexFrom(times, times[^1] - win);
        int frames = times.Length - i0;
        int present = 0;
        for (int i = i0; i < times.Length; i++) if (data.ChestPresent[i]) present++;
        if (frames < 3 || (double)present / frames < _cfg.FaceDetOkMin)
        {
            roiLost = true;
            return null;
        }
        try
        {
            var pos = ChestPosition(data, times, fps, i0);
            if (pos is null) { roiLost = true; return null; }
            return RateEstimator.Run(pos, fps, RrLive);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// 프레임 i0부터의 가슴 세로 움직임을 일정 간격으로 다시 채운 뒤 차례로 더한 값(속도 → 위치, stream.py의 cumsum).
    /// 쌍 k(프레임 k → k+1)의 값은 프레임 k의 시각에 둔다(최종 분석과 같음). 쌍이 2개 미만이면 null
    /// </summary>
    internal static double[]? ChestPosition(OnDeviceCaptureData data, double[] times, double fps, int i0)
    {
        int pairs = Math.Min(times.Length - 1 - i0, data.ChestMotion.Length - i0);
        if (pairs < 2) return null;
        var t = new ArraySegment<double>(times, i0, pairs);
        var motion = Resampler.ToUniform(t, new ArraySegment<double>(data.ChestMotion, i0, pairs), fps, Resampler.GridCount(t.ToArray(), fps));
        var pos = new double[motion.Length];
        double sum = 0;
        for (int i = 0; i < motion.Length; i++) { sum += motion[i]; pos[i] = sum; }
        return pos;
    }

    /// <summary>앞에서부터만 거르는 2차 대역 필터(scipy sosfilt, 되감기 없음): 매번 처음부터 다시 걸러도 앞쪽 결과가 바뀌지 않는다</summary>
    internal static double[] CausalBand(double[] signal, double fps, double lowHz, double highHz)
    {
        var (b, a) = Butterworth.Bandpass(2, lowHz / (fps / 2), highHz / (fps / 2));
        double mean = NumPyMath.Mean(signal);
        var centered = new double[signal.Length];
        for (int i = 0; i < signal.Length; i++) centered[i] = signal[i] - mean;
        return Filters.LFilter(b, a, centered, new double[Math.Max(a.Length, b.Length) - 1]);
    }

    /// <summary>stream.py _peak_idx: 앞쪽만 거른 신호의 봉우리 위치(최소 간격 distSec초, 솟은 정도 prom × 표준편차 이상)</summary>
    internal static int[] PeakIndex(double[] signal, double fps, double lowHz, double highHz, double distSec, double prom)
    {
        if (signal.Length < 30) return [];
        var y = CausalBand(signal, fps, lowHz, highHz);
        double sd = NumPyMath.Std(y);
        if (!(sd >= 1e-9)) return [];
        return Peaks.Find(y, Math.Max(1, (int)(distSec * fps)), prom * sd);
    }

    private static string? JudgeReason(RateEstimator.Estimate est, BandConfig band)
    {
        var (status, reason) = RppgAnalyzer.Judge(est.Rate, est.PeakRatio, band);
        return status == SegmentStatus.Valid ? null : reason;
    }

    private static IEnumerable<double> Last(List<double> values, int n) => values.Skip(Math.Max(0, values.Count - n));

    /// <summary>최근 n개의 최댓값 - 최솟값. n개가 안 쌓였으면 null</summary>
    private static double? Spread(List<double> values, int n) => values.Count < n ? null : Last(values, n).Max() - Last(values, n).Min();

    private static double Median(IEnumerable<double> values)
    {
        var v = values.Order().ToArray();
        return v.Length % 2 == 1 ? v[v.Length / 2] : (v[v.Length / 2 - 1] + v[v.Length / 2]) / 2;
    }

    private static int FirstIndexFrom(double[] times, double from)
    {
        int i = Array.BinarySearch(times, from);
        return i >= 0 ? i : ~i;
    }
}

/// <summary>
/// 측정 중 화면에 그릴 맥박·호흡 파형 — 스트리밍 엔진(stream.py _update_signals의 wave) 방식.
///   - 맥박: POS 맥박 신호 → 앞쪽만 거르는 대역 필터(0.7~3Hz) → 최근 6초
///   - 호흡: 가슴 위치(움직임 누적) → 앞쪽만 거르는 대역 필터(0.1~0.7Hz) → 최근 15초
///   - 최근 10초 표준편차로 나누고 ±3에서 자른다(한 번 튀는 값이 파형 전체를 납작하게 만들지 않게).
/// 결과는 화면 폭에 맞춘 points개 값(-1~1, 위가 +). 아직 채워지지 않은 왼쪽은 NaN. 화면 스레드가 아닌 곳에서 부른다.
/// </summary>
public static class StreamWave
{
    public static double SnapshotSec => StreamOptions.Default.SnapshotSec;

    public static float[]? Pulse(OnDeviceCaptureData? all, int points = 90, StreamOptions? options = null)
    {
        var o = options ?? StreamOptions.Default;
        if (!TryTimes(all, 2.0, out var times, out double fps)) return null;   // stream.py: 2초가 쌓여야 맥박 신호를 만든다
        try
        {
            var bvp = Pos.Compute(Resampler.ToUniform(times, all!.Rgb, fps), fps);
            var y = StreamRateMonitor.CausalBand(bvp, fps, o.BeatLowHz, o.BeatHighHz);
            return LiveWave.Fit(Normalize(y, fps, o.WaveStdSec), fps, o.HrWaveSec, points);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static float[]? Breath(OnDeviceCaptureData? all, int points = 90, StreamOptions? options = null)
    {
        var o = options ?? StreamOptions.Default;
        if (!TryTimes(all, 0.5, out var times, out double fps)) return null;
        try
        {
            var pos = StreamRateMonitor.ChestPosition(all!, times, fps, 0);
            if (pos is null || pos.Length <= 30) return null;
            var y = StreamRateMonitor.CausalBand(pos, fps, o.BreathLowHz, o.BreathHighHz);
            for (int i = 0; i < y.Length; i++) y[i] = -y[i];   // 영상 좌표는 아래가 +라 부호를 바꿔 숨을 들이쉬면(가슴이 올라가면) 위로 그린다
            return LiveWave.Fit(Normalize(y, fps, o.WaveStdSec), fps, o.RrWaveSec, points);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>최근 stdSec초의 표준편차로 나누고 ±3에서 자른다(stream.py _wave_out)</summary>
    private static double[] Normalize(double[] y, double fps, double stdSec)
    {
        int start = Math.Max(0, y.Length - (int)Math.Round(stdSec * fps));
        double sd = y.Length - start > 3 ? NumPyMath.Std(y.AsSpan(start)) : NumPyMath.Std(y);
        sd = Math.Max(sd, 1e-9);
        var r = new double[y.Length];
        for (int i = 0; i < y.Length; i++) r[i] = Math.Clamp(y[i] / sd, -3.0, 3.0);
        return r;
    }

    private static bool TryTimes(OnDeviceCaptureData? all, double minSec, out double[] times, out double fps)
    {
        times = [];
        fps = 0;
        if (all is null || all.FrameCount < 30) return false;
        times = all.TimesSec();
        double span = times[^1];
        if (!(span >= minSec)) return false;
        fps = (all.FrameCount - 1) / span;
        return fps > 0 && double.IsFinite(fps);
    }
}

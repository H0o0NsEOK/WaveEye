namespace WaveEye.Services;

// ─────────────────────────────────────────────────────────────────────────────
// 실제 서버 구현. 화면은 IAuthService / IRecordRepository / IAnalysisService만 알고,
// AppServices가 AppConfig.UseServer 값에 따라 여기 구현(서버) 또는 Local* 구현(기기 내 가짜)을 끼운다.
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>Supabase Auth 로그인·회원가입 (SupabaseAuth를 화면용 인터페이스로 감싼다)</summary>
public sealed class SupabaseAuthService : IAuthService
{
    public string? CurrentEmail => SupabaseAuth.Email;
    public bool IsSignedIn => SupabaseAuth.IsSignedIn;
    public string? LastErrorMessage { get; private set; }

    public Task<AuthResult> SignInAsync(string emailOrId, string password) =>
        Run(() => SupabaseAuth.SignInAsync(emailOrId, password));

    public async Task<AuthResult> SignUpAsync(string email, string password)
    {
        // 화면에서 보여준 기준(8자 이상, 영문+숫자)을 서버 요청 전에 먼저 확인한다.
        if (!LocalAuthService.IsValidEmail(email.Trim())) return AuthResult.InvalidEmail;
        if (!LocalAuthService.IsStrongPassword(password)) return AuthResult.WeakPassword;
        return await Run(() => SupabaseAuth.SignUpAsync(email, password));
    }

    public void SignOut() => _ = SupabaseAuth.SignOutAsync();

    async Task<AuthResult> Run(Func<Task> action)
    {
        LastErrorMessage = null;
        try
        {
            await action();
            return AuthResult.Success;
        }
        catch (ApiException ex)
        {
            LastErrorMessage = ex.Message;
            return ex.Code switch
            {
                "invalid_credentials" or "email_not_confirmed" => AuthResult.InvalidCredentials,
                "user_already_exists" or "email_exists" => AuthResult.EmailInUse,
                "weak_password" => AuthResult.WeakPassword,
                "email_address_invalid" or "validation_failed" => AuthResult.InvalidEmail,
                "NETWORK_ERROR" => AuthResult.NetworkError,
                _ => ex.StatusCode == 400 ? AuthResult.InvalidCredentials : AuthResult.Unknown,
            };
        }
    }
}

/// <summary>
/// 측정 기록. 화면은 동기 메서드 All()로 목록을 읽으므로, 서버 목록을 메모리에 담아 두고(cache)
/// 화면이 열릴 때 RefreshAsync()로 새로 받아온다.
/// 결과는 분석 작업자가 서버 DB에 저장하므로, 앱의 "저장"은 서버에 이미 있는 기록을 확인하는 의미다.
/// </summary>
public sealed class ServerRecordRepository : IRecordRepository
{
    const int PageSize = 50;
    const int MaxPages = 10;   // 최대 500건 (최근 1년)
    static readonly TimeSpan FailedShownFor = TimeSpan.FromHours(24);
    List<MeasurementRecord> cache = new();
    List<PendingMeasurement> pending = new();

    public IReadOnlyList<MeasurementRecord> All(string userEmail) => cache;
    public IReadOnlyList<PendingMeasurement> Pending => pending;

    public async Task RefreshAsync()
    {
        var list = new List<MeasurementRecord>();
        var waiting = new List<PendingMeasurement>();
        DateTime? before = null;
        var from = DateTimeOffset.UtcNow.AddDays(-366);
        for (int page = 0; page < MaxPages; page++)
        {
            var res = await ApiClient.ListMeasurementsAsync(PageSize, from: from, before: before);
            foreach (var m in res.Items)
            {
                // 아직 결과가 없는 측정은 기록 목록(추이·리포트 계산에도 쓰임)과 따로 모은다.
                // CREATED(업로드 전)는 측정 화면이 처리 중이거나 버려진 것이라 보여 주지 않는다.
                var at = ServerMapping.ToLocal(m.MeasuredAt ?? m.CreatedAt);   // 측정 시각(예전 서버면 받은 시각)
                if (m.Status is MeasurementStatus.Uploaded or MeasurementStatus.Analyzing)
                    waiting.Add(new PendingMeasurement { MeasurementId = m.MeasurementId, MeasuredAt = at, Waiting = m.Status == MeasurementStatus.Uploaded });
                else if (m.Status == MeasurementStatus.Failed && at > DateTime.Now - FailedShownFor)
                    waiting.Add(new PendingMeasurement { MeasurementId = m.MeasurementId, MeasuredAt = at, Failed = true });

                // 기록 화면에는 분석이 끝나 값이 있는 측정만 보여 준다
                if (m.Status != MeasurementStatus.Completed || (m.HrMean is null && m.RrMean is null)) continue;
                list.Add(new MeasurementRecord
                {
                    SessionId = m.MeasurementId,
                    MeasuredAt = at,
                    HrBpm = ServerMapping.ToDouble(m.HrMean),
                    RrPerMin = ServerMapping.ToDouble(m.RrMean),
                    Tags = m.Tags ?? new(),
                    Condition = m.Condition,
                });
            }
            if (res.NextBefore is null) break;
            before = res.NextBefore;
        }
        cache = list.OrderByDescending(r => r.MeasuredAt).ToList();
        pending = waiting.OrderByDescending(p => p.MeasuredAt).ToList();
    }

    public async Task DeletePendingAsync(PendingMeasurement item)
    {
        await ApiClient.DeleteMeasurementAsync(item.MeasurementId);
        pending.RemoveAll(p => p.MeasurementId == item.MeasurementId);
    }

    public Task SaveAsync(string userEmail, MeasurementRecord record)
    {
        cache.RemoveAll(r => r.SessionId == record.SessionId);
        cache.Insert(0, record);
        cache = cache.OrderByDescending(r => r.MeasuredAt).ToList();
        return Task.CompletedTask;
    }

    public async Task DeleteAsync(string userEmail, MeasurementRecord record)
    {
        await ApiClient.DeleteMeasurementAsync(record.SessionId);
        cache.RemoveAll(r => r.SessionId == record.SessionId);
    }

    /// <summary>
    /// 측정 메모 저장(PUT /measurements/{id}/note). 서버가 정리해 저장한 값(태그 순서 등)으로 기록과 목록 캐시를 고친다.
    /// 실패하면 예외(ApiException) → 화면이 알리고, 결과·기록은 그대로다(메모만 안 남음).
    /// </summary>
    public async Task SaveNoteAsync(string userEmail, MeasurementRecord record, IReadOnlyList<string> tags, int? condition)
    {
        var saved = await ApiClient.SaveNoteAsync(record.SessionId, tags, condition);
        record.Tags = saved.Tags ?? new();
        record.Condition = saved.Condition;
        if (cache.FirstOrDefault(r => r.SessionId == record.SessionId) is { } cached && !ReferenceEquals(cached, record))
        {
            cached.Tags = record.Tags;
            cached.Condition = record.Condition;
        }
    }
}

/// <summary>분석 결과가 제한 시간 안에 나오지 않음. 서버에서는 계속 분석되며 나중에 기록에서 확인할 수 있다.</summary>
public sealed class AnalysisPendingException(Guid measurementId)
    : Exception("분석이 아직 끝나지 않았어요. 결과는 잠시 후 기록에서 확인할 수 있어요.")
{
    public Guid MeasurementId { get; } = measurementId;
}

/// <summary>
/// 촬영 영상 → 서버 분석.
/// ① 측정 생성(POST /measurements) → ② Storage에 영상 직접 업로드 → ③ 영상 정보와 함께 업로드 완료 알림
/// → ④ 분석 작업자가 끝낼 때까지 결과 조회 반복(GET /measurements/{id}/result).
/// 같은 capture로 다시 호출하면 ClientRequestId가 같아서 서버가 기존 측정을 돌려준다(중복 생성 없음).
/// </summary>
public sealed class ServerAnalysisService : IAnalysisService
{
    static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(4);

    public async Task<AnalysisOutcome> AnalyzeAsync(MeasurementCapture capture, CancellationToken ct = default)
    {
        bool hasVideo = !string.IsNullOrEmpty(capture.VideoPath) && File.Exists(capture.VideoPath);
        if (capture.Attempted is null && !hasVideo)
            return new AnalysisOutcome { HoldReason = HoldReason.LowSnr };   // 녹화 실패 → 신호 부족 안내

        // 한도를 넘는 파일은 올려 봐야 거절되므로, 서버에 측정을 만들기 "전에" 바로 알린다
        // (먼저 만들면 업로드되지 않은 측정이 서버에 남는다)
        if (hasVideo)
        {
            var size = new FileInfo(capture.VideoPath!).Length;
            AppLog.Info($"video size: {size / 1024.0 / 1024.0:0.0}MB");
            if (size > AppConfig.MaxUploadBytes)
                throw new ApiException(413, "VIDEO_TOO_LARGE",
                    $"영상 파일이 너무 커요({size / 1024 / 1024}MB, 최대 {AppConfig.MaxUploadBytes / 1024 / 1024}MB).");
        }

        capture.OnStatus?.Invoke("측정 정보를 등록하고 있어요");
        var m = await ApiClient.CreateMeasurementAsync(capture.ClientRequestId, startedAt: capture.StartedAt);
        capture.Attempted = m.MeasurementId;

        if (m.Status == MeasurementStatus.Created)
        {
            // 재시도인데 영상이 이미 지워졌다면 다시 올릴 수 없다 → 다시 측정 안내
            if (!hasVideo) return new AnalysisOutcome { HoldReason = HoldReason.LowSnr };

            var progress = new Progress<double>(p => capture.OnStatus?.Invoke($"영상을 올리고 있어요 {(int)(p * 100)}%"));
            await ApiClient.UploadVideoAsync(m, capture.VideoPath!, progress);
            var video = VideoProbe.Read(capture.VideoPath!, TimeSpan.FromSeconds(capture.PlannedDurationSec));
            capture.OnStatus?.Invoke("분석을 요청하고 있어요");
            m = await ApiClient.CompleteUploadAsync(m.MeasurementId, video);
        }

        // 서버에 올라갔으므로 기기의 원본 영상은 지운다(기본 보관 정책: 분석 후 삭제)
        TryDelete(capture.VideoPath);

        capture.OnStatus?.Invoke("측정 결과를 분석하고 있어요");
        var deadline = DateTime.UtcNow + AppConfig.AnalysisWaitLimit;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var r = await ApiClient.GetResultAsync(m.MeasurementId);
            if (r.Status == MeasurementStatus.Completed) return ServerMapping.ToOutcome(r, capture.StartedAt);
            if (r.Status == MeasurementStatus.Failed)
            {
                if (ServerMapping.IsSystemFailure(r.FailureCode))
                    throw new ApiException(422, "ANALYSIS_FAILED", "영상을 분석하는 중 문제가 생겼어요. 다시 측정해 주세요.");
                return new AnalysisOutcome { HoldReason = ServerMapping.ToHoldReason(r.FailureCode) };
            }
            if (DateTime.UtcNow > deadline) throw new AnalysisPendingException(m.MeasurementId);
            await Task.Delay(PollInterval, ct);
        }
    }

    static void TryDelete(string? path)
    {
        try { if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path); } catch { }
    }
}

/// <summary>서버 응답 → 화면 모델 변환</summary>
public static class ServerMapping
{
    public static DateTime ToLocal(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();
    public static double? ToDouble(decimal? v) => v is null ? null : Math.Round((double)v.Value, 1);

    public static AnalysisOutcome ToOutcome(MeasurementResult r, DateTime startedAt)
    {
        var record = new MeasurementRecord
        {
            SessionId = r.MeasurementId,
            MeasuredAt = startedAt,
            HrBpm = ToDouble(r.Hr?.MeanValue),
            RrPerMin = ToDouble(r.Rr?.MeanValue),
            HrValidRatio = (double)(r.Hr?.ValidRatio ?? 0),
            RrValidRatio = (double)(r.Rr?.ValidRatio ?? 0),
            HrHoldReason = MainHoldReason(r.Hr),
            RrHoldReason = MainHoldReason(r.Rr),
        };
        ApplyCounts(record, r);
        if (record.Guide is { Level: not WaveEye.Analysis.GuideLevel.Ok } g)
            AppLog.Info($"result guide: {g.Level} {g.Signal} {g.Issue} (HR {g.Hr.Level}/{g.Hr.Issue}, RR {g.Rr.Level}/{g.Rr.Issue})");
        // 두 값 모두 판단 보류면 수치 대신 품질 확인 화면으로
        return record.IsValid
            ? new AnalysisOutcome { Record = record }
            : new AnalysisOutcome { HoldReason = ToHoldReason(record.HrHoldReason ?? record.RrHoldReason) };
    }

    /// <summary>분석 결과의 구간 개수(유효/전체)와 결과 안내(Guide)를 기록에 채운다. 기록 상세 화면이 결과를 다시 받아올 때도 쓴다.</summary>
    public static void ApplyCounts(MeasurementRecord record, MeasurementResult r)
    {
        record.HrValidCount = r.Hr?.ValidCount ?? 0;
        record.HrTotalCount = r.Hr?.TotalCount ?? 0;
        record.RrValidCount = r.Rr?.ValidCount ?? 0;
        record.RrTotalCount = r.Rr?.TotalCount ?? 0;
        record.Guide = ToGuide(r);
        // 측정 메모(예전 서버면 null → 기록에 있던 값을 그대로 둔다)
        if (r.Tags is not null) record.Tags = r.Tags;
        if (r.Tags is not null || r.Condition is not null) record.Condition = r.Condition;
    }

    /// <summary>서버 결과의 구간(심박·호흡 각 20초 구간) → "왜 이렇게 나왔는지" 안내. 규칙은 공유 라이브러리 MeasurementGuide</summary>
    public static WaveEye.Analysis.MeasurementGuideResult ToGuide(MeasurementResult r)
    {
        static List<WaveEye.Analysis.GuideSegment>? Segs(SignalResult? s) =>
            s?.Segments.OrderBy(x => x.StartMs).Select(x => new WaveEye.Analysis.GuideSegment(x.Status, ToDouble(x.Value), x.HoldReason)).ToList();
        return WaveEye.Analysis.MeasurementGuide.Evaluate(Segs(r.Hr), Segs(r.Rr));
    }

    /// <summary>HOLD 구간에서 가장 많이 나온 사유</summary>
    static string? MainHoldReason(SignalResult? s) =>
        s?.Segments.Where(x => x.HoldReason != null).GroupBy(x => x.HoldReason!)
            .OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();

    /// <summary>
    /// 서버 실패 코드·보류 사유 → 화면이 아는 사유. 코드는 분석 엔진(ai/engine/analyze.py) 기준이다(팀 결정 2026-11-10).
    ///   NO_FACE(얼굴을 못 찾음) · ROI_LOST(구간의 절반 이상 얼굴을 놓침)        → 얼굴 위치
    ///   LOW_PERIODICITY(규칙적인 신호가 안 보임) · OUT_OF_RANGE(값이 범위 밖) → 신호 부족
    /// 엔진은 움직임·조명을 구분하지 않으므로 그 두 카드는 점검 항목으로만 보인다. 모르는 코드는 '신호 부족'.
    /// </summary>
    public static string ToHoldReason(string? code) => code switch
    {
        "NO_FACE" or "ROI_LOST" => HoldReason.FaceNotDetected,
        "LOW_PERIODICITY" or "OUT_OF_RANGE" => HoldReason.LowSnr,
        HoldReason.FaceNotDetected or HoldReason.ExcessiveMotion or HoldReason.LowLight or HoldReason.LowSnr or HoldReason.FrameDrop => code,
        _ => HoldReason.LowSnr,
    };

    /// <summary>
    /// 촬영 품질 문제가 아니라 영상·분석 자체가 실패한 코드인지.
    /// (엔진: 영상을 못 읽음·너무 짧음·분석 오류 / 작업자: 다운로드 실패·시간 초과 등)
    /// 이때는 품질 안내 화면 대신 "분석하지 못했어요, 다시 측정" 안내를 보여 준다.
    /// </summary>
    public static bool IsSystemFailure(string? code) => code is
        "VIDEO_UNREADABLE" or "VIDEO_TOO_SHORT" or "ANALYSIS_ERROR" or "INVALID_RESULT"
        or "VIDEO_NOT_FOUND" or "DOWNLOAD_FAILED" or "WORKER_ERROR" or "LEASE_EXPIRED";
}

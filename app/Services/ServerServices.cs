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
    List<MeasurementRecord> cache = new();

    public IReadOnlyList<MeasurementRecord> All(string userEmail) => cache;

    public async Task RefreshAsync()
    {
        var list = new List<MeasurementRecord>();
        DateTime? before = null;
        var from = DateTimeOffset.UtcNow.AddDays(-366);
        for (int page = 0; page < MaxPages; page++)
        {
            var res = await ApiClient.ListMeasurementsAsync(PageSize, from: from, before: before);
            foreach (var m in res.Items)
            {
                // 기록 화면에는 분석이 끝나 값이 있는 측정만 보여 준다(분석 중·실패는 제외)
                if (m.Status != MeasurementStatus.Completed || (m.HrMean is null && m.RrMean is null)) continue;
                list.Add(new MeasurementRecord
                {
                    SessionId = m.MeasurementId,
                    MeasuredAt = ServerMapping.ToLocal(m.CreatedAt),
                    HrBpm = ServerMapping.ToDouble(m.HrMean),
                    RrPerMin = ServerMapping.ToDouble(m.RrMean),
                });
            }
            if (res.NextBefore is null) break;
            before = res.NextBefore;
        }
        cache = list.OrderByDescending(r => r.MeasuredAt).ToList();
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
            System.Diagnostics.Debug.WriteLine($"[WaveEye] video size: {size / 1024.0 / 1024.0:0.0}MB");
            if (size > AppConfig.MaxUploadBytes)
                throw new ApiException(413, "VIDEO_TOO_LARGE",
                    $"영상 파일이 너무 커요({size / 1024 / 1024}MB, 최대 {AppConfig.MaxUploadBytes / 1024 / 1024}MB).");
        }

        capture.OnStatus?.Invoke("측정 정보를 등록하고 있어요");
        var m = await ApiClient.CreateMeasurementAsync(capture.ClientRequestId);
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
                return new AnalysisOutcome { HoldReason = ServerMapping.ToHoldReason(r.FailureCode) };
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
        // 두 값 모두 판단 보류면 수치 대신 품질 확인 화면으로
        return record.IsValid
            ? new AnalysisOutcome { Record = record }
            : new AnalysisOutcome { HoldReason = ToHoldReason(record.HrHoldReason ?? record.RrHoldReason) };
    }

    /// <summary>HOLD 구간에서 가장 많이 나온 사유</summary>
    static string? MainHoldReason(SignalResult? s) =>
        s?.Segments.Where(x => x.HoldReason != null).GroupBy(x => x.HoldReason!)
            .OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();

    /// <summary>서버 실패 코드·보류 사유 → 화면이 아는 사유. 모르는 코드는 '신호 부족'으로 안내한다.</summary>
    public static string ToHoldReason(string? code) => code switch
    {
        HoldReason.FaceNotDetected or HoldReason.ExcessiveMotion or HoldReason.LowLight or HoldReason.LowSnr or HoldReason.FrameDrop => code,
        _ => HoldReason.LowSnr,
    };
}

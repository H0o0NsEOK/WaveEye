namespace WaveEye.Services;

/// <summary>
/// 앱 전역 서비스 모음. 백엔드 연결 시 이 파일에서 구현체만 바꾼다.
///   Auth     → Supabase Auth
///   Records  → measurement_sessions / measurement_summaries 조회 API
///   Analysis → 영상 업로드 + analysis_jobs 상태 조회 API
/// </summary>
public static class AppServices
{
    static IKeyValueStore? store;
    static IKeyValueStore Store => store ??= new PreferencesStore();

    static IAuthService? auth;
    static IRecordRepository? records;
    static IAnalysisService? analysis;
    static ProfileService? profiles;

    // AppConfig.UseServer = true면 실제 서버 구현(ServerServices.cs), false면 기기 내 가짜 구현(화면 작업용)
    public static IAuthService Auth { get => auth ??= AppConfig.UseServer ? new SupabaseAuthService() : new LocalAuthService(Store); set => auth = value; }
    public static IRecordRepository Records { get => records ??= AppConfig.UseServer ? new ServerRecordRepository() : new LocalRecordRepository(Store); set => records = value; }
    // 서버 구현: 휴대폰 분석 데이터가 있으면 휴대폰 분석(결과만 저장), 영상이면 서버 분석 (Services/OnDevice/DeviceAnalysisService.cs)
    public static IAnalysisService Analysis
    {
        get => analysis ??= AppConfig.UseServer
            ? new OnDevice.RoutingAnalysisService(new OnDevice.DeviceAnalysisService(), new ServerAnalysisService())
            : new LocalAnalysisService();
        set => analysis = value;
    }

    /// <summary>로그인 실패 등의 서버 오류 문구(서버 구현일 때만 값이 있음)</summary>
    public static string? AuthErrorMessage => (Auth as SupabaseAuthService)?.LastErrorMessage;
    public static ProfileService Profiles { get => profiles ??= new ProfileService(Store); set => profiles = value; }

    /// <summary>단위 점검 등에서 저장소를 바꿔 끼울 때 사용.</summary>
    public static void UseStore(IKeyValueStore custom) { store = custom; auth = null; records = null; profiles = null; }

    public static string UserEmail => Auth.CurrentEmail ?? string.Empty;

    public static IReadOnlyList<MeasurementRecord> MyRecords() => Records.All(UserEmail);
}

/// <summary>카메라 권한을 이전에 요청했는지 기록(처음 요청 화면과 거부 안내 화면을 구분).</summary>
public static class CameraAccessState
{
    const string AskedKey = "camera.permission.asked";
    public static bool WasAsked => Preferences.Default.Get(AskedKey, false);
    public static void MarkAsked() => Preferences.Default.Set(AskedKey, true);
}

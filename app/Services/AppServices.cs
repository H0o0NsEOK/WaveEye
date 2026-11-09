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

    public static IAuthService Auth { get => auth ??= new LocalAuthService(Store); set => auth = value; }
    public static IRecordRepository Records { get => records ??= new LocalRecordRepository(Store); set => records = value; }
    public static IAnalysisService Analysis { get => analysis ??= new LocalAnalysisService(); set => analysis = value; }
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

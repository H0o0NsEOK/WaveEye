namespace WaveEye.Api.Models;

/// <summary>
/// consent_records.purpose에 들어갈 수 있는 값. DB의 CHECK 제약(ck_consent_records_1)과 같아야 한다.
/// </summary>
public static class ConsentPurposes
{
    /// <summary>영상 촬영·업로드 (필수)</summary>
    public const string VideoUpload = "VIDEO_UPLOAD";

    /// <summary>건강정보(HR·RR) 처리 (필수)</summary>
    public const string HealthData = "HEALTH_DATA";

    /// <summary>개발·평가용 영상 보관 (선택)</summary>
    public const string DevRetention = "DEV_RETENTION";

    /// <summary>측정을 만들기 전에 모두 유효해야 하는 동의</summary>
    public static readonly IReadOnlyList<string> Required = [VideoUpload, HealthData];

    public static readonly IReadOnlyList<string> All = [VideoUpload, HealthData, DevRetention];

    public static bool IsValid(string purpose) => All.Contains(purpose);
}

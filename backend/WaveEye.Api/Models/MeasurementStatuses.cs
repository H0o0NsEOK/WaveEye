namespace WaveEye.Api.Models;

/// <summary>measurements.status 값 (분석 진행 상태). DB CHECK 제약(ck_measurements_1)과 같아야 한다.</summary>
public static class MeasurementStatuses
{
    public const string Created = "CREATED";     // 측정 생성, 업로드 대기
    public const string Uploaded = "UPLOADED";   // 업로드 확인 완료
    public const string Analyzing = "ANALYZING"; // 분석 중
    public const string Completed = "COMPLETED"; // 결과 저장 완료
    public const string Failed = "FAILED";       // 최종 실패

    /// <summary>한도 검사에서 "진행 중"으로 세는 상태</summary>
    public static readonly IReadOnlyList<string> InProgress = [Created, Uploaded, Analyzing];
}

/// <summary>analysis_jobs.status 값. DB CHECK 제약(ck_analysis_jobs_1)과 같아야 한다.</summary>
public static class JobStatuses
{
    public const string Queued = "QUEUED";       // 대기 중
    public const string Running = "RUNNING";     // 작업자가 처리 중
    public const string Succeeded = "SUCCEEDED"; // 결과 저장 완료
    public const string Failed = "FAILED";       // 실패(재시도 3회 초과 또는 취소)
}

/// <summary>measurements.video_status 값 (영상 보관 상태). 분석 상태와 따로 관리한다.</summary>
public static class VideoStatuses
{
    public const string Pending = "PENDING";             // 아직 업로드 확인 전
    public const string Stored = "STORED";               // Storage에 보관 중
    public const string Deleted = "DELETED";             // 삭제 완료
    public const string DeleteFailed = "DELETE_FAILED";  // 삭제 실패 → 재처리 대상
    public const string None = "NONE";                   // 영상 없음(휴대폰 분석 측정, video_path도 NULL)
}

/// <summary>측정을 어디서 분석하는지. POST /measurements의 analysisMode 값.</summary>
public static class AnalysisModes
{
    /// <summary>영상을 올려 서버(분석 서버)가 분석 (기본값, 개발자 메뉴의 서버 측정)</summary>
    public const string Server = "SERVER";

    /// <summary>휴대폰 안에서 분석하고 결과만 보냄 (메인 화면 측정). 영상을 올리지 않는다.</summary>
    public const string Device = "DEVICE";
}

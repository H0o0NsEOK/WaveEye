namespace WaveEye.Api.Options;

/// <summary>appsettings.json의 "Cleanup" 섹션. 영상 삭제·정리 백그라운드 작업 설정.</summary>
public class CleanupOptions
{
    public const string SectionName = "Cleanup";

    /// <summary>false면 정리 작업을 돌리지 않는다(예: 여러 명이 같은 DB로 개발할 때 한 명만 켜기)</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>몇 초마다 정리할지</summary>
    public int IntervalSeconds { get; set; } = 60;

    /// <summary>한 번에 지울 최대 영상 수</summary>
    public int BatchSize { get; set; } = 50;

    /// <summary>측정을 만든 뒤 이 시간이 지나도 업로드 확인(CREATED → UPLOADED)이 안 되면 실패로 정리</summary>
    public int StaleUploadHours { get; set; } = 24;
}

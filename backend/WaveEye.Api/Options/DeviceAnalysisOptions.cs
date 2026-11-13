namespace WaveEye.Api.Options;

/// <summary>
/// appsettings.json의 "DeviceAnalysis" 섹션. 휴대폰 분석 결과를 어떤 모델로 기록할지.
/// DB model_versions에 등록한 휴대폰 모델(backend/sql/2026-11-13_models_ondevice_0_2.sql, 비활성)과 같아야 한다.
/// 휴대폰 분석 계산이 바뀌면: DB에 새 모델 행을 추가 → 여기 값을 바꾸고 → 앱의 EngineVersion도 같은 값으로.
/// </summary>
public class DeviceAnalysisOptions
{
    public const string SectionName = "DeviceAnalysis";

    /// <summary>model_versions.algorithm</summary>
    public string Algorithm { get; set; } = "ONDEVICE_POS_CHEST_OF";

    /// <summary>model_versions.code_version = 앱이 보내는 EngineVersion</summary>
    public string CodeVersion { get; set; } = "analysis-0.2";

    /// <summary>한 측정에서 받을 수 있는 구간 수(신호 종류마다). 보통 3개(30초, 20초 창, 5초 간격)</summary>
    public int MaxSegmentsPerSignal { get; set; } = 10;

    /// <summary>구간 끝이 측정 길이를 넘어도 되는 여유(ms). 앱의 시각 반올림 차이를 허용</summary>
    public int EndToleranceMs { get; set; } = 1000;
}

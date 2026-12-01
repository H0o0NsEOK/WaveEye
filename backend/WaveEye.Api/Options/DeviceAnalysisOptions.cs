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

    /// <summary>
    /// 휴대폰 분석 측정 길이(초). 앱에서 30초·1분·3분·5분 중 고른다(2026-12-01 멘토링).
    /// 영상을 올리지 않아 업로드 용량 제한이 없으므로, 서버 분석(Measurement 설정, 25~35초)과 따로 둔다.
    /// 최대는 5분 + 여유 5초
    /// </summary>
    public decimal MinDurationSec { get; set; } = 25;

    public decimal MaxDurationSec { get; set; } = 305;

    /// <summary>
    /// 한 측정에서 받을 수 있는 구간 수(신호 종류마다). 20초 창·5초 간격이면 30초 3개, 1분 9개, 3분 33개, 5분 57개
    /// </summary>
    public int MaxSegmentsPerSignal { get; set; } = 60;

    /// <summary>구간 끝이 측정 길이를 넘어도 되는 여유(ms). 앱의 시각 반올림 차이를 허용</summary>
    public int EndToleranceMs { get; set; } = 1000;
}

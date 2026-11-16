namespace WaveEye.Api.Models;

/// <summary>
/// 운영 현황에서 쓰는 "코드 → 쉬운 말" 대응표.
/// 같은 표가 sql/ops_overview.sql에도 있으므로 한쪽을 고치면 다른 쪽도 함께 고친다.
/// </summary>
public static class OpsLabels
{
    /// <summary>쉬운 이름과 한 줄 설명</summary>
    public record Label(string Name, string Note);

    /// <summary>영상을 올리지 않아 실패 처리된 측정(분석 작업이 없음)에 붙이는 가상 코드</summary>
    public const string NoUpload = "NO_UPLOAD";
    /// <summary>휴대폰 분석 측정인데 결과가 저장되지 않아 실패 처리된 측정(분석 작업이 없음)에 붙이는 가상 코드</summary>
    public const string NoDeviceResult = "NO_DEVICE_RESULT";
    public const string Unknown = "UNKNOWN";

    /// <summary>측정이 실패한 이유(analysis_jobs.error_code)</summary>
    private static readonly Dictionary<string, Label> Failures = new()
    {
        ["NO_FACE"] = new("얼굴을 찾지 못함", "영상 전체에서 얼굴이 한 번도 잡히지 않음"),
        ["VIDEO_UNREADABLE"] = new("영상을 열 수 없음", "파일이 깨졌거나 형식이 맞지 않음"),
        ["VIDEO_TOO_SHORT"] = new("영상이 너무 짧음", "20초보다 짧게 찍힘"),
        ["ANALYSIS_ERROR"] = new("분석 프로그램 오류", "분석 서버의 프로그램·설치 문제(예: OpenCV 버전)"),
        ["INVALID_RESULT"] = new("분석 결과가 형식에 맞지 않음", "분석 프로그램이 저장할 수 없는 값을 냄"),
        ["VIDEO_NOT_FOUND"] = new("영상 파일이 없음", "저장소에 영상이 없음(이미 지워졌거나 올라오지 않음)"),
        ["DOWNLOAD_FAILED"] = new("영상 내려받기 실패", "분석 서버가 영상을 받지 못함(네트워크·권한)"),
        ["WORKER_ERROR"] = new("분석 서버 내부 오류", "분석 서버에서 예상하지 못한 오류"),
        ["LEASE_EXPIRED"] = new("분석이 끝나지 않고 멈춤", "3번 시도하는 동안 매번 도중에 끊김(분석 서버가 꺼짐)"),
        [NoUpload] = new("영상을 올리지 않음", "측정을 시작했지만 24시간 동안 영상이 올라오지 않음"),
        [NoDeviceResult] = new("휴대폰 분석 결과가 오지 않음", "휴대폰 분석 측정을 시작했지만 24시간 동안 결과가 저장되지 않음(앱 종료, 인터넷 끊김)"),
        [Unknown] = new("원인 기록 없음", "실패 이유가 기록되지 않음"),
    };

    /// <summary>구간이 값을 내지 못한 이유(analysis_segments.hold_reason)</summary>
    private static readonly Dictionary<string, Label> Holds = new()
    {
        ["ROI_LOST"] = new("얼굴 인식 부족", "구간의 절반 넘게 얼굴을 찾지 못함(고개 돌림, 흔들림, 어두움, 너무 가깝거나 멂)"),
        ["LOW_PERIODICITY"] = new("신호가 약함", "규칙적인 박동·호흡 리듬이 뚜렷하지 않음(움직임, 조명 변화)"),
        ["OUT_OF_RANGE"] = new("값이 범위를 벗어남", "심박 40~180, 호흡 8~28 밖의 값이 나옴"),
        ["ANALYSIS_ERROR"] = new("계산 오류", "이 구간을 계산하다 오류가 남"),
        // 2026-11-06~09 시험용 가짜 결과(dev_fake_result.sql 옛 버전)에 남아 있는 코드. 지금 분석 프로그램은 쓰지 않는다
        ["LOW_SIGNAL_QUALITY"] = new("신호 품질이 낮음", "예전 시험용 가짜 결과에 쓰던 이유(지금은 쓰지 않음)"),
        [Unknown] = new("원인 기록 없음", "이유가 기록되지 않음"),
    };

    /// <summary>표에 없는 새 코드는 코드 그대로 보여 준다(숨기지 않아야 새 문제를 알아챌 수 있다).</summary>
    public static Label ForFailure(string code) => Failures.GetValueOrDefault(code) ?? new Label(code, string.Empty);

    public static Label ForHold(string code) => Holds.GetValueOrDefault(code) ?? new Label(code, string.Empty);

    public static bool HasFailureLabel(string code) => Failures.ContainsKey(code);

    public static bool HasHoldLabel(string code) => Holds.ContainsKey(code);
}

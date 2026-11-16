namespace WaveEye.Api.Models.Dtos;

/// <summary>GET /admin/config 응답. 운영 현황 화면이 Supabase 로그인에 쓰는 공개 정보.</summary>
public record AdminConfigResponse(string SupabaseUrl, string SupabaseKey);

/// <summary>
/// GET /admin/overview 응답. 개수·비율만 담는다(이메일, 개별 측정값 같은 개인 정보는 넣지 않는다).
/// </summary>
public record OpsOverviewResponse(
    int Days,
    DateTime Since,          // 조회 시작 시각(한국 시간 자정을 UTC로 바꾼 값)
    DateTime GeneratedAt,    // 이 숫자를 만든 시각(DB 시계)
    OpsSummary Summary,
    OpsAnalysisServer AnalysisServer,
    IReadOnlyList<OpsFailureReason> Failures,
    OpsSegments Segments,
    IReadOnlyList<OpsDevice> Devices,
    OpsVideos Videos,
    IReadOnlyList<OpsAnalysisMode> Modes);   // 분석 방식별: 항상 [휴대폰 분석, 서버 분석] 2줄

/// <summary>기간 안의 측정 수. Total = 나머지 8개의 합.</summary>
public record OpsSummary(
    int Total,
    int Completed,           // 분석 완료
    int Failed,              // 분석 실패
    int Analyzing,           // 분석 중
    int Waiting,             // 분석 대기(영상은 올라옴)
    int NotUploaded,         // 영상 올리기 전(서버 분석)
    int ResultNotSaved,      // 결과 저장 전(휴대폰 분석: 측정은 만들었지만 결과가 아직 안 옴)
    int RemovedEarly,        // 분석이 끝나기 전에 사용자가 지움
    int HrMeasured,          // 분석 완료 중 심박수가 나온 측정
    int RrMeasured,          // 분석 완료 중 호흡수가 나온 측정
    int? AvgProcessingSec);  // 서버 분석 영상 1개 평균 분석 시간(초). 완료된 서버 분석이 없으면 null

/// <summary>분석 방식별 집계. 휴대폰 분석은 분석 서버를 거치지 않는다.</summary>
public record OpsAnalysisMode(
    string Mode,             // DEVICE / SERVER (측정 생성 때 analysisMode와 같은 값)
    string Label,            // 휴대폰 분석 / 서버 분석
    int Total, int Completed, int Failed,
    int? HrValidPercent, int? RrValidPercent,
    int? AvgProcessingMs);   // 평균 처리 시간(밀리초): 휴대폰 = 휴대폰 계산, 서버 = Colab 분석. 완료가 없으면 null

/// <summary>분석 서버(Colab)의 지금 상태. 기간과 무관하다.</summary>
public record OpsAnalysisServer(
    string State,            // RUNNING / STARTING_SOON / LIKELY_OFF / STUCK / IDLE
    string Level,            // 화면 색: good / warning / neutral
    string Label,            // 쉬운 말 (예: "꺼져 있는 것 같음")
    string Message,          // 무엇을 하면 되는지
    int Waiting,             // 기다리는 측정 수
    int? OldestWaitingMinutes,
    int Running,
    int Stuck,
    DateTime? LastFinishedAt);

public record OpsFailureReason(string Code, string Label, string Note, int Count);

/// <summary>구간(30초 영상 1개 = 구간 3개) 통계와 값을 내지 못한 이유</summary>
public record OpsSegments(
    int HrValid, int HrTotal, int? HrValidPercent,
    int RrValid, int RrTotal, int? RrValidPercent,
    IReadOnlyList<OpsHoldReason> Holds);

public record OpsHoldReason(string Code, string Label, string Note, int Hr, int Rr);

public record OpsDevice(
    string Device,
    int Total, int Completed, int Failed,
    int? HrValidPercent, int? RrValidPercent,
    int? AvgFps,
    bool LowFps);            // 초당 40장 미만으로 찍힘(60장을 지원하지 않는 기기)

public record OpsVideos(int Stored, int DeleteFailed);

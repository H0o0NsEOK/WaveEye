namespace WaveEye.Api.Models.Dtos;

/// <summary>GET /admin/config 응답. 운영 현황 화면이 Supabase 로그인에 쓰는 공개 정보.</summary>
public record AdminConfigResponse(string SupabaseUrl, string SupabaseKey);

/// <summary>
/// GET /admin/overview 응답. 누가 측정했는지 알 수 있는 정보(이메일, 사용자 ID)와 AI 해설 글은 넣지 않는다.
/// 개별 측정값은 최근 측정 목록(Recent)에만 있고, 사용자가 지운 측정은 값을 비운다.
/// </summary>
public record OpsOverviewResponse(
    int Days,
    DateTime Since,          // 조회 시작 시각(한국 시간 자정을 UTC로 바꾼 값)
    DateTime GeneratedAt,    // 이 숫자를 만든 시각(DB 시계)
    OpsServerInfo Server,
    OpsSummary Summary,
    OpsAnalysisServer AnalysisServer,
    IReadOnlyList<OpsFailureReason> Failures,
    OpsSegments Segments,
    IReadOnlyList<OpsDevice> Devices,
    OpsVideos Videos,
    IReadOnlyList<OpsAnalysisMode> Modes,    // 분석 방식별: 항상 [휴대폰 분석, 서버 분석] 2줄
    OpsAiReport AiReport,
    IReadOnlyList<OpsRecentMeasurement> Recent,
    OpsNoteUsage NoteUsage);

/// <summary>
/// 측정 메모 사용량(2026-11-25): 팀이 태그·컨디션을 잘 남기고 있는지(AI 해설 패턴용 기록이 쌓이는지) 보는 칸.
/// 기간 안 분석이 끝난 측정(지운 측정 제외) 기준. 태그·컨디션은 항상 전체 목록(0건 포함)을 화면 순서로 준다.
/// </summary>
public record OpsNoteUsage(
    int Completed, int WithNote, int? Percent,
    IReadOnlyList<OpsNoteCount> Tags,         // 6개 태그(운동 후 → 편히 쉰 뒤)
    IReadOnlyList<OpsNoteCount> Conditions);  // 컨디션 5단계(1 아주 나쁨 → 5 아주 좋음)

public record OpsNoteCount(string Key, string Label, int Count);

/// <summary>
/// 지금 응답하고 있는 서버 프로그램. 병합했는데 배포가 안 된 것을 알아채려고 보여 준다.
/// </summary>
public record OpsServerInfo(
    string? Commit,          // 배포된 커밋(40자리). Render가 넣어 주는 RENDER_GIT_COMMIT, 없으면 빌드에 새겨진 값, 둘 다 없으면 null
    DateTime StartedAt,      // 서버 프로그램이 시작한 시각(배포·재시작하면 바뀐다)
    string AiPromptVersion); // AI 리포트 해설 지시문 버전(appsettings AiReport:PromptVersion)

/// <summary>기간 안의 측정 수. Total = Completed부터 RemovedEarly까지 8개의 합.</summary>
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
    int? AvgProcessingSec,   // 서버 분석 영상 1개 평균 분석 시간(초). 완료된 서버 분석이 없으면 null
    int Users);              // 기간 안에 측정한 사람 수

/// <summary>AI 리포트 해설 개수. 저장된 해설을 다시 보는 것은 새로 만들지 않으므로 세지 않는다.</summary>
public record OpsAiReport(
    int TodayCreated,        // 오늘(한국 시간) 새로 만든 해설 = 서비스 전체 하루 한도와 비교하는 숫자
    int DailyLimitTotal,     // 서비스 전체 하루 한도(AiReport:DailyLimitTotal)
    int Total,               // 기간 안에 새로 만든 해설
    int Ai,                  // 그중 검사를 통과한 Claude 해설
    int Fallback,            // 그중 두 번 모두 검사에 걸려 서버 기본 문구로 대신한 것
    int? AiPercent,          // Ai / Total (%)
    int Users,               // 해설을 만든 사람 수
    DateTime? LastCreatedAt,
    IReadOnlyList<OpsPromptVersionCount> Versions);   // 지시문 버전별(최근에 쓴 버전부터)

public record OpsPromptVersionCount(string Version, int Count);

/// <summary>최근 측정 1건(최신순). 사용자 ID·이메일은 없다.</summary>
public record OpsRecentMeasurement(
    DateTime MeasuredAt,     // 측정 시작 시각
    string Mode,             // DEVICE / SERVER
    string ModeLabel,        // 휴대폰 분석 / 서버 분석
    string Device,
    string? AppVersion,
    string State,            // COMPLETED / FAILED / ANALYZING / WAITING / NOT_UPLOADED / RESULT_NOT_SAVED / DELETED
    string Level,            // 화면 색: good / warning / neutral
    string StateLabel,       // 쉬운 말 (예: "완료", "사용자가 삭제")
    string? Note,            // 실패 이유(쉬운 말). 실패가 아니면 null
    double? Hr,              // 평균 심박수(소수 첫째 자리). 값이 없거나 사용자가 지웠으면 null
    double? Rr,              // 평균 호흡수
    int HrValid, int HrTotal,
    int RrValid, int RrTotal,
    int? Fps,
    int? ProcessingMs,       // 계산 시간: 휴대폰 분석 = 휴대폰 계산, 서버 분석 = 분석 서버
    IReadOnlyList<string> NoteTags,   // 측정 메모 태그(화면 이름). 없거나 지운 측정이면 빈 목록
    string? NoteCondition);           // 측정 메모 컨디션(화면 이름). 없으면 null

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

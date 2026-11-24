namespace WaveEye.Analysis;

/// <summary>측정 준비 화면의 상태. Ready일 때만 [측정 시작]을 켠다.</summary>
public enum PrepState { Checking, Dark, Bright, NoFace, OffCenter, TooFar, TooClose, Ready }

/// <summary>
/// 얼굴 찾기 한 번의 결과(카메라 분석 스레드에서 0.3초마다).
/// Offset = 두 눈 가운데 점이 얼굴 원 중심에서 떨어진 거리, EyeRatio = 두 눈 사이 거리. 둘 다 얼굴 원 반지름을 1로 본 값이다.
/// </summary>
public sealed record FaceObservation(bool Found, double Offset, double EyeRatio)
{
    public static readonly FaceObservation None = new(false, 0, 0);
}

/// <summary>
/// "실제로 준비가 됐을 때만 측정 시작" 규칙(2026-11-24, 사용자 요청: 예전에는 조도만 처음 한 번 재고, 얼굴이 있는지는 보지 않았다).
///  ① 조도: 얼굴 원 안 평균 밝기(최근 0.5초)가 55~235 (예전과 같은 기준)
///  ② 얼굴: 원 안에 얼굴이 있고(두 눈 가운데가 중심에서 반지름의 절반 이내), 크기가 원에 맞음(두 눈 사이가 반지름의 0.3~1.3배)
///     얼굴이 원에 맞으면 원 아래 상자에 어깨·가슴이 들어온다(원과 상자는 같은 화면 배치로 붙어 있음). 가슴은 따로 찾지 않는다.
///  ③ 흔들림 방지: 최근 2번 연속 맞아야 준비 완료, 준비 완료 뒤에는 2번 연속 벗어나야 해제(한 번 놓쳤다고 버튼이 깜빡이지 않게).
/// 얼굴 찾기를 쓸 수 없는 휴대폰(검출기 오류)이면 예전처럼 조도만 본다.
/// </summary>
public sealed class PrepReadiness
{
    public const double LumaLow = 55, LumaHigh = 235;
    public const double MaxOffset = 0.5;
    public const double MinEyeRatio = 0.3, MaxEyeRatio = 1.3;
    const int Need = 2;

    readonly List<FaceObservation> recent = new();
    bool ready;

    public PrepState Last { get; private set; } = PrepState.Checking;

    /// <summary>얼굴 찾기 결과를 하나 넣는다(최근 몇 개만 기억)</summary>
    public void Add(FaceObservation face)
    {
        recent.Add(face);
        if (recent.Count > 4) recent.RemoveAt(0);
    }

    /// <summary>처음부터 다시(화면에 다시 들어왔을 때)</summary>
    public void Reset()
    {
        recent.Clear();
        ready = false;
        Last = PrepState.Checking;
    }

    /// <param name="luma">얼굴 원 안 최근 평균 밝기(아직 모르면 null)</param>
    /// <param name="faceCheckAvailable">얼굴 찾기를 쓸 수 있는지(false면 조도만 본다)</param>
    public PrepState Evaluate(double? luma, bool faceCheckAvailable)
    {
        Last = Decide(luma, faceCheckAvailable);
        return Last;
    }

    PrepState Decide(double? luma, bool faceCheckAvailable)
    {
        if (luma is not { } l) { ready = false; return PrepState.Checking; }
        if (l < LumaLow) { ready = false; return PrepState.Dark; }
        if (l > LumaHigh) { ready = false; return PrepState.Bright; }
        if (!faceCheckAvailable) { ready = true; return PrepState.Ready; }
        if (recent.Count == 0) return PrepState.Checking;

        var tail = recent.Skip(Math.Max(0, recent.Count - Need)).ToList();
        bool allOk = tail.Count == Need && tail.All(f => Problem(f) is null);
        bool allBad = tail.Count == Need && tail.All(f => Problem(f) is not null);
        if (allOk) ready = true;
        else if (allBad) ready = false;
        if (ready) return PrepState.Ready;

        // 아직 준비 전: 가장 최근에 벗어난 이유를 알려 준다(방금 맞췄으면 "확인 중")
        return Problem(recent[^1]) ?? PrepState.Checking;
    }

    /// <summary>얼굴 한 번의 문제(없으면 null)</summary>
    public static PrepState? Problem(FaceObservation f) =>
        !f.Found ? PrepState.NoFace
        : f.EyeRatio < MinEyeRatio ? PrepState.TooFar
        : f.EyeRatio > MaxEyeRatio ? PrepState.TooClose
        : f.Offset > MaxOffset ? PrepState.OffCenter
        : null;

    /// <summary>화면에 보여 줄 짧은 안내(제목, 설명)</summary>
    public static (string Title, string Body) Message(PrepState state) => state switch
    {
        PrepState.Ready => ("측정할 준비가 되었어요", "얼굴이 원 안에 있고 조명도 충분해요. 이 자세 그대로 측정을 시작해 주세요."),
        PrepState.Dark => ("조명이 어두워요", "얼굴 앞쪽을 밝게 해 주세요."),
        PrepState.Bright => ("빛이 너무 강해요", "역광이나 직사광을 피해 주세요."),
        PrepState.NoFace => ("얼굴이 보이지 않아요", "얼굴을 원 안에 맞추고 정면을 바라봐 주세요."),
        PrepState.OffCenter => ("얼굴을 원 가운데로 맞춰 주세요", "휴대폰이나 몸을 조금 옮겨 얼굴이 원 가운데에 오게 해 주세요."),
        PrepState.TooFar => ("조금 더 가까이 와 주세요", "얼굴이 원에 꽉 차도록 휴대폰을 조금 가까이 두세요."),
        PrepState.TooClose => ("조금 더 멀리 떨어져 주세요", "얼굴이 원 안에 들어오고 어깨·가슴이 아래 상자에 보이게 휴대폰을 조금 멀리 두세요."),
        _ => ("촬영 환경을 확인하고 있어요", "잠시 정면을 바라봐 주세요."),
    };
}

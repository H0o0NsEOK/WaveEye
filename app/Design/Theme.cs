namespace WaveEye.Design;

/// <summary>
/// 색상 토큰. 레이아웃·구성은 피그마 'WaveEye_UIUX_초안'을 따르고,
/// 강조색은 앱 아이콘(로고)의 파란색 계열에 맞췄다(2026-11-10, 청록 → 파랑).
///   로고 색: 로열 블루 #0743BD·#126CD6, 하늘색 #26ADE7, 시안 #3CC4D8, 아이콘 판 #E5F1FC
/// 토큰 이름(Teal, Mint 등)은 다른 화면 코드를 건드리지 않도록 예전 이름을 그대로 둔다.
/// 화면 코드에서는 HEX 값을 직접 쓰지 말고 이 토큰만 사용한다.
/// </summary>
public static class C
{
    public static readonly Color Bg = Color.FromArgb("#F5F8FA");          // 화면 배경
    public static readonly Color Surface = Colors.White;                   // 카드 배경
    public static readonly Color Ink = Color.FromArgb("#152D43");          // 제목·본문 강조
    public static readonly Color Body = Color.FromArgb("#617585");         // 보조 본문
    public static readonly Color Hint = Color.FromArgb("#8C9CA8");         // 비활성·힌트
    public static readonly Color Line = Color.FromArgb("#DFE8ED");         // 카드 테두리
    public static readonly Color Teal = Color.FromArgb("#1565D0");         // 주 색상(버튼·강조) · 로고 로열 블루. 흰 글자 대비 5.5:1
    public static readonly Color Mint = Color.FromArgb("#E8F1FC");         // 히어로·안내 카드 배경 · 연한 파랑(아이콘 판 색)
    public static readonly Color MintFigure = Color.FromArgb("#CCDDF5");   // 가이드 일러스트 인물
    public static readonly Color MintStroke = Color.FromArgb("#8AAEE0");
    public static readonly Color Chip = Color.FromArgb("#E2E9ED");         // 칩
    public static readonly Color Segment = Color.FromArgb("#E8EEF1");      // 세그먼트 배경
    public static readonly Color Disabled = Color.FromArgb("#E2E9ED");     // 비활성 버튼
    public static readonly Color DisabledText = Color.FromArgb("#9AA8B3");
    public static readonly Color AmberBg = Color.FromArgb("#FFF5E6");      // 주의 카드
    public static readonly Color AmberLine = Color.FromArgb("#F1DFC2");
    public static readonly Color Amber = Color.FromArgb("#9D641D");        // 주의 텍스트·아이콘
    public static readonly Color WarnFigureBg = Color.FromArgb("#EDF0F1");
    public static readonly Color WarnFigure = Color.FromArgb("#D7DEE2");
    public static readonly Color WarnFigureStroke = Color.FromArgb("#98A5AE");
    public static readonly Color Error = Color.FromArgb("#B54242");
    public static readonly Color ErrorBg = Color.FromArgb("#FBECEC");      // 위험 팝업 아이콘 배경
    public static readonly Color InfoBg = Color.FromArgb("#EDF3FA");       // 홈 안내 카드
    public static readonly Color RrBlue = Color.FromArgb("#0A6FB0");       // 호흡수 아이콘 · 로고 하늘색 계열(심박수 로열 블루와 구분)
    public static readonly Color HrLine = Color.FromArgb("#A7C2EE");       // 심박수 그래프 선
    public static readonly Color RrLine = Color.FromArgb("#A3D2E8");       // 호흡수 그래프 선
    public static readonly Color DarkBand = Color.FromArgb("#D91E2D3C");   // 카메라 하단 안내 띠(ARGB)
    public static readonly Color CameraGuide = Color.FromArgb("#5BC8EE");  // 카메라 가이드(정상) · 어두운 화면 위 하늘색
    public static readonly Color CameraGuideWarn = Color.FromArgb("#F2C37E");
    public static readonly Color Scrim = Color.FromArgb("#73152D43");      // 바텀시트 뒤 딤(ARGB)
}

/// <summary>여백 규칙(피그마: 좌우 24).</summary>
public static class Space
{
    public const double Side = 24;
}

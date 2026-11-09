namespace WaveEye.Design;

/// <summary>
/// 피그마 'WaveEye_UIUX_초안'에서 추출한 색상 토큰.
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
    public static readonly Color Teal = Color.FromArgb("#087F87");         // 주 색상(버튼·강조)
    public static readonly Color Mint = Color.FromArgb("#E7F4F3");         // 히어로·안내 카드 배경
    public static readonly Color MintFigure = Color.FromArgb("#C6E1E0");   // 가이드 일러스트 인물
    public static readonly Color MintStroke = Color.FromArgb("#7FB1B0");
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
    public static readonly Color InfoBg = Color.FromArgb("#EDF3FA");       // 홈 안내 카드
    public static readonly Color RrBlue = Color.FromArgb("#4F79A6");       // 호흡수 아이콘
    public static readonly Color HrLine = Color.FromArgb("#9ACBCC");       // 심박수 그래프 선
    public static readonly Color RrLine = Color.FromArgb("#B4C6D8");       // 호흡수 그래프 선
    public static readonly Color DarkBand = Color.FromArgb("#D91E2D3C");   // 카메라 하단 안내 띠(ARGB)
    public static readonly Color CameraGuide = Color.FromArgb("#5ED8CF");  // 카메라 가이드(정상)
    public static readonly Color CameraGuideWarn = Color.FromArgb("#F2C37E");
    public static readonly Color Scrim = Color.FromArgb("#73152D43");      // 바텀시트 뒤 딤(ARGB)
}

/// <summary>여백 규칙(피그마: 좌우 24).</summary>
public static class Space
{
    public const double Side = 24;
}

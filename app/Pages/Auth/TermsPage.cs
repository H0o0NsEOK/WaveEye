namespace WaveEye.Pages;

/// <summary>약관 '내용 보기'.</summary>
public sealed class TermsPage : WePage
{
    public TermsPage(string title, string body)
    {
        var content = Ui.V(16, Ui.Title(title, 22), Ui.Text(body, 14, C.Ink, false, 1.6));
        Content = Ui.Screen(Ui.TopBar("약관 보기", () => _ = Nav.Pop()), content, new ActionButton("확인").OnClick(() => _ = Nav.Pop()));
    }
}

/// <summary>
/// 약관·동의 문구. DB 요구사항 정의서의 consent_records(purpose, text_version)와 버전을 맞춰 관리한다.
/// 법무 검토 후 확정 문구로 교체할 것.
/// </summary>
public static class LegalTexts
{
    // 문구를 바꾸면 버전도 올린다(동의 기록 consent_records.text_version에 남아, 누가 어느 문구에 동의했는지 구분된다).
    // 2026-11-16: 휴대폰 분석 기준으로 개인정보 동의 문구 변경(영상은 휴대폰 안에서만 사용, 서버 분석은 별도 동의)
    // 2026-11-19: 연령대·성별이 휴대폰에만 저장된다는 것을 명시. 수집 범위가 늘지 않아 문구 버전은 그대로 둠(사용자 결정)
    public const string TextVersion = "2026-11-16";
    public const string ServiceTermsTitle = "서비스 이용약관";
    public const string ServiceTerms =
        "1. 목적\nWaveEye는 스마트폰 전면 카메라 영상으로 심박수와 호흡수를 추정해 일상 건강 관리를 돕는 웰니스 서비스입니다.\n\n" +
        "2. 서비스의 성격\n제공되는 수치는 건강 참고용 추정값이며 의료 진단, 치료, 응급 판단을 대신하지 않습니다. 측정 품질이 낮은 구간은 수치 대신 판단 보류로 안내합니다.\n\n" +
        "3. 이용자의 의무\n측정 시 안내된 촬영 환경(밝은 조명, 정면 자세, 적은 움직임)을 지켜 주세요. 타인의 얼굴을 동의 없이 촬영해서는 안 됩니다.\n\n" +
        "4. 서비스 변경 및 중단\n서비스 개선을 위해 기능이 변경될 수 있으며, 중요한 변경은 공지사항으로 안내합니다.";
    public const string PrivacyTitle = "개인정보 수집·이용 동의";
    public const string Privacy =
        "1. 수집 항목\n이메일, 측정 일시, 측정 결과(심박수·호흡수 추정값, 유효 측정 비율), 측정 정보(측정 길이, 촬영 프레임 수), 기기 정보(운영체제, 기종, 앱 버전), 선택 입력 정보(연령대, 성별: 휴대폰에만 저장)\n\n" +
        "2. 이용 목적\n심박수·호흡수 추정, 측정 기록 제공, 서비스 품질 개선\n\n" +
        "3. 영상 처리\n측정 영상은 휴대폰 안에서 심박수·호흡수 계산에만 사용하며, 저장하거나 서버로 보내지 않습니다. 서버에는 계산된 결과만 저장됩니다.\n" +
        "개발·검증용 서버 분석 기능을 쓸 때만 별도 동의를 받아 영상을 서버에 올리며, 분석이 끝나면 원본 영상을 바로 삭제합니다.\n\n" +
        "4. 보유 기간\n측정 기록은 사용자가 삭제하거나 회원 탈퇴할 때까지 보관합니다. 회원 탈퇴 시 계정, 동의 이력, 측정 기록을 지체 없이 삭제하며, 자동 백업도 7일 이내에 함께 만료됩니다.\n\n" +
        "5. 동의 거부 권리\n동의를 거부할 수 있으나, 거부 시 회원가입과 측정 서비스 이용이 제한됩니다. 서버 분석용 영상 업로드 동의는 거부해도 일반 측정은 이용할 수 있습니다.";
}

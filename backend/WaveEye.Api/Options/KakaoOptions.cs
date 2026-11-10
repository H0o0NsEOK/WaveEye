namespace WaveEye.Api.Options;

/// "Kakao" 설정 섹션. AdminKey는 비밀값이라 appsettings.json에 넣지 않고
/// user-secrets(Kakao:AdminKey) 또는 환경 변수(Kakao__AdminKey)로만 넣는다.
public class KakaoOptions
{
    public const string SectionName = "Kakao";

    /// 카카오 어드민 키. 비어 있으면 연결 끊기를 건너뛴다. 로그에 절대 남기지 않는다.
    public string AdminKey { get; set; } = string.Empty;
}
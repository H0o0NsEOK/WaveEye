namespace WaveEye.Services;

/// <summary>
/// 앱 오류·상태 기록. 안드로이드 로그(logcat)에 태그 "WaveEye"로 남긴다.
/// 예전에는 Debug.WriteLine을 썼는데, 이것은 배포용(Release) 빌드에서 컴파일 단계에 지워져
/// 시연판에서 저장·삭제 실패 같은 오류 원인을 볼 수 없었다(2026-11-19 점검에서 발견).
/// 확인: adb logcat -s WaveEye
/// 토큰·비밀번호·이메일은 절대 넣지 않는다. 오류 코드·한국어 안내 문구·예외 내용·숫자만 남긴다
/// (앱의 ApiException 메시지는 고정 문구이고, 토큰은 요청 헤더에만 있어 예외 내용에 들어가지 않는다).
/// </summary>
public static class AppLog
{
    const string Tag = "WaveEye";

    /// <summary>상태 기록(카메라 연결, 영상 크기 등)</summary>
    public static void Info(string message) => global::Android.Util.Log.Info(Tag, message);

    /// <summary>실패 기록(저장 실패, 카메라 시작 실패 등). 예외는 메시지에 넣어서 넘긴다</summary>
    public static void Warn(string message) => global::Android.Util.Log.Warn(Tag, message);
}

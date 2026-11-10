using Android.App;
using Android.Content;
using Android.Content.PM;

namespace WaveEye;

/// <summary>
/// 카카오 로그인을 마치고 waveeye://auth-callback 으로 돌아왔을 때 결과를 앱(WebAuthenticator)에 넘겨주는 화면.
/// 주소는 SupabaseAuth.KakaoCallbackUri, Supabase 대시보드의 Redirect URLs와 같아야 한다.
/// </summary>
[Activity(NoHistory = true, LaunchMode = LaunchMode.SingleTop, Exported = true)]
[IntentFilter(new[] { Intent.ActionView },
    Categories = new[] { Intent.CategoryDefault, Intent.CategoryBrowsable },
    DataScheme = "waveeye", DataHost = "auth-callback")]
public class AuthCallbackActivity : Microsoft.Maui.Authentication.WebAuthenticatorCallbackActivity
{
}

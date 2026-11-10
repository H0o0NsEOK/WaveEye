# 카카오 로그인 설정 (팀 공용 체크리스트)

앱은 Supabase Auth의 Kakao provider를 사용합니다. 백엔드·DB 변경은 없습니다.

## Kakao Developers 콘솔
- [ ] 앱 설정 → 앱 → 플랫폼 키 → REST API 키 복사 (Supabase Client ID)
- [ ] REST API 키 편집 → 카카오 로그인 Redirect URI: `https://zmxggaqtbqensvzjoflm.supabase.co/auth/v1/callback`
- [ ] REST API 키 편집 → 카카오 로그인 Client Secret 코드 복사 + 활성화 (Supabase Client Secret)
- [ ] 카카오 로그인 → 사용 설정 → 상태 ON
- [ ] 동의항목: 닉네임 필수, 카카오계정(이메일) 필수 + "카카오계정으로 정보 수집 후 제공", 프로필 사진 선택 동의 (KOE205 방지)

## Supabase 대시보드
- [ ] Authentication → Sign In / Providers → Kakao: Enabled ON, Client ID, Client Secret 입력
- [ ] Allow users without an email: OFF 유지 (이메일 필수 동의라 불필요)
- [ ] Authentication → URL Configuration → Redirect URLs에 `waveeye://auth-callback` 추가

## 앱 구조
- 로그인: `Services/SupabaseAuth.cs` → `SignInWithKakaoAsync()`
- 흐름: `Pages/Auth/KakaoLogin.cs` (동의 기록 없으면 약관 동의 화면)
- 약관 동의 화면: `Pages/Auth/ConsentPage.cs` (화면 ID 제안: auth_terms_01)
- 앱 복귀: `Platforms/Android/AuthCallbackActivity.cs` (주소 `waveeye://auth-callback`)
- 카카오 닉네임은 기기에만 저장(마이페이지 표시용). DB `user_profiles.display_name`에는 쓰지 않음.

## 자주 나는 오류
| 코드 | 원인 |
|---|---|
| KOE004 | 카카오 로그인 사용 설정이 OFF |
| KOE006 | Redirect URI가 Supabase Callback URL과 다름 |
| KOE205 | 콘솔에서 설정하지 않은 동의항목을 요청함 → 오류 화면에 표시된 항목을 동의항목에서 켜기 |

using Dapper;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;
using WaveEye.Api.Background;
using WaveEye.Api.Clients;
using WaveEye.Api.Errors;
using WaveEye.Api.Options;
using WaveEye.Api.RateLimiting;
using WaveEye.Api.Repositories;
using WaveEye.Api.Services;

var builder = WebApplication.CreateBuilder(args);

// ── DB 연결 ──────────────────────────────────────────────
// 연결 문자열은 비밀값이므로 appsettings.json이 아니라 user-secrets(개발)나 환경 변수(배포)에서 읽는다.
var connectionString = builder.Configuration.GetConnectionString("Supabase");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "ConnectionStrings:Supabase 설정이 비어 있습니다. backend/WaveEye.Api 폴더에서 " +
        "dotnet user-secrets set \"ConnectionStrings:Supabase\" \"<연결 문자열>\" 로 입력하세요.");
}

// NpgsqlDataSource를 앱 전체에서 하나만 만들어 공유한다(연결 풀 관리 포함).
builder.Services.AddNpgsqlDataSource(connectionString);

// DB 컬럼(snake_case, measurement_id)과 C# 속성(PascalCase, MeasurementId)을 자동으로 짝짓는다.
DefaultTypeMap.MatchNamesWithUnderscores = true;

// ── 설정값 ──────────────────────────────────────────────
builder.Services.Configure<SupabaseOptions>(
    builder.Configuration.GetSection(SupabaseOptions.SectionName));
builder.Services.Configure<MeasurementOptions>(
    builder.Configuration.GetSection(MeasurementOptions.SectionName));
builder.Services.Configure<CleanupOptions>(
    builder.Configuration.GetSection(CleanupOptions.SectionName));
builder.Services.Configure<KakaoOptions>(
    builder.Configuration.GetSection(KakaoOptions.SectionName));
builder.Services.Configure<AdminOptions>(
    builder.Configuration.GetSection(AdminOptions.SectionName));
builder.Services.Configure<DeviceAnalysisOptions>(
    builder.Configuration.GetSection(DeviceAnalysisOptions.SectionName));
builder.Services.Configure<PublicDataOptions>(
    builder.Configuration.GetSection(PublicDataOptions.SectionName));
builder.Services.Configure<AnthropicOptions>(
    builder.Configuration.GetSection(AnthropicOptions.SectionName));
builder.Services.Configure<AiReportOptions>(
    builder.Configuration.GetSection(AiReportOptions.SectionName));

// 요청 횟수 제한(로그인 사용자별·IP별 1분 한도, 넘으면 429). 설정은 appsettings.json "RateLimit"
var rateLimitOptions = builder.Configuration.GetSection(RateLimitOptions.SectionName).Get<RateLimitOptions>() ?? new RateLimitOptions();
builder.Services.AddWaveEyeRateLimiter(rateLimitOptions);

var supabaseUrl = builder.Configuration[$"{SupabaseOptions.SectionName}:Url"];
if (string.IsNullOrWhiteSpace(supabaseUrl))
{
    throw new InvalidOperationException("Supabase:Url 설정이 비어 있습니다. appsettings.json에 프로젝트 URL을 넣으세요.");
}

// ── 인증: Supabase Auth가 발급한 JWT(access token) 검증 ─────────
// Supabase Auth 주소. 토큰의 iss(발급자) 값과 같아야 한다.
var supabaseAuthUrl = $"{supabaseUrl.TrimEnd('/')}/auth/v1";

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        // Authority를 지정하면 {Authority}/.well-known/openid-configuration에서
        // 공개 키(JWKS) 주소를 찾아 자동으로 받아오고, 키가 바뀌면 다시 받아온다.
        options.Authority = supabaseAuthUrl;

        // 토큰의 claim 이름("sub", "role" 등)을 .NET 고유 이름으로 바꾸지 않고 그대로 쓴다.
        options.MapInboundClaims = false;

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = supabaseAuthUrl,
            ValidAudience = "authenticated", // 로그인한 사용자 토큰의 aud 값
            NameClaimType = "sub",
            RoleClaimType = "role",
        };
    });

builder.Services.AddAuthorization(options =>
{
    // 기본값을 "로그인 필수"로 둔다. 로그인 없이 열어야 하는 API에만 [AllowAnonymous]를 붙인다.
    // (반대로 하면 [Authorize]를 깜빡한 API가 그대로 공개된다.)
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});

// ── 우리 코드 등록 ───────────────────────────────────────
// AddScoped: HTTP 요청 1건마다 새 객체를 만들어 쓰고 버린다.
builder.Services.AddScoped<HealthRepository>();
builder.Services.AddScoped<ConsentRepository>();
builder.Services.AddScoped<ConsentService>();
builder.Services.AddScoped<MeasurementRepository>();
builder.Services.AddScoped<ModelVersionRepository>();
builder.Services.AddScoped<AnalysisResultRepository>();
builder.Services.AddScoped<VideoCleanupRepository>();
builder.Services.AddScoped<AccountRepository>();
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<OpsOverviewRepository>();
builder.Services.AddScoped<AdminService>();

// Supabase 관리 API(Storage·Auth) 호출용 HttpClient (AddHttpClient: 연결을 재사용하도록 HttpClient를 관리해 준다)
builder.Services.AddHttpClient<SupabaseStorageClient>();
builder.Services.AddHttpClient<SupabaseAuthAdminClient>();
// 카카오 연결 끊기(회원 탈퇴 시) 호출용
builder.Services.AddHttpClient<KakaoUnlinkClient>();
// 주변 병원·약국 찾기(공공데이터포털). 이 API는 인증키·좌표를 주소 뒤에 붙여야 해서, .NET이 호출 주소를 로그에 남기지 않도록
// 이 HttpClient의 로그 기록을 끈다(RemoveAllLoggers). 끄지 않으면 인증키와 사용자 위치가 서버 로그에 남을 수 있다.
builder.Services.AddHttpClient<MedicalPlacesClient>((sp, client) =>
        client.Timeout = TimeSpan.FromSeconds(Math.Max(1, sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<PublicDataOptions>>().Value.TimeoutSeconds)))
    .RemoveAllLoggers();
builder.Services.AddMemoryCache();                     // 주변 찾기 결과를 5분 동안 메모리에 둔다(DB에는 저장하지 않음)
builder.Services.AddSingleton(TimeProvider.System);    // 지금 시각(테스트에서는 정해진 시각으로 바꿔 끼운다)
builder.Services.AddScoped<PlacesService>();
// AI 리포트 해설(Claude API). Claude 클라이언트는 연결을 재사용하도록 하나만 만든다(싱글턴). 키는 Anthropic:ApiKey(서버에만)
builder.Services.AddSingleton<IAiSummaryModel, ClaudeSummaryClient>();
builder.Services.AddScoped<AiReportRepository>();
builder.Services.AddScoped<AiReportService>();

// 오늘의 건강 상식: 서버 시작 때 Data/health_tips.json을 한 번 읽어 두고 계속 쓴다(싱글턴)
builder.Services.AddSingleton<HealthTipService>();

// 영상 삭제·정리 백그라운드 작업 (서버가 켜져 있는 동안 주기적으로 실행)
builder.Services.AddHostedService<VideoCleanupWorker>();
builder.Services.AddScoped<MeasurementService>();

// 오류 응답을 표준 형식(ProblemDetails)으로 통일하고, 서비스에서 던진 ApiException을 응답으로 바꾼다.
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();

// ── 배포 환경(프록시 뒤) 대응 ─────────────────────────────
// Render 같은 배포 서비스는 앞단(프록시)에서 HTTPS를 받고, 우리 서버에는 HTTP로 넘겨준다.
// 원래 주소·방식은 X-Forwarded-For / X-Forwarded-Proto 헤더에 담겨 오는데, 이것을 읽어야
// "원래 HTTPS 요청이었다"는 걸 알고 UseHttpsRedirection이 엉뚱한 리디렉션을 하지 않는다.
// 프록시 IP는 서비스마다 달라 미리 알 수 없으므로 허용 목록을 비운다(로컬 개발에는 영향 없음).
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddControllers();
builder.Services.AddOpenApi();

var app = builder.Build();

// 건강 상식 파일을 지금 읽어 검사한다 → 파일이 잘못됐으면 첫 요청이 아니라 서버 시작에서 바로 멈춘다
app.Services.GetRequiredService<HealthTipService>();

// 프록시가 넘겨준 원래 요청 정보(HTTPS 여부, 클라이언트 IP)를 가장 먼저 반영한다.
app.UseForwardedHeaders();

// 가장 먼저 등록해야 뒤쪽(컨트롤러 등)에서 난 예외를 모두 잡을 수 있다.
app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

app.UseHttpsRedirection();

// ── 운영 현황 화면 (wwwroot/admin/ 의 HTML·CSS·JS 파일) ─────────────
// 정적 파일: 서버가 계산하지 않고 파일 그대로 내려주는 것. 인증 확인(UseAuthorization)보다 앞에 두어
// 로그인 화면은 누구나 열 수 있게 한다. 화면에는 데이터가 없고, 숫자는 /admin/overview가 관리자 토큰을 확인한 뒤에만 준다.
// 보안 헤더: 이 화면은 우리 서버의 스크립트만 실행하고(CSP), 우리 서버와 Supabase(로그인)에만 접속할 수 있으며,
// 다른 사이트 안에 끼워 넣을 수 없다(frame-ancestors). 고친 화면이 바로 보이도록 매번 새 파일인지 확인하게 한다(no-cache).
var adminPageCsp =
    $"default-src 'self'; connect-src 'self' {new Uri(supabaseUrl).GetLeftPart(UriPartial.Authority)}; " +
    "frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
app.UseDefaultFiles(); // 폴더 주소(/admin/)로 오면 그 안의 index.html을 보여 준다
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context =>
    {
        var headers = context.Context.Response.Headers;
        headers.ContentSecurityPolicy = adminPageCsp;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        headers.CacheControl = "no-cache";
    },
});

app.UseAuthentication(); // 요청의 토큰을 읽어 "누구인지" 확인
app.UseRateLimiter();    // 요청 횟수 제한 — 인증 뒤에 두어야 로그인 사용자를 사용자 ID별로 셀 수 있다
app.UseAuthorization();  // 그 사람이 이 API를 써도 되는지 확인

app.MapControllers();

app.Run();

using Dapper;
using WaveEye.Api.Options;
using WaveEye.Api.Repositories;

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
// Storage·Auth 관리 API용 (다음 단계에서 사용)
builder.Services.Configure<SupabaseOptions>(
    builder.Configuration.GetSection(SupabaseOptions.SectionName));

// ── 우리 코드 등록 ───────────────────────────────────────
builder.Services.AddScoped<HealthRepository>();

builder.Services.AddControllers();
builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.UseAuthorization();

app.MapControllers();

app.Run();

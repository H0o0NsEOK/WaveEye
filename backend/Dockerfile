# ------------------------------------------------------------------
# WaveEye 백엔드 Docker 이미지 (배포용)
#
# Docker: 프로그램과 실행에 필요한 것(.NET 런타임 등)을 하나의 "이미지"로 묶는 도구.
# 배포 서비스(Render 등)가 이 파일을 읽어 이미지를 만들고 실행한다.
#
# 2단계로 만든다(multi-stage):
#   1) build : .NET SDK(크고 무거움)로 코드를 컴파일
#   2) final : 실행에 필요한 런타임(가벼움)만 담은 이미지에 결과물만 복사
#
# 비밀값(연결 문자열, service_role 키)은 이미지에 넣지 않는다. 배포 서비스의 환경 변수로 넣는다:
#   ConnectionStrings__Supabase, Supabase__ServiceRoleKey
#
# 로컬에서 직접 빌드할 때 (backend 폴더에서):
#   docker build -t waveeye-api .
#   docker run -p 8080:8080 -e ConnectionStrings__Supabase="..." waveeye-api
# ------------------------------------------------------------------

# 1) 빌드 단계
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# 패키지 목록(csproj)만 먼저 복사해 복원 → 코드만 바뀌었을 때 복원 단계를 다시 하지 않아 빌드가 빠르다.
COPY WaveEye.Api/WaveEye.Api.csproj WaveEye.Api/
RUN dotnet restore WaveEye.Api/WaveEye.Api.csproj

COPY WaveEye.Api/ WaveEye.Api/
RUN dotnet publish WaveEye.Api/WaveEye.Api.csproj -c Release -o /app/publish --no-restore

# 2) 실행 단계
# (chiseled 같은 초경량 이미지는 시간대 데이터가 없어 날짜별 평균의 Asia/Seoul 확인이 실패할 수 있어 기본 이미지를 쓴다)
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_ENVIRONMENT=Production
# 이미지에 포함된 기본 사용자(root 아님)로 실행 → 서버가 뚫려도 피해를 줄인다.
USER $APP_UID

# 배포 서비스는 보통 PORT 환경 변수로 "이 포트로 열어라"를 알려준다(Render 기본 10000).
# 없으면 8080. ASPNETCORE_HTTP_PORTS로 ASP.NET Core가 열 포트를 정한다.
EXPOSE 8080
CMD ["sh", "-c", "ASPNETCORE_HTTP_PORTS=${PORT:-8080} exec dotnet WaveEye.Api.dll"]

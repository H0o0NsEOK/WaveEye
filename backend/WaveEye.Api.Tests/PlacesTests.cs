using System.Net;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using WaveEye.Api.Clients;
using WaveEye.Api.Errors;
using WaveEye.Api.Models.Dtos;
using WaveEye.Api.Options;
using WaveEye.Api.Services;

namespace WaveEye.Api.Tests;

/// <summary>
/// 주변 병원·약국 찾기(POST /places/nearby). 공공 API는 가짜(오늘 실제로 받은 응답과 같은 모양의 XML)로 바꿔 끼우고,
/// 지금 시각도 정해서 영업 중 계산을 확인한다. 실제 공공 API·DB에는 가지 않는다.
/// </summary>
public class PlacesTests
{
    private const string Key = "test+key/with=special";

    // 2026-11-19 서울시청 좌표로 받은 약국 응답과 같은 모양(가까운 순, 거리 km, 오늘 운영 시간)
    private const string PharmacyXml = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <response><header><resultCode>00</resultCode><resultMsg>NORMAL SERVICE.</resultMsg></header>
        <body><items>
        <item><cnt>7672</cnt><distance>0.14</distance><dutyAddr>서울특별시 중구 남대문로9길 51</dutyAddr><dutyDiv>H</dutyDiv><dutyDivName>약국</dutyDivName>
          <dutyName>늦게까지약국</dutyName><dutyTel1>02-0000-0002</dutyTel1><endTime>2600</endTime><hpid>C0000002</hpid>
          <latitude>37.5660</latitude><longitude>126.9800</longitude><startTime>1800</startTime></item>
        <item><cnt>7672</cnt><distance>0.12</distance><dutyAddr>서울특별시 중구 무교로 15</dutyAddr><dutyDiv>H</dutyDiv><dutyDivName>약국</dutyDivName>
          <dutyName>청실약국</dutyName><dutyTel1>02-3789-6953</dutyTel1><endTime>1900</endTime><hpid>C1110693</hpid>
          <latitude>37.5672818668855</latitude><longitude>126.978921749794</longitude><startTime>0900</startTime></item>
        <item><cnt>7672</cnt><distance>0.30</distance><dutyAddr>서울특별시 중구 어딘가</dutyAddr><dutyDivName>약국</dutyDivName>
          <dutyName>시간없는약국</dutyName><hpid>C0000003</hpid><latitude>37.5690</latitude><longitude>126.9790</longitude></item>
        <item><cnt>7672</cnt><distance>0.05</distance><dutyAddr>좌표 없음</dutyAddr><dutyDivName>약국</dutyDivName>
          <dutyName>좌표없는약국</dutyName><hpid>C0000004</hpid><startTime>0900</startTime><endTime>1800</endTime></item>
        </items><numOfRows>20</numOfRows><pageNo>1</pageNo><totalCount>7672</totalCount></body></response>
        """;

    private const string KeyErrorXml = """
        <OpenAPI_ServiceResponse><cmmMsgHeader><errMsg>SERVICE ERROR</errMsg><returnAuthMsg>SERVICE_KEY_IS_NOT_REGISTERED_ERROR</returnAuthMsg><returnReasonCode>30</returnReasonCode></cmmMsgHeader></OpenAPI_ServiceResponse>
        """;

    /// <summary>정해진 응답을 돌려주고, 받은 요청 주소를 기록하는 가짜 HTTP 처리기</summary>
    private sealed class FakeHandler(string body, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    /// <summary>항상 같은 시각을 돌려주는 시계</summary>
    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }

    private static readonly DateTimeOffset KoreaAfternoon = new(2026, 11, 19, 15, 40, 0, TimeSpan.FromHours(9));   // 목요일 15:40

    private static (PlacesService Service, FakeHandler Handler) Create(string body, string key = Key, DateTimeOffset? now = null, HttpStatusCode status = HttpStatusCode.OK, string kakaoJsKey = "kakao-js-key")
    {
        var options = Microsoft.Extensions.Options.Options.Create(new PublicDataOptions { ServiceKey = key, MaxResults = 20, CacheMinutes = 5 });
        var handler = new FakeHandler(body, status);
        var client = new MedicalPlacesClient(new HttpClient(handler), options);
        var kakao = Microsoft.Extensions.Options.Options.Create(new KakaoOptions { JavaScriptKey = kakaoJsKey });
        var service = new PlacesService(client, new MemoryCache(new MemoryCacheOptions()), options, kakao,
            new FixedTime(now ?? KoreaAfternoon), NullLogger<PlacesService>.Instance);
        return (service, handler);
    }

    private static NearbyPlacesRequest Req(string? type = "pharmacy", double? lat = 37.5665, double? lon = 126.9780, bool openNow = false) =>
        new() { Type = type, Latitude = lat, Longitude = lon, OpenNow = openNow };

    [Fact]
    public async Task 가까운_순으로_돌려주고_오늘_운영_시간으로_영업_중을_계산한다()
    {
        var (service, _) = Create(PharmacyXml);
        var res = await service.FindNearbyAsync(Req(), CancellationToken.None);

        Assert.Equal("pharmacy", res.Type);
        Assert.Equal(PlacesService.Source, res.Source);
        Assert.Equal(["청실약국", "늦게까지약국", "시간없는약국"], res.Items.Select(p => p.Name).ToArray());   // 거리 다시 계산 후 정렬, 좌표 없는 곳은 뺌

        var first = res.Items[0];
        Assert.Equal("C1110693", first.Id);
        Assert.Equal("02-3789-6953", first.Phone);
        Assert.InRange(first.DistanceKm, 0.10, 0.14);   // 서울시청에서 약 120m
        Assert.Equal("09:00~19:00", first.TodayHours);
        Assert.Equal("OPEN", first.OpenStatus);       // 15:40

        Assert.Equal("18:00~02:00", res.Items[1].TodayHours);   // 2600 = 다음 날 02:00
        Assert.Equal("CLOSED", res.Items[1].OpenStatus);
        Assert.Null(res.Items[2].TodayHours);
        Assert.Equal("UNKNOWN", res.Items[2].OpenStatus);
        Assert.Equal(TimeSpan.FromHours(9), res.CheckedAt.Offset);   // 한국 시간으로 돌려준다
    }

    [Fact]
    public async Task 지금_영업_중만_고르면_영업_중인_곳만_남는다()
    {
        var (service, _) = Create(PharmacyXml, now: new DateTimeOffset(2026, 11, 19, 23, 30, 0, TimeSpan.FromHours(9)));
        var res = await service.FindNearbyAsync(Req(openNow: true), CancellationToken.None);
        Assert.Equal(["늦게까지약국"], res.Items.Select(p => p.Name).ToArray());
    }

    [Fact]
    public async Task 응급실은_외래_시간을_보여_주지_않고_항상_운영으로_표시한다()
    {
        var (service, _) = Create(PharmacyXml);
        var res = await service.FindNearbyAsync(Req("EMERGENCY"), CancellationToken.None);   // 대소문자 구분 없음
        Assert.Equal("emergency", res.Type);
        Assert.All(res.Items, p => { Assert.Equal("ALWAYS", p.OpenStatus); Assert.Null(p.TodayHours); });
    }

    [Fact]
    public async Task 공공_API에는_반올림한_좌표와_인코딩한_키를_보내고_5분_동안은_다시_부르지_않는다()
    {
        var (service, handler) = Create(PharmacyXml);
        await service.FindNearbyAsync(Req(lat: 37.566535, lon: 126.977969), CancellationToken.None);
        await service.FindNearbyAsync(Req(lat: 37.566712, lon: 126.978222), CancellationToken.None);   // 같은 동네(반올림하면 같음)

        var uri = Assert.Single(handler.Requests);
        string q = uri.Query;
        Assert.Contains("WGS84_LAT=37.567000", q);
        Assert.Contains("WGS84_LON=126.978000", q);
        Assert.Contains("numOfRows=20", q);
        Assert.Contains("serviceKey=test%2Bkey%2Fwith%3Dspecial", uri.AbsoluteUri);   // Decoding 키를 한 번 인코딩
        Assert.Contains("ErmctInsttInfoInqireService/getParmacyLcinfoInqire", uri.AbsolutePath);
    }

    [Fact]
    public async Task 종류가_다르면_따로_부른다()
    {
        var (service, handler) = Create(PharmacyXml);
        await service.FindNearbyAsync(Req("pharmacy"), CancellationToken.None);
        await service.FindNearbyAsync(Req("hospital"), CancellationToken.None);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("HsptlAsembySearchService/getHsptlMdcncLcinfoInqire", handler.Requests[1].AbsolutePath);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("CLINIC")]
    public async Task 종류가_잘못되면_INVALID_PLACE_TYPE(string? type)
    {
        var (service, handler) = Create(PharmacyXml);
        var ex = await Assert.ThrowsAsync<ApiException>(() => service.FindNearbyAsync(Req(type), CancellationToken.None));
        Assert.Equal("INVALID_PLACE_TYPE", ex.Code);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(null, 126.978)]
    [InlineData(37.5, null)]
    [InlineData(35.68, 139.69)]    // 도쿄
    [InlineData(0.0, 0.0)]
    [InlineData(double.NaN, 126.978)]
    public async Task 좌표가_없거나_한국_밖이면_INVALID_LOCATION(double? lat, double? lon)
    {
        var (service, handler) = Create(PharmacyXml);
        var ex = await Assert.ThrowsAsync<ApiException>(() => service.FindNearbyAsync(Req(lat: lat, lon: lon), CancellationToken.None));
        Assert.Equal("INVALID_LOCATION", ex.Code);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task 서버에_공공데이터_키가_없으면_503_PLACES_NOT_CONFIGURED()
    {
        var (service, handler) = Create(PharmacyXml, key: "");
        var ex = await Assert.ThrowsAsync<ApiException>(() => service.FindNearbyAsync(Req(), CancellationToken.None));
        Assert.Equal(503, ex.StatusCode);
        Assert.Equal("PLACES_NOT_CONFIGURED", ex.Code);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public void 지도_설정은_카카오_JavaScript_키를_주고_없으면_PLACES_NOT_CONFIGURED()
    {
        Assert.Equal("kakao-js-key", Create(PharmacyXml).Service.GetConfig().KakaoJavaScriptKey);
        var ex = Assert.Throws<ApiException>(() => Create(PharmacyXml, kakaoJsKey: " ").Service.GetConfig());
        Assert.Equal(503, ex.StatusCode);
        Assert.Equal("PLACES_NOT_CONFIGURED", ex.Code);
    }

    [Fact]
    public async Task 공공_API가_키_오류를_주면_503이고_실패는_캐시하지_않는다()
    {
        var (service, handler) = Create(KeyErrorXml);
        var ex = await Assert.ThrowsAsync<ApiException>(() => service.FindNearbyAsync(Req(), CancellationToken.None));
        Assert.Equal("PLACES_UNAVAILABLE", ex.Code);
        await Assert.ThrowsAsync<ApiException>(() => service.FindNearbyAsync(Req(), CancellationToken.None));
        Assert.Equal(2, handler.Requests.Count);   // 실패는 저장하지 않으므로 다시 시도
    }

    [Fact]
    public async Task 공공_API가_HTTP_오류를_주면_503()
    {
        var (service, _) = Create("server error", status: HttpStatusCode.InternalServerError);
        var ex = await Assert.ThrowsAsync<ApiException>(() => service.FindNearbyAsync(Req(), CancellationToken.None));
        Assert.Equal("PLACES_UNAVAILABLE", ex.Code);
    }

    [Fact]
    public void 응답_XML의_오류_코드를_읽는다()
    {
        var ex = Assert.Throws<PublicDataException>(() => MedicalPlacesClient.Parse(KeyErrorXml));
        Assert.Equal("30", ex.ReasonCode);
        Assert.Empty(MedicalPlacesClient.Parse("<response><header><resultCode>00</resultCode></header><body><items/></body></response>"));
        Assert.Throws<PublicDataException>(() => MedicalPlacesClient.Parse("not xml"));
    }

    [Theory]
    [InlineData(540, 1140, 539, "CLOSED")]   // 09:00~19:00, 08:59
    [InlineData(540, 1140, 540, "OPEN")]     // 09:00
    [InlineData(540, 1140, 1140, "CLOSED")]  // 19:00 (끝 시각은 닫힘)
    [InlineData(1080, 1560, 1439, "OPEN")]   // 18:00~26:00, 23:59
    [InlineData(1080, 1560, 90, "OPEN")]     // 18:00~26:00, 01:30
    [InlineData(1080, 1560, 120, "CLOSED")]  // 18:00~26:00, 02:00
    [InlineData(1080, 120, 60, "OPEN")]      // 18:00~02:00(자정 넘김), 01:00
    [InlineData(1080, 120, 600, "CLOSED")]   // 10:00
    [InlineData(0, 1440, 720, "OPEN")]       // 00:00~24:00
    [InlineData(540, 540, 600, "UNKNOWN")]   // 시작=끝
    public void 영업_중_계산(int start, int end, int now, string expected)
    {
        Assert.Equal(expected, PlacesService.OpenStatus(start, end, now));
    }

    [Theory]
    [InlineData("0930", 570)]
    [InlineData("2400", 1440)]
    [InlineData("2600", 1560)]
    [InlineData("0960", null)]
    [InlineData("930", null)]
    [InlineData("ab00", null)]
    [InlineData(null, null)]
    public void 운영_시간_문자열_읽기(string? value, int? expected)
    {
        Assert.Equal(expected, PlacesService.ParseHhmm(value));
    }

    [Fact]
    public void 공공_API_HttpClient는_로그_기록을_끈다()
    {
        // 인증키·좌표가 주소에 들어가므로, .NET 기본 HttpClient 로그가 서버 로그에 주소를 남기지 않게 해야 한다
        var program = TestHelpers.ReadBackendFile("WaveEye.Api/Program.cs");
        int at = program.IndexOf("AddHttpClient<MedicalPlacesClient>", StringComparison.Ordinal);
        Assert.True(at >= 0);
        int end = program.IndexOf(';', at);
        Assert.Contains(".RemoveAllLoggers()", program[at..end]);
    }

    [Fact]
    public void 설정은_20곳_5분이고_키는_appsettings에_넣지_않는다()
    {
        var options = TestHelpers.LoadOptions<PublicDataOptions>(PublicDataOptions.SectionName);
        Assert.Equal(20, options.MaxResults);
        Assert.Equal(5, options.CacheMinutes);
        Assert.Equal("", options.ServiceKey);
        Assert.Equal("", TestHelpers.LoadOptions<KakaoOptions>(KakaoOptions.SectionName).JavaScriptKey);
    }

    [Fact]
    public void 응답_모양이_앱의_PlaceItem과_같다()
    {
        // 앱(app/Services/Places.cs)이 같은 이름으로 읽는다. 한쪽만 바꾸면 지도 탭이 깨진다
        var names = typeof(PlaceResponse).GetProperties().Select(p => p.Name).ToHashSet();
        foreach (var n in new[] { "Id", "Name", "Kind", "Address", "Phone", "Latitude", "Longitude", "DistanceKm", "OpenStatus", "TodayHours" })
            Assert.Contains(n, names);
        Assert.Contains("Items", typeof(NearbyPlacesResponse).GetProperties().Select(p => p.Name));
    }
}

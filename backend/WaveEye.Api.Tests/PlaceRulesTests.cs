using WaveEye.Api.Options;
using WaveEye.Api.Services;

namespace WaveEye.Api.Tests;

/// <summary>
/// 주변 병원·약국·응급실 찾기(GET /places/nearby)의 계산 부분: 공공데이터 응답 읽기, 영업 중 판단, 거리, 설정값.
/// 실제 공공데이터 서버는 부르지 않는다(키·네트워크 없이 확인).
/// </summary>
public class PlaceRulesTests
{
    // 국립중앙의료원 위치 기준 목록 응답과 같은 모양(항목 이름은 API 문서의 영문 항목명)
    private const string SampleXml = """
        <?xml version="1.0" encoding="UTF-8"?>
        <response>
          <header><resultCode>00</resultCode><resultMsg>NORMAL SERVICE.</resultMsg></header>
          <body><items>
            <item><dutyName>웨이브내과의원</dutyName><dutyDivName>의원</dutyDivName><dutyAddr>서울특별시 중구 세종대로 110</dutyAddr>
                  <dutyTel1>02-123-4567</dutyTel1><hpid>A1100001</hpid><latitude>37.5663</latitude><longitude>126.9779</longitude>
                  <startTime>0900</startTime><endTime>1800</endTime><distance>0.02</distance></item>
            <item><dutyName>좌표없는병원</dutyName><hpid>A1100002</hpid><startTime>0900</startTime><endTime>1800</endTime></item>
            <item><dutyName>밤샘약국</dutyName><hpid>C1100003</hpid><latitude>37.5700</latitude><longitude>126.9800</longitude>
                  <startTime>2000</startTime><endTime>0200</endTime></item>
          </items><numOfRows>10</numOfRows><pageNo>1</pageNo><totalCount>3</totalCount></body>
        </response>
        """;

    [Fact]
    public void Parse_ReadsItems()
    {
        var (items, code, _) = PlaceRules.ParseResponse(SampleXml);
        Assert.Null(code);
        Assert.Equal(3, items.Count);
        Assert.Equal("웨이브내과의원", items[0].Get("dutyName"));
        Assert.Equal("0900", items[0].Get("startTime"));
    }

    [Fact]
    public void Parse_ReturnsErrorCode_WhenResultCodeIsNotOk()
    {
        const string xml = "<response><header><resultCode>22</resultCode><resultMsg>LIMITED NUMBER OF SERVICE REQUESTS EXCEEDS ERROR.</resultMsg></header></response>";
        var (items, code, message) = PlaceRules.ParseResponse(xml);
        Assert.Empty(items);
        Assert.Equal("22", code);
        Assert.Contains("EXCEEDS", message);
    }

    [Fact]
    public void Parse_ReturnsErrorCode_ForPortalKeyError()
    {
        // 인증키가 틀리면 표준 응답 대신 이런 모양이 온다
        const string xml = "<OpenAPI_ServiceResponse><cmmMsgHeader><errMsg>SERVICE ERROR</errMsg><returnAuthMsg>SERVICE_KEY_IS_NOT_REGISTERED_ERROR</returnAuthMsg><returnReasonCode>30</returnReasonCode></cmmMsgHeader></OpenAPI_ServiceResponse>";
        var (_, code, message) = PlaceRules.ParseResponse(xml);
        Assert.Equal("30", code);
        Assert.Equal("SERVICE_KEY_IS_NOT_REGISTERED_ERROR", message);
    }

    [Fact]
    public void Parse_ReturnsNotXml_ForHtmlOrText()
    {
        var (_, code, _) = PlaceRules.ParseResponse("Unexpected errors");
        Assert.Equal("NOT_XML", code);
    }

    [Theory]
    [InlineData("0900", "1800", 8 * 60 + 59, PlaceRules.Closed)]
    [InlineData("0900", "1800", 9 * 60, PlaceRules.Open)]
    [InlineData("0900", "1800", 17 * 60 + 59, PlaceRules.Open)]
    [InlineData("0900", "1800", 18 * 60, PlaceRules.Closed)]
    [InlineData("0000", "2400", 3 * 60, PlaceRules.Always)]
    [InlineData("2000", "0200", 23 * 60, PlaceRules.Open)]        // 자정을 넘기는 영업
    [InlineData("2000", "0200", 1 * 60, PlaceRules.Open)]
    [InlineData("2000", "0200", 3 * 60, PlaceRules.Closed)]
    [InlineData("1830", "1330", 12 * 60, PlaceRules.Unknown)]     // 시작·끝이 뒤바뀐 자료
    [InlineData("1830", "1830", 18 * 60 + 30, PlaceRules.Unknown)] // 시작 = 끝
    [InlineData(null, "1800", 12 * 60, PlaceRules.Unknown)]
    [InlineData("9시", "1800", 12 * 60, PlaceRules.Unknown)]
    [InlineData("900", "1800", 9 * 60 + 30, PlaceRules.Open)]      // 앞자리 0이 빠진 값
    public void OpenStatus_FollowsTodayHours(string? start, string? end, int nowMinutes, string expected)
    {
        Assert.Equal(expected, PlaceRules.OpenStatus(start, end, nowMinutes));
    }

    [Fact]
    public void HoursText_IsReadable()
    {
        Assert.Equal("09:00~18:00", PlaceRules.HoursText("0900", "1800"));
        Assert.Equal("00:00~24:00", PlaceRules.HoursText("0000", "2400"));
        Assert.Null(PlaceRules.HoursText(null, "1800"));
    }

    [Fact]
    public void Distance_SeoulCityHallToGwanghwamun_IsAboutOneKm()
    {
        var km = PlaceRules.DistanceKm(37.5663, 126.9779, 37.5759, 126.9769);
        Assert.InRange(km, 1.0, 1.2);
    }

    [Theory]
    [InlineData(37.5665, 126.9780, true)]    // 서울
    [InlineData(33.4996, 126.5312, true)]    // 제주
    [InlineData(37.2425, 131.8669, true)]    // 독도
    [InlineData(35.6762, 139.6503, false)]   // 도쿄
    [InlineData(0, 0, false)]
    [InlineData(double.NaN, 126.9, false)]
    public void IsInKorea(double lat, double lng, bool expected)
    {
        Assert.Equal(expected, PlaceRules.IsInKorea(lat, lng));
    }

    [Fact]
    public void ToPlace_SkipsItemsWithoutCoordinates_AndComputesStatus()
    {
        var (items, _, _) = PlaceRules.ParseResponse(SampleXml);
        var places = items.Select(i => PlaceRules.ToPlace(i, PlaceRules.Hospital, 37.5665, 126.9780, 10 * 60)).ToList();

        Assert.Null(places[1]);   // 좌표 없는 항목은 지도에 찍을 수 없어 뺀다
        var clinic = places[0]!;
        Assert.Equal("A1100001", clinic.Id);
        Assert.Equal("의원", clinic.Kind);
        Assert.Equal("02-123-4567", clinic.Phone);
        Assert.Equal(PlaceRules.Open, clinic.OpenStatus);
        Assert.Equal("09:00~18:00", clinic.TodayHours);
        Assert.InRange(clinic.DistanceKm, 0, 0.05);   // 응답의 distance가 아니라 직접 계산한 값
    }

    [Fact]
    public void ToPlace_PharmacyAndEmergencyKinds()
    {
        var (items, _, _) = PlaceRules.ParseResponse(SampleXml);
        Assert.Equal("약국", PlaceRules.ToPlace(items[2], PlaceRules.Pharmacy, 37.5665, 126.9780, 23 * 60)!.Kind);

        var er = PlaceRules.ToPlace(items[0], PlaceRules.Emergency, 37.5665, 126.9780, 3 * 60)!;
        Assert.Equal(PlaceRules.Always, er.OpenStatus);   // 응급실은 24시간으로 보여 준다
        Assert.Equal("24시간", er.TodayHours);
    }

    [Theory]
    [InlineData(PlaceRules.Hospital, "HsptlAsembySearchService/getHsptlMdcncLcinfoInqire")]
    [InlineData(PlaceRules.Pharmacy, "ErmctInsttInfoInqireService/getParmacyLcinfoInqire")]
    [InlineData(PlaceRules.Emergency, "ErmctInfoInqireService/getEgytLcinfoInqire")]
    public void OperationPath_PerType(string type, string path)
    {
        Assert.Equal(path, PlaceRules.OperationPath(type));
    }

    [Fact]
    public void Settings_KeysAreEmptyInAppSettings()
    {
        // 키는 user-secrets·환경 변수로만 넣는다. appsettings.json(Git에 올라감)에 키가 들어가면 실패한다.
        var options = TestHelpers.LoadOptions<PlacesOptions>(PlacesOptions.SectionName);
        Assert.Equal("", options.PublicDataServiceKey);
        Assert.Equal("", options.KakaoJavaScriptKey);
        Assert.False(options.IsConfigured);
        Assert.Equal("https://apis.data.go.kr/B552657", options.BaseUrl);
        Assert.InRange(options.MaxResults, 1, 50);
        Assert.InRange(options.MaxDistanceKm, 1, 20);
    }
}

using WaveEye.Api.Errors;
using WaveEye.Api.Models.Dtos;
using WaveEye.Api.Models.Entities;
using WaveEye.Api.Services;

namespace WaveEye.Api.Tests;

/// <summary>
/// 측정 메모(상황 태그 + 컨디션, 2026-11-24): 값 검사, DB보다 먼저 막히는지, SQL 파일과 허용 값이 같은지, 응답에 실리는지.
/// 저장소는 null이라 DB까지 가면 테스트가 실패한다 → 잘못된 값은 DB 전에 막힌다는 것도 함께 확인된다.
/// </summary>
public class MeasurementNoteTests
{
    [Fact]
    public void 태그는_정해진_6개_코드다()
    {
        Assert.Equal(["EXERCISE", "CAFFEINE", "SLEEP_LACK", "TENSE", "AFTER_MEAL", "RESTED"], MeasurementNoteRules.Tags);
    }

    [Fact]
    public void 태그가_없으면_빈_목록()
    {
        Assert.Empty(MeasurementNoteRules.NormalizeTags(null));
        Assert.Empty(MeasurementNoteRules.NormalizeTags([]));
    }

    [Fact]
    public void 겹친_태그는_하나로_순서는_화면_순서로()
    {
        Assert.Equal(["CAFFEINE", "TENSE"], MeasurementNoteRules.NormalizeTags(["TENSE", "CAFFEINE", "TENSE"]));
        Assert.Equal(MeasurementNoteRules.Tags, MeasurementNoteRules.NormalizeTags(MeasurementNoteRules.Tags.Reverse()));
    }

    [Theory]
    [InlineData("COFFEE")]
    [InlineData("caffeine")]   // 대소문자도 정확히(앱은 고정 코드만 보낸다)
    [InlineData("")]
    [InlineData("오늘 너무 피곤함")]   // 자유 글은 받지 않는다
    public void 모르는_태그는_400_INVALID_TAG(string tag)
    {
        var ex = Assert.Throws<ApiException>(() => MeasurementNoteRules.NormalizeTags(["CAFFEINE", tag]));
        Assert.Equal(400, ex.StatusCode);
        Assert.Equal("INVALID_TAG", ex.Code);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(1, (short)1)]
    [InlineData(5, (short)5)]
    public void 컨디션은_없음_또는_1에서_5(int? input, short? expected)
    {
        Assert.Equal(expected, MeasurementNoteRules.ValidateCondition(input));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(-1)]
    public void 컨디션이_범위_밖이면_400_INVALID_CONDITION(int condition)
    {
        var ex = Assert.Throws<ApiException>(() => MeasurementNoteRules.ValidateCondition(condition));
        Assert.Equal("INVALID_CONDITION", ex.Code);
    }

    [Fact]
    public async Task 잘못된_메모는_DB에_가기_전에_막힌다()
    {
        var service = TestHelpers.CreateServiceForValidation();
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            service.SaveNoteAsync(Guid.NewGuid(), Guid.NewGuid(), new SaveNoteRequest { Tags = ["NOPE"] }, CancellationToken.None));
        Assert.Equal("INVALID_TAG", ex.Code);
        ex = await Assert.ThrowsAsync<ApiException>(() =>
            service.SaveNoteAsync(Guid.NewGuid(), Guid.NewGuid(), new SaveNoteRequest { Condition = 9 }, CancellationToken.None));
        Assert.Equal("INVALID_CONDITION", ex.Code);
    }

    [Theory]
    [InlineData("sql/2026-11-24_measurement_note.sql")]
    [InlineData("../docs/DB설계_v2/Supabase/WaveEye_DB_v2_Supabase.sql")]
    public void DB_제약과_서버_허용_값이_같다(string file)
    {
        var sql = TestHelpers.ReadBackendFile(file);
        var list = string.Join(", ", MeasurementNoteRules.Tags.Select(t => $"'{t}'"));
        Assert.Contains($"CONSTRAINT ck_measurements_5", sql);
        Assert.Contains($"CHECK (context_tags <@ ARRAY[{list}]::varchar(20)[])", sql);
        Assert.Contains($"CHECK (condition_score BETWEEN {MeasurementNoteRules.ConditionMin} AND {MeasurementNoteRules.ConditionMax})", sql);
    }

    [Fact]
    public void 앱_공용_라이브러리의_태그_코드와_같다()
    {
        // 앱은 shared/WaveEye.Analysis/MeasurementNote.cs의 코드를 보낸다 → 서버 허용 값과 순서까지 같아야 한다
        var shared = TestHelpers.ReadBackendFile("../shared/WaveEye.Analysis/MeasurementNote.cs");
        var codes = System.Text.RegularExpressions.Regex.Matches(shared, "new\\(\"([A-Z_]+)\", \"").Select(m => m.Groups[1].Value);
        Assert.Equal(MeasurementNoteRules.Tags, codes);
        Assert.Contains($"ConditionMin = {MeasurementNoteRules.ConditionMin}, ConditionMax = {MeasurementNoteRules.ConditionMax}", shared);

        // 화면 이름도 같아야 한다(AI 해설 v8에 이 이름으로 보낸다)
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(shared, "new\\(\"([A-Z_]+)\", \"([^\"]+)\"\\)"))
            Assert.Equal(m.Groups[2].Value, MeasurementNoteRules.Label(m.Groups[1].Value));
    }

    [Fact]
    public void 태그_코드는_DB_칸_길이_20자_안이다()
    {
        Assert.All(MeasurementNoteRules.Tags, t => Assert.True(t.Length <= 20, t));
    }

    [Fact]
    public void 측정_응답과_목록에_메모가_실린다()
    {
        var m = new Measurement { ContextTags = ["CAFFEINE"], ConditionScore = 4, Status = "COMPLETED", VideoStatus = "NONE" };
        var response = MeasurementResponse.From(m);
        Assert.Equal(["CAFFEINE"], response.Tags);
        Assert.Equal(4, response.Condition);

        var item = MeasurementListItemResponse.From(new MeasurementListRow { ContextTags = [], ConditionScore = null });
        Assert.Empty(item.Tags);   // 메모가 없으면 null이 아니라 빈 배열(앱이 null 검사를 하지 않아도 되게)
        Assert.Null(item.Condition);
    }
}

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using WaveEye.Api.Options;
using WaveEye.Api.Services;

namespace WaveEye.Api.Tests;

/// <summary>테스트에서 같이 쓰는 준비 코드</summary>
internal static class TestHelpers
{
    /// <summary>
    /// 실제 API 프로젝트의 appsettings.json에서 Measurement 설정을 읽는다.
    /// 테스트가 "코드 기본값"이 아니라 "실제로 서버가 쓰는 값"을 확인하게 하려는 것이다
    /// (누가 appsettings.json의 촬영 기준을 실수로 바꾸면 테스트가 실패한다).
    /// </summary>
    public static MeasurementOptions LoadMeasurementOptions() => LoadOptions<MeasurementOptions>(MeasurementOptions.SectionName);

    /// <summary>실제 appsettings.json의 한 섹션을 설정 클래스로 읽는다.</summary>
    public static T LoadOptions<T>(string sectionName) where T : new()
    {
        var path = FindApiFile("appsettings.json");
        var config = new ConfigurationBuilder().AddJsonFile(path).Build();
        var options = new T();
        config.GetSection(sectionName).Bind(options);
        return options;
    }

    /// <summary>
    /// 입력 검사만 하는 메서드를 테스트하기 위한 MeasurementService.
    /// 저장소(Repository)는 DB가 필요하므로 null로 둔다 → 검사에서 막히지 않고 DB까지 가면 테스트가 실패한다.
    /// </summary>
    public static MeasurementService CreateServiceForValidation() => new(
        measurementRepository: null!,
        modelVersionRepository: null!,
        analysisResultRepository: null!,
        consentService: null!,
        options: Microsoft.Extensions.Options.Options.Create(LoadMeasurementOptions()),
        deviceOptions: Microsoft.Extensions.Options.Options.Create(LoadOptions<DeviceAnalysisOptions>(DeviceAnalysisOptions.SectionName)),
        logger: NullLogger<MeasurementService>.Instance);

    /// <summary>backend 폴더 기준 상대 경로의 파일 내용을 읽는다(예: "scripts/smoke-test.ps1").</summary>
    public static string ReadBackendFile(string relativePath)
    {
        var apiDir = Path.GetDirectoryName(FindApiFile("appsettings.json"))!; // backend/WaveEye.Api
        return File.ReadAllText(Path.Combine(apiDir, "..", relativePath));
    }

    /// <summary>테스트 실행 폴더(bin/...)에서 위로 올라가며 backend/WaveEye.Api/{fileName}을 찾는다.</summary>
    private static string FindApiFile(string fileName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "WaveEye.Api", fileName);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new FileNotFoundException($"WaveEye.Api/{fileName}을 찾을 수 없습니다.");
    }
}

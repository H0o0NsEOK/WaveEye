using System.Globalization;

namespace WaveEye.Services;

/// <summary>
/// 녹화된 mp4 파일에서 길이·FPS·해상도를 읽는다. 백엔드 upload-complete에 그대로 보낸다.
/// (서버는 길이 55~65초, FPS 24~65, 짧은 변 480px 이상만 받는다)
/// </summary>
public static class VideoProbe
{
    public static VideoInfo Read(string filePath, TimeSpan recordedFor)
    {
#if ANDROID
        using var retriever = new Android.Media.MediaMetadataRetriever();
        retriever.SetDataSource(filePath);

        int width = ParseInt(retriever.ExtractMetadata(Android.Media.MetadataKey.VideoWidth));
        int height = ParseInt(retriever.ExtractMetadata(Android.Media.MetadataKey.VideoHeight));
        long durationMs = ParseLong(retriever.ExtractMetadata(Android.Media.MetadataKey.Duration));

        // FPS: 촬영 프레임레이트가 기록돼 있으면 그것을, 없으면 "전체 프레임 수 ÷ 길이"로 계산
        decimal fps = ParseDecimal(retriever.ExtractMetadata(Android.Media.MetadataKey.CaptureFramerate));
        if (fps <= 0 && OperatingSystem.IsAndroidVersionAtLeast(28) && durationMs > 0)
        {
            long frames = ParseLong(retriever.ExtractMetadata(Android.Media.MetadataKey.VideoFrameCount));
            if (frames > 0) fps = Math.Round(frames / (durationMs / 1000m), 2);
        }

        decimal duration = durationMs > 0 ? Math.Round(durationMs / 1000m, 2) : (decimal)recordedFor.TotalSeconds;
        if (fps <= 0) fps = 30; // 읽지 못하면 일반적인 값으로 (서버가 범위를 다시 검사함)
        return new VideoInfo(duration, fps, width, height);
#else
        return new VideoInfo((decimal)recordedFor.TotalSeconds, 30, 1280, 720);
#endif
    }

    static int ParseInt(string? s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
    static long ParseLong(string? s) => long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
    static decimal ParseDecimal(string? s) => decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
}

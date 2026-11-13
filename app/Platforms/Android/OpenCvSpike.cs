using System.Diagnostics;
using System.Globalization;
using Android.Runtime;
using WaveEye.Analysis;

namespace WaveEye.Platforms.Android;

/// <summary>
/// [시험 proto/opencv-spike] 앱이 켜질 때 몰래 한 번 돌리는 자체 시험. 화면·카메라는 쓰지 않는다.
/// 결과는 휴대폰 기록(logcat, 태그 WaveEye/opencv)으로만 남긴다 → PC에서 adb logcat으로 읽는다.
///
/// 시험 내용:
///   1) OpenCV 불러오기 성공 여부, 버전
///   2) 합성 "가슴" 흑백 프레임(96×48, 서버 엔진과 같은 크기)을 분당 15회 위아래로 움직여 30초 분량 생성
///   3) 프레임 쌍마다 OpenCV Farneback(서버와 같은 설정) → 세로 움직임 중앙값 → 프레임당 걸린 시간
///   4) 이 신호를 라이브러리 호흡 계산(engine-0.2)에 넣어 호흡수 확인 (정답 15)
///   같은 프레임 공식을 파이썬(서버 OpenCV)에서도 돌려 값을 비교한다.
/// </summary>
public static class OpenCvSpike
{
    const string Tag = "WaveEye/opencv";
    public const int Width = 96, Height = 48;
    public const double RrPerMin = 15, AmplitudePx = 2.0, Seconds = 30;

    /// <summary>합성 가슴 프레임 k (파이썬 비교 스크립트와 같은 공식)</summary>
    public static byte[] Frame(int k, double fps)
    {
        double t = k / fps;
        double shift = AmplitudePx * Math.Sin(2 * Math.PI * RrPerMin / 60 * t);
        var img = new byte[Width * Height];
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                double v = 128 + 50 * Math.Sin(2 * Math.PI * (y - shift) / 16)
                               + 20 * Math.Sin(2 * Math.PI * x / 23)
                               + 10 * Math.Sin(2 * Math.PI * (x + y) / 37);
                img[y * Width + x] = (byte)Math.Clamp(Math.Floor(v + 0.5), 0, 255);
            }
        }
        return img;
    }

    public static void RunInBackground() => Task.Run(async () =>
    {
        await Task.Delay(3000);   // 앱 첫 화면이 뜨는 동안은 피한다
        try { Run(); }
        catch (Exception ex) { global::Android.Util.Log.Error(Tag, $"시험 실패: {ex}"); }
    });

    static void Log(string message) => global::Android.Util.Log.Info(Tag, message);

    static void Run()
    {
        var sw = Stopwatch.StartNew();
        OpenCvFlow.EnsureLoaded();
        Log($"OpenCV 불러오기 성공 ({sw.ElapsedMilliseconds}ms), 버전 {Version()}");

        foreach (double fps in new[] { 15.0, 60.0 })
        {
            int n = (int)Math.Round(fps * Seconds);
            var frames = Enumerable.Range(0, n).Select(k => Frame(k, fps)).ToArray();

            var signal = new double[n - 1];
            var times = new double[n - 1];
            for (int k = 0; k < n - 1; k++)
            {
                var t0 = Stopwatch.GetTimestamp();
                signal[k] = OpenCvFlow.MedianVerticalFlow(frames[k], frames[k + 1], Width, Height);
                times[k] = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            }

            // 라이브러리 호흡 계산(engine-0.2). 얼굴 색은 쓰지 않으므로 아무 값(일정한 색)을 넣는다 → 심박은 계산 불가로 나옴
            var dummyRgb = Enumerable.Repeat(new Rgb(150, 110, 95), n).ToArray();
            var result = RppgAnalyzer.Analyze(new AnalysisInput(fps, n, dummyRgb, ChestMotion: signal));
            var rr = result.Summary.First(s => s.SignalType == "RR");
            var segs = string.Join(" / ", result.Segments.Where(s => s.SignalType == "RR")
                .Select(s => s.Status == "VALID" ? $"{s.Value}" : s.HoldReason));

            var sorted = times.OrderBy(x => x).ToArray();
            var inv = CultureInfo.InvariantCulture;
            Log($"[{fps}fps] 프레임 쌍 {n - 1}개 · Farneback 1회 평균 {times.Average().ToString("0.00", inv)}ms, " +
                $"중앙 {sorted[sorted.Length / 2].ToString("0.00", inv)}ms, 최대 {sorted[^1].ToString("0.00", inv)}ms");
            Log($"[{fps}fps] 호흡수 {rr.MeanValue} ({rr.ValidCount}/{rr.TotalCount}) · 구간 {segs} · 정답 {RrPerMin}");
            int[] probe = [0, 1, 2, 3, 10, 50, 100, 200, 400];
            Log($"[{fps}fps] 비교용 값 " + string.Join(" ", probe.Where(k => k < signal.Length)
                .Select(k => $"k{k}={signal[k].ToString("R", inv)}")));
        }
        Log($"시험 끝 (전체 {sw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)}초)");
    }

    static string Version()
    {
        try
        {
            var core = JNIEnv.FindClass("org/opencv/core/Core");
            var m = JNIEnv.GetStaticMethodID(core, "getVersionString", "()Ljava/lang/String;");
            return JNIEnv.GetString(JNIEnv.CallStaticObjectMethod(core, m), JniHandleOwnership.TransferLocalRef) ?? "?";
        }
        catch (Exception ex) { return $"(확인 실패: {ex.Message})"; }
    }
}

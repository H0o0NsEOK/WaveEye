using WaveEye.Analysis;
using WaveEye.Services.OnDevice;

namespace WaveEye.Platforms.Android;

/// <summary>
/// 휴대폰 분석 준비. 측정 화면은 여기서 기록기를 받아 카메라 프레임을 넣기만 하면 된다.
///
///   var recorder = OnDeviceSetup.CreateRecorder(seconds);                 // 30초·1분·3분·5분
///   camera.SampleReady += (sample, chest) => recorder.Add(sample, chest);   // 카메라 분석 스레드
///   recorder.Completed += ...;                                            // 측정 길이가 차면 한 번
///   recorder.Start(camera.TargetFps);
///   ...
///   capture.OnDevice = await recorder.FinishAsync();
///   var outcome = await AppServices.Analysis.AnalyzeAsync(capture);       // 계산 → 서버에 결과 저장
/// </summary>
public static class OnDeviceSetup
{
    /// <summary>
    /// 기록기를 만든다. 가슴 움직임 계산은 OpenCV Farneback(서버와 같은 4.14.0·같은 설정)으로 한다.
    /// OpenCV 라이브러리(.so) 불러오기는 처음 한 번 수십 ms가 걸리므로, 측정이 시작되기 전에 작업 스레드에서 미리 해 둔다.
    /// </summary>
    public static OnDeviceRecorder CreateRecorder(int durationSeconds = MeasurementConfig.DurationSeconds)
    {
        _ = Task.Run(() =>
        {
            try { OpenCvFlow.EnsureLoaded(); }
            catch (Exception ex) { global::Android.Util.Log.Error("WaveEye/opencv", $"OpenCV를 불러오지 못했어요(호흡수는 보류로 나옴): {ex.Message}"); }
        });
        return new OnDeviceRecorder((prev, curr) => OpenCvFlow.MedianVerticalFlow(prev, curr, ChestImage.Width, ChestImage.Height), durationSeconds);
    }

    /// <summary>카메라 프레임 1장을 기록기에 넣는다(FrameAnalysisCameraView.SampleReady에 그대로 연결).</summary>
    public static void Add(this OnDeviceRecorder recorder, RgbSample sample, byte[]? chest) =>
        recorder.Add(sample.TimestampNs, sample.ToRgb(), chest);
}

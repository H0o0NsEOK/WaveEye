using System.Diagnostics;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Media;
using Microsoft.Maui.Controls.Shapes;
using WaveEye.Services;

namespace WaveEye;

static class Ui
{
    public static readonly Color Bg = Color.FromArgb("#F5FAFA");
    public static readonly Color Ink = Color.FromArgb("#163B46");
    public static readonly Color Teal = Color.FromArgb("#078B91");
    public static readonly Color Mint = Color.FromArgb("#E5F5F3");
    public static readonly Color Muted = Color.FromArgb("#71858B");
    public static readonly Color Line = Color.FromArgb("#E1EEEE");
    public static Label Text(string text, double size=14, bool bold=false, Color? color=null) => new() { Text=text, FontSize=size, FontAttributes=bold?FontAttributes.Bold:FontAttributes.None, TextColor=color ?? Ink, LineBreakMode=LineBreakMode.WordWrap };
    public static Border Card(View view, Color? color=null) => new() { Content=view, Padding=16, BackgroundColor=color ?? Colors.White, Stroke=Line, StrokeShape=new RoundRectangle { CornerRadius=20 } };
    public static VerticalStackLayout Stack(params View[] children) { var layout = new VerticalStackLayout { Spacing=14 }; foreach (var child in children) layout.Children.Add(child); return layout; }
    public static Button Button(string text, Action action, bool primary=true) { var b=new Button { Text=text, HeightRequest=52, CornerRadius=16, FontAttributes=FontAttributes.Bold, BackgroundColor=primary?Teal:Colors.White, TextColor=primary?Colors.White:Ink, BorderColor=Line, BorderWidth=primary?0:1 }; b.Clicked += (_,_)=>action(); return b; }
    public static async Task Go(Page from, Page to) => await from.Navigation.PushAsync(to);
    public static void Setup(ContentPage page, string title, View content, bool tabs=false)
    {
        page.Title=title; page.BackgroundColor=Bg;
        NavigationPage.SetHasNavigationBar(page,false); // 로그인 화면 묶음(NavigationPage)에서도 상단 바를 숨겨 Shell 화면과 같은 모양으로
        var body = new ScrollView { Content=new VerticalStackLayout { Padding=new Thickness(22,8,22,20), Spacing=16, Children={ content } } };
        if (!tabs) { page.Content=body; return; }
        var grid=new Grid { RowDefinitions={new RowDefinition(GridLength.Star),new RowDefinition(GridLength.Auto)} };
        grid.Add(body,0,0);
        var nav=new Grid { ColumnDefinitions={new ColumnDefinition(GridLength.Star),new ColumnDefinition(GridLength.Star),new ColumnDefinition(GridLength.Star),new ColumnDefinition(GridLength.Star)}, BackgroundColor=Colors.White, Padding=new Thickness(5,6) };
        string[] labels={"⌂\n홈","◎\n측정","▤\n기록","○\n마이페이지"};
        Action[] actions={ ()=>MainThread.BeginInvokeOnMainThread(async()=>await Go(page,new MainPage())), ()=>MainThread.BeginInvokeOnMainThread(async()=>await Go(page,new PrepPage())), ()=>MainThread.BeginInvokeOnMainThread(async()=>await Go(page,new HistoryPage())), ()=>MainThread.BeginInvokeOnMainThread(async()=>await Go(page,new ProfilePage())) };
        for(int i=0;i<4;i++){var b=new Button{Text=labels[i],FontSize=12,BackgroundColor=Colors.Transparent,TextColor=i==(title=="홈"?0:title=="측정"?1:title=="기록"?2:title=="마이페이지"?3:-1)?Teal:Muted,Padding=3,CornerRadius=8}; b.Clicked+=(_,_)=>actions[Array.IndexOf(labels,b.Text)](); nav.Add(b,i,0);}
        grid.Add(nav,0,1); page.Content=grid;
    }
    public static VerticalStackLayout Header(string eyebrow, string title, string description) => Stack(Text(eyebrow,12,true,Teal),Text(title,25,true),Text(description,14,false,Muted));
    public static View Metric(string label,string value,string unit,string note="예시 기록") => Card(Stack(Text(label,13,false,Muted),Text(value,32,true),Text(unit,12,false,Muted),Text(note,11,false,Teal)));
    public static View GuideArt(string caption="얼굴부터 어깨까지 가이드 안에 맞춰 주세요") => Card(new VerticalStackLayout { Spacing=12, Padding=new Thickness(12,24), BackgroundColor=Mint, Children={ new Label{Text="◜       ◝\n\n        ◯\n      ╱ │ ╲\n     ╱  │  ╲\n◟_______________◞",FontSize=27,TextColor=Color.FromArgb("#7FBFBD"),HorizontalTextAlignment=TextAlignment.Center}, Text(caption,13,true,Ink) } },Mint);
    public static View Note(string title,string body,bool warning=false) => Card(Stack(Text((warning?"⚠  ":"ⓘ  ")+title,14,true,warning?Color.FromArgb("#A86B28"):Teal),Text(body,13,false,Color.FromArgb("#526A70"))),warning?Color.FromArgb("#FFF4E7"):Color.FromArgb("#EAF7F6"));

    /// <summary>값이 바뀌는 지표 카드 (서버 데이터용). 반환한 Label들의 Text를 바꿔 갱신한다.</summary>
    public static (View Card, Label Value, Label Note) LiveMetric(string label, string unit)
    {
        var value = Text("-", 32, true);
        var note = Text("불러오는 중…", 11, false, Teal);
        return (Card(Stack(Text(label, 13, false, Muted), value, Text(unit, 12, false, Muted), note)), value, note);
    }

    public static Grid TwoColumns(View left, View right)
    {
        var grid = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) }, ColumnSpacing = 12 };
        grid.Add(left, 0, 0); grid.Add(right, 1, 0);
        return grid;
    }

    public static Grid ThreeButtons((string Text, Action Action) a, (string Text, Action Action) b, (string Text, Action Action) c)
    {
        var grid = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) }, ColumnSpacing = 8 };
        grid.Add(Button(a.Text, a.Action, false), 0, 0); grid.Add(Button(b.Text, b.Action, false), 1, 0); grid.Add(Button(c.Text, c.Action, false), 2, 0);
        return grid;
    }
}

public class WelcomePage : ContentPage
{
    public WelcomePage(){ Title="WaveEye"; BackgroundColor=Ui.Bg; NavigationPage.SetHasNavigationBar(this,false); var logo=new Image{Source="waveeye_logo.png",HeightRequest=76,WidthRequest=76,Aspect=Aspect.AspectFit,HorizontalOptions=LayoutOptions.Center};
        var stack=Ui.Stack(logo,Ui.Text("WaveEye",27,true),Ui.Text("스마트폰 하나로 시작하는 웰니스",14,false,Ui.Muted),Ui.GuideArt("카메라로 만나는 나의 리듬"),Ui.Text("나의 심박과 호흡, 카메라로 가볍게",24,true),Ui.Text("웨어러블 없이 전면 카메라로 심박수와 호흡수를 추정해요. 밝은 조명과 편안한 자세가 도움이 돼요.",14,false,Ui.Muted),Ui.Note("웰니스용 추정치", "의료 진단이나 치료 판단에 사용할 수 없어요."),Ui.Button("로그인으로 이어가기",async()=>await Ui.Go(this,new LoginPage())),Ui.Button("처음이에요 · 회원가입",async()=>await Ui.Go(this,new SignupPage()),false));
        Content=new ScrollView{Content=new VerticalStackLayout{Padding=new Thickness(24,32),Spacing=16,Children={stack}}}; }
}

public static class HomePage
{
    public static void Build(ContentPage page){
        var hero=Ui.Card(Ui.Stack(Ui.Text("카메라로 만나는 나의 리듬",12,true,Ui.Teal),Ui.Text("오늘의 나를,\n가볍게 확인해요",27,true),Ui.Text("전면 카메라로 심박수와 호흡수를 추정해요. 잠깐의 여유로 나의 리듬을 확인하세요.",14,false,Ui.Muted),Ui.Button("⊙  측정 시작하기",async()=>await Ui.Go(page,new PrepPage()))));
        var hr = Ui.LiveMetric("심박수 · HR", "BPM");
        var rr = Ui.LiveMetric("호흡수 · RR", "회/분");
        var content=Ui.Stack(Ui.Text("WaveEye",25,true),Ui.Text("카메라로 만나는 나의 리듬",13,false,Ui.Muted),hero,Ui.Text("최근 측정",18,true),Ui.TwoColumns(hr.Card, rr.Card),Ui.Note("측정 안내","밝은 곳에서 편안하게 앉아 측정해 보세요. 같은 환경에서 측정하면 비교하기 좋아요."),Ui.Text("WaveEye의 수치는 웰니스용 추정치예요. 의료 진단이나 치료 판단에 사용할 수 없어요.",11,false,Ui.Muted));
        Ui.Setup(page,"홈",content,true);

        // 화면이 보일 때마다 가장 최근의 "분석 완료" 측정을 불러온다
        page.Appearing += async (_, _) =>
        {
            try
            {
                var list = await ApiClient.ListMeasurementsAsync(limit: 20);
                var latest = list.Items.FirstOrDefault(i => i.Status == MeasurementStatus.Completed);
                if (latest is null)
                {
                    hr.Value.Text = "-"; rr.Value.Text = "-";
                    hr.Note.Text = rr.Note.Text = "첫 측정 후 확인할 수 있어요";
                    return;
                }
                hr.Value.Text = AppNav.Num(latest.HrMean); rr.Value.Text = AppNav.Num(latest.RrMean);
                hr.Note.Text = rr.Note.Text = AppNav.Local(latest.CreatedAt, "M월 d일 HH:mm 측정");
            }
            catch (ApiException ex) when (ex.StatusCode == 401) { await AppNav.HandleErrorAsync(page, ex); }
            catch (ApiException ex) { hr.Note.Text = rr.Note.Text = ex.Message; }
        };
    }
}

public class PrepPage : ContentPage
{
    readonly CommunityToolkit.Maui.Views.CameraView camera = new() { HeightRequest = 300, HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Center, BackgroundColor = Colors.Black };
    readonly Label status = Ui.Text("카메라 권한과 촬영 환경을 확인해 주세요.",13,false,Ui.Muted);
    bool previewStarted;
    public PrepPage()
    {
        var cameraStage = new Grid { HeightRequest = 300, BackgroundColor = Colors.Black };
        cameraStage.Children.Add(camera);
        cameraStage.Children.Add(new Border { WidthRequest = 218, HeightRequest = 258, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, BackgroundColor = Colors.Transparent, Stroke = Color.FromArgb("#66D5CB"), StrokeThickness = 2, StrokeShape = new RoundRectangle { CornerRadius = 110 }, InputTransparent = true });
        var preview = new Border { Content = cameraStage, Stroke = Ui.Line, StrokeShape = new RoundRectangle { CornerRadius = 20 }, HeightRequest = 300, BackgroundColor = Colors.Black };
        var stack=Ui.Stack(Ui.Text("01 / 환경 확인",12,true,Ui.Teal),Ui.Text("나의 리듬을 확인할 준비",24,true),Ui.Text("밝은 곳에 앉아 카메라를 눈높이에 맞춰 주세요. 얼굴 전체와 양쪽 어깨가 가이드 안에 들어오도록 해 주세요.",14,false,Ui.Muted),preview,Ui.Note("측정 방법",$"측정을 시작하면 {AppConfig.RecordingSeconds}초 동안 영상을 녹화해 서버로 보내 분석해요. 분석이 끝나면 영상은 자동으로 삭제돼요."),status,Ui.Button("카메라 권한 및 프리뷰 시작",async()=>await StartPreview()),Ui.Button("측정 시작",async()=>await StartMeasurement()));
        Ui.Setup(this,"측정 준비",stack);
    }
    protected override async void OnAppearing(){base.OnAppearing(); await StartPreview();}
    protected override void OnDisappearing(){base.OnDisappearing(); try{camera.StopCameraPreview();}catch{} previewStarted=false;}

    /// <summary>필수 동의(영상 업로드·건강정보)를 확인하고, 없으면 동의 화면을 먼저 보여준다.</summary>
    async Task StartMeasurement()
    {
        if(!previewStarted) await StartPreview();
        if(!previewStarted) return;
        try
        {
            status.Text = "측정 준비 중… (서버가 깨어나는 데 최대 1분 걸릴 수 있어요)";
            var consents = await ApiClient.GetConsentsAsync();
            if (!consents.RequiredSatisfied) { await Ui.Go(this, new ConsentPage(next: () => new MeasuringPage())); return; }
            await Ui.Go(this,new MeasuringPage());
        }
        catch (Exception ex) { status.Text = "측정을 시작하지 못했어요."; await AppNav.HandleErrorAsync(this, ex); }
    }

    async Task StartPreview()
    {
        try
        {
            var permission=await Permissions.CheckStatusAsync<Permissions.Camera>();
            if(permission!=PermissionStatus.Granted) permission=await Permissions.RequestAsync<Permissions.Camera>();
            if(permission!=PermissionStatus.Granted){status.Text="카메라 접근이 꺼져 있어요. 앱 설정에서 카메라를 허용해 주세요.";return;}
            var cameras=await camera.GetAvailableCameras(CancellationToken.None);
            camera.SelectedCamera=cameras.FirstOrDefault(c=>c.Position.ToString().Equals("Front",StringComparison.OrdinalIgnoreCase)) ?? cameras.FirstOrDefault();
            if(camera.SelectedCamera is null){status.Text="사용 가능한 카메라를 찾지 못했어요. 실제 기기에서 다시 확인해 주세요.";return;}
            await camera.StartCameraPreview(new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token);
            previewStarted=true; status.Text="카메라 프리뷰가 실행 중이에요. 조명과 구도를 확인한 뒤 측정을 시작하세요.";
        }
        catch(Exception ex){status.Text=$"카메라를 시작하지 못했어요: {ex.Message}";}
    }
}

/// <summary>
/// 측정: 60초 녹화 → 서버에 측정 등록 → Storage 업로드 → 업로드 확인(분석 요청) → 결과 화면.
/// 녹화 파일은 업로드가 끝나면 기기에서 바로 지운다(얼굴 영상 = 민감 정보).
/// </summary>
public class MeasuringPage : ContentPage
{
    readonly CommunityToolkit.Maui.Views.CameraView camera = new() { HeightRequest=300, HorizontalOptions=LayoutOptions.Fill, BackgroundColor=Colors.Black };
    readonly Label timerLabel=Ui.Text($"{AppConfig.RecordingSeconds}초 남음",22,true);
    readonly ProgressBar progress=new(){Progress=0,ProgressColor=Ui.Teal};
    readonly Label status=Ui.Text("카메라 프리뷰 시작 중…",13,false,Ui.Muted);
    readonly Button stopButton;
    CancellationTokenSource? cts;
    bool started;

    public MeasuringPage()
    {
        var cameraStage = new Grid { HeightRequest = 300, BackgroundColor = Colors.Black };
        cameraStage.Children.Add(camera);
        cameraStage.Children.Add(new Border { WidthRequest = 218, HeightRequest = 258, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, BackgroundColor = Colors.Transparent, Stroke = Color.FromArgb("#66D5CB"), StrokeThickness = 2, StrokeShape = new RoundRectangle { CornerRadius = 110 }, InputTransparent = true });
        var preview=new Border{Content=cameraStage,Stroke=Ui.Line,StrokeShape=new RoundRectangle{CornerRadius=20},HeightRequest=300,BackgroundColor=Colors.Black};
        stopButton = Ui.Button("측정 중단",async()=>{cts?.Cancel(); await Navigation.PopAsync();},false);
        var stack=Ui.Stack(Ui.Text("02 / 측정 중",12,true,Ui.Teal),Ui.Text("실시간 측정",25,true),preview,Ui.Text("얼굴은 가이드 안에 · 어깨는 편안하게",13,true,Ui.Ink),timerLabel,progress,status,Ui.Note("상황별 안내","측정 중에는 말하거나 크게 움직이지 말고, 일정한 밝기를 유지해 주세요."),stopButton);
        Ui.Setup(this,"실시간 측정",stack);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (started) return; // 업로드 중 다른 화면에 다녀와도 다시 시작하지 않음
        started = true;
        cts = new CancellationTokenSource();
        await RunMeasurement(cts.Token);
    }
    protected override void OnDisappearing(){base.OnDisappearing();try{camera.StopCameraPreview();}catch{}}

    async Task RunMeasurement(CancellationToken ct)
    {
        var videoPath = System.IO.Path.Combine(FileSystem.CacheDirectory, $"waveeye_{Guid.NewGuid():N}.mp4");
        try
        {
            // 1) 카메라 준비 (마이크 권한은 녹화 라이브러리가 요구할 수 있어 함께 요청. 거절해도 진행)
            var permission=await Permissions.CheckStatusAsync<Permissions.Camera>();
            if(permission!=PermissionStatus.Granted) permission=await Permissions.RequestAsync<Permissions.Camera>();
            if(permission!=PermissionStatus.Granted){status.Text="카메라 권한이 없어 측정을 진행할 수 없어요.";return;}
            if(await Permissions.CheckStatusAsync<Permissions.Microphone>()!=PermissionStatus.Granted) await Permissions.RequestAsync<Permissions.Microphone>();
            var cameras=await camera.GetAvailableCameras(ct);
            camera.SelectedCamera=cameras.FirstOrDefault(c=>c.Position.ToString().Equals("Front",StringComparison.OrdinalIgnoreCase)) ?? cameras.FirstOrDefault();
            if(camera.SelectedCamera is null){status.Text="사용 가능한 카메라가 없어요.";return;}
            await camera.StartCameraPreview(new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token);

            // 2) 60초 녹화
            var watch = Stopwatch.StartNew();
            await using (var file = File.Create(videoPath))
            {
                await camera.StartVideoRecording(file, ct);
                status.Text = "녹화 중이에요. 화면을 바라보며 편안하게 있어 주세요.";
                var total = AppConfig.RecordingSeconds;
                for (int remaining = total; remaining > 0; remaining--)
                {
                    timerLabel.Text = $"{remaining}초 남음";
                    progress.Progress = (double)(total - remaining) / total;
                    await Task.Delay(1000, ct);
                }
                await camera.StopVideoRecording(CancellationToken.None);
            }
            watch.Stop();
            try { camera.StopCameraPreview(); } catch { }
            timerLabel.Text = "녹화 완료"; progress.Progress = 1;
            stopButton.IsEnabled = false;

            // 3) 서버로 보내기
            var measurementId = await SendAsync(videoPath, watch.Elapsed);
            if (measurementId is not null) await Ui.Go(this, new ResultPage(measurementId.Value));
        }
        catch (OperationCanceledException) { /* 사용자가 중단 */ }
        catch (Exception ex) { status.Text = "측정 중 문제가 생겼어요."; await AppNav.HandleErrorAsync(this, ex, "측정 실패"); }
        finally
        {
            try { camera.StopCameraPreview(); } catch { }
            try { if (File.Exists(videoPath)) File.Delete(videoPath); } catch { }
        }
    }

    /// <summary>
    /// 측정 등록 → 업로드 → 업로드 확인. 네트워크 문제면 "다시 시도"를 물어보고 실패한 단계부터 이어서 한다.
    /// 같은 clientRequestId를 쓰므로 재시도해도 측정이 두 개 생기지 않는다.
    /// </summary>
    async Task<Guid?> SendAsync(string videoPath, TimeSpan recorded)
    {
        var clientRequestId = Guid.NewGuid();
        var video = VideoProbe.Read(videoPath, recorded);
        Measurement? m = null;
        var uploaded = false;

        while (true)
        {
            try
            {
                if (m is null)
                {
                    status.Text = "서버에 측정을 등록하는 중… (서버가 깨어나는 데 최대 1분 걸릴 수 있어요)";
                    m = await ApiClient.CreateMeasurementAsync(clientRequestId);
                }
                if (!uploaded)
                {
                    var sizeMb = new FileInfo(videoPath).Length / 1024d / 1024d;
                    var p = new Progress<double>(v => MainThread.BeginInvokeOnMainThread(() => status.Text = $"영상 업로드 중… {v * 100:0}% ({sizeMb:0.0}MB)"));
                    await ApiClient.UploadVideoAsync(m, videoPath, p);
                    uploaded = true;
                }
                status.Text = "업로드 확인 및 분석 요청 중…";
                await ApiClient.CompleteUploadAsync(m.MeasurementId, video);
                status.Text = "분석을 요청했어요.";
                return m.MeasurementId;
            }
            catch (ApiException ex) when (ex.Code == "CONSENT_REQUIRED")
            {
                await DisplayAlertAsync("동의가 필요해요", ex.Message, "확인");
                await Ui.Go(this, new ConsentPage(next: () => new MeasuringPage()));
                return null;
            }
            catch (ApiException ex) when (ex.StatusCode == 0 || ex.StatusCode >= 500 || ex.Code is "ANALYSIS_UNAVAILABLE" or "VIDEO_NOT_UPLOADED")
            {
                // 일시적인 문제 → 다시 시도할 수 있음
                var retry = await DisplayAlertAsync("전송하지 못했어요", ex.Message, "다시 시도", "취소");
                if (!retry) { status.Text = "전송을 취소했어요."; return null; }
            }
            catch (ApiException ex) when (ex.StatusCode == 401)
            {
                await AppNav.HandleErrorAsync(this, ex);
                return null;
            }
            catch (ApiException ex)
            {
                // 영상 길이·해상도 오류, 한도 초과 등 → 다시 측정해야 함
                status.Text = ex.Message;
                await DisplayAlertAsync("측정을 완료하지 못했어요", ex.Message + $"\n\n(영상 정보: {video.DurationSec}초, {video.Fps}fps, {video.Width}×{video.Height})", "확인");
                return null;
            }
        }
    }
}

/// <summary>필수 동의(영상 업로드·건강정보 처리)와 선택 동의(개발용 영상 보관)를 받는다.</summary>
public class ConsentPage : ContentPage
{
    readonly Func<Page>? next;
    public ConsentPage(Func<Page>? next = null)
    {
        this.next = next;
        var video = new CheckBox { Color = Ui.Teal };
        var health = new CheckBox { Color = Ui.Teal };
        var dev = new CheckBox { Color = Ui.Teal };
        View Row(CheckBox box, string title, string body) => new HorizontalStackLayout { Spacing = 6, Children = { box, new VerticalStackLayout { WidthRequest = 280, Children = { Ui.Text(title, 14, true), Ui.Text(body, 12, false, Ui.Muted) } } } };
        var stack = Ui.Stack(
            Ui.Text("측정 전 동의",12,true,Ui.Teal), Ui.Text("측정을 위해 동의가 필요해요",24,true),
            Ui.Text("측정 영상은 분석에만 쓰이고, 분석이 끝나면 자동으로 삭제돼요.",14,false,Ui.Muted),
            Ui.Card(Ui.Stack(
                Row(video, "[필수] 영상 업로드", "60초 측정 영상을 서버로 보내 분석하는 데 동의해요."),
                Row(health, "[필수] 건강정보 처리", "영상에서 추정한 심박수·호흡수를 저장하고 기록으로 보여주는 데 동의해요."),
                Row(dev, "[선택] 개발용 영상 보관", "분석이 끝난 영상을 서비스 개선을 위해 보관해요. 마이페이지에서 언제든 철회할 수 있어요."))),
            Ui.Button("동의하고 계속하기", async () => await SaveAsync(video.IsChecked, health.IsChecked, dev.IsChecked)),
            Ui.Button("취소", async () => await Navigation.PopAsync(), false));
        Ui.Setup(this, "측정 동의", stack);
    }

    async Task SaveAsync(bool video, bool health, bool dev)
    {
        if (!video || !health) { await DisplayAlertAsync("필수 동의 확인", "영상 업로드와 건강정보 처리에 모두 동의해야 측정할 수 있어요.", "확인"); return; }
        try
        {
            await ApiClient.GiveConsentAsync("VIDEO_UPLOAD");
            await ApiClient.GiveConsentAsync("HEALTH_DATA");
            if (dev) await ApiClient.GiveConsentAsync("DEV_RETENTION");
            if (next is null) { await Navigation.PopAsync(); return; }
            var target = next();
            Navigation.InsertPageBefore(target, this);
            await Navigation.PopAsync();
        }
        catch (Exception ex) { await AppNav.HandleErrorAsync(this, ex, "동의를 저장하지 못했어요"); }
    }
}

/// <summary>측정 결과: 분석이 끝날 때까지 몇 초 간격으로 상태를 조회한다.</summary>
public class ResultPage : ContentPage
{
    readonly Guid measurementId;
    readonly Label statusLabel = Ui.Text("분석 상태를 확인하는 중…", 15, true, Ui.Teal);
    readonly Label detailLabel = Ui.Text("", 13, false, Ui.Muted);
    readonly (View Card, Label Value, Label Note) hr = Ui.LiveMetric("♡ 심박수 · HR", "BPM");
    readonly (View Card, Label Value, Label Note) rr = Ui.LiveMetric("◌ 호흡수 · RR", "회/분");
    readonly Button holdButton;
    CancellationTokenSource? polling;
    string? failureCode;

    public ResultPage(Guid measurementId)
    {
        this.measurementId = measurementId;
        holdButton = Ui.Button("실패 원인 보기", async () => await Ui.Go(this, new QualityHoldPage(failureCode)), false);
        holdButton.IsVisible = false;
        var stack = Ui.Stack(Ui.Text("03 / 측정 결과",12,true,Ui.Teal),Ui.Text("오늘의 리듬을 확인해 보세요",24,true),statusLabel,detailLabel,Ui.TwoColumns(hr.Card, rr.Card),
            Ui.Note("결과 안내","분석은 보통 1~2분 걸려요. 이 화면을 나가도 분석은 계속되고, 기록에서 다시 볼 수 있어요. 수치는 웰니스용 추정치예요."),
            holdButton, Ui.Button("기록 보기",async()=>await Ui.Go(this,new HistoryPage())), Ui.Button("다시 측정하기",async()=>await Ui.Go(this,new PrepPage()),false));
        Ui.Setup(this,"측정 결과",stack);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        polling = new CancellationTokenSource();
        _ = PollAsync(polling.Token);
    }
    protected override void OnDisappearing() { base.OnDisappearing(); polling?.Cancel(); }

    async Task PollAsync(CancellationToken ct)
    {
        var started = DateTime.UtcNow;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var r = await ApiClient.GetResultAsync(measurementId);
                statusLabel.Text = MeasurementStatus.ToKorean(r.Status);
                if (r.Status == MeasurementStatus.Completed) { Show(r); return; }
                if (r.Status == MeasurementStatus.Failed)
                {
                    failureCode = r.FailureCode;
                    detailLabel.Text = "신호가 불안정해 결과를 만들지 못했어요.";
                    hr.Note.Text = rr.Note.Text = "결과 없음";
                    holdButton.IsVisible = true;
                    return;
                }
                var waited = DateTime.UtcNow - started;
                detailLabel.Text = waited.TotalMinutes < 3
                    ? $"분석 중이에요… ({waited.TotalSeconds:0}초)"
                    : "분석이 평소보다 오래 걸리고 있어요. 나중에 기록에서 확인할 수 있어요.";
                hr.Note.Text = rr.Note.Text = "분석 대기";
            }
            catch (ApiException ex) when (ex.StatusCode == 401) { await AppNav.HandleErrorAsync(this, ex); return; }
            catch (ApiException ex) { detailLabel.Text = ex.Message; }

            try { await Task.Delay(TimeSpan.FromSeconds(4), ct); } catch (OperationCanceledException) { return; }
        }
    }

    void Show(MeasurementResult r)
    {
        hr.Value.Text = AppNav.Num(r.Hr?.MeanValue); rr.Value.Text = AppNav.Num(r.Rr?.MeanValue);
        hr.Note.Text = r.Hr is null ? "결과 없음" : $"유효 구간 {r.Hr.ValidCount}/{r.Hr.TotalCount}";
        rr.Note.Text = r.Rr is null ? "결과 없음" : $"유효 구간 {r.Rr.ValidCount}/{r.Rr.TotalCount}";
        detailLabel.Text = r.AnalyzedAt is null ? "" : AppNav.Local(r.AnalyzedAt.Value, "yyyy.MM.dd HH:mm 분석 완료");
    }
}

public class SavedPage : ContentPage
{
    public SavedPage(){var stack=Ui.Stack(Ui.Text("✓",44,true,Ui.Teal),Ui.Text("나의 리듬을 기록했어요",24,true),Ui.Text("측정 결과는 서버에 자동으로 저장돼요.",14,false,Ui.Muted),Ui.Button("기록 보기",async()=>await Ui.Go(this,new HistoryPage())),Ui.Button("홈으로 이동",async()=>await Ui.Go(this,new MainPage()),false));Ui.Setup(this,"저장 완료",stack);}
}

public class QualityHoldPage : ContentPage
{
    public QualityHoldPage(string? failureCode = null)
    {
        var reason = failureCode switch
        {
            "FACE_NOT_DETECTED" => "얼굴을 찾지 못했어요. 얼굴 전체가 가이드 안에 들어오게 해 주세요.",
            "VIDEO_UNREADABLE" => "영상을 읽을 수 없었어요. 다시 측정해 주세요.",
            "LOW_SIGNAL_QUALITY" => "신호가 약했어요. 밝은 곳에서 움직임 없이 측정해 주세요.",
            null or "" => "신호가 불안정해 심박수·호흡수를 표시하지 않아요.",
            _ => $"분석에 실패했어요. (오류 코드: {failureCode})",
        };
        var stack=Ui.Stack(Ui.Text("측정 품질 확인",12,true,Ui.Teal),Ui.Text("결과를 제공하기 어려워요",24,true),Ui.Note("측정 불가 · 품질 확인 필요",reason,true),Ui.Card(Ui.Stack(Ui.Text("움직임",16,true),Ui.Text("등을 기대고 몸을 편안하게 유지해 주세요."),Ui.Text("조명",16,true),Ui.Text("얼굴 앞쪽을 밝게 하고 역광을 피해 주세요."),Ui.Text("얼굴 위치",16,true),Ui.Text("얼굴 전체와 어깨를 가이드 안에 맞춰 주세요."))),Ui.Button("다시 측정하기",async()=>await Ui.Go(this,new PrepPage())));Ui.Setup(this,"측정 품질 확인",stack);
    }
}

/// <summary>기록: 기간별 측정 목록 (서버 GET /measurements)</summary>
public class HistoryPage : ContentPage
{
    readonly Label periodLabel=Ui.Text("주간 기록",15,true,Ui.Teal);
    readonly VerticalStackLayout list = new() { Spacing = 12 };
    public HistoryPage(){
        var periods=Ui.ThreeButtons(("일간",()=>_=Load("일간")),("주간",()=>_=Load("주간")),("월간",()=>_=Load("월간")));
        var stack=Ui.Stack(Ui.Text("기록",25,true),periods,periodLabel,list,Ui.Button("추이 분석 보기",async()=>await Ui.Go(this,new TrendsPage())),Ui.Button("기간별 건강 리포트 만들기",async()=>await Ui.Go(this,new ReportPage()),false));
        Ui.Setup(this,"기록",stack,true);
        _ = Load("주간");
    }

    async Task Load(string period)
    {
        var today = DateTime.Today;
        var from = period switch { "일간" => today, "월간" => new DateTime(today.Year, today.Month, 1), _ => today.AddDays(-6) };
        periodLabel.Text = $"{period} 기록 · {from:yyyy.MM.dd} – {today:yyyy.MM.dd}";
        list.Children.Clear();
        list.Children.Add(Ui.Text("불러오는 중…", 13, false, Ui.Muted));
        try
        {
            var result = await ApiClient.ListMeasurementsAsync(limit: 50, from: new DateTimeOffset(from), to: new DateTimeOffset(today.AddDays(1)));
            list.Children.Clear();
            if (result.Items.Count == 0) { list.Children.Add(Ui.Note("기록이 없어요", "이 기간에 측정한 기록이 없어요. 측정을 시작해 보세요.")); return; }
            foreach (var item in result.Items)
            {
                var values = item.Status == MeasurementStatus.Completed
                    ? $"심박수 {AppNav.Num(item.HrMean)} BPM · 호흡수 {AppNav.Num(item.RrMean)} 회/분"
                    : MeasurementStatus.ToKorean(item.Status);
                var id = item.MeasurementId;
                list.Children.Add(Ui.Card(Ui.Stack(
                    Ui.Text(AppNav.Local(item.CreatedAt, "M월 d일 (ddd) HH:mm"), 14, true),
                    Ui.Text(values, 14),
                    Ui.Button("기록 상세 보기", async () => await Ui.Go(this, new DetailPage(id)), false))));
            }
            if (result.NextBefore is not null) list.Children.Add(Ui.Text("더 오래된 기록은 기간을 바꿔서 확인해 주세요.", 11, false, Ui.Muted));
        }
        catch (Exception ex) { list.Children.Clear(); list.Children.Add(Ui.Text("기록을 불러오지 못했어요.", 13, false, Ui.Muted)); await AppNav.HandleErrorAsync(this, ex); }
    }
}

/// <summary>추이 분석: 주간·월간은 날짜별 평균, 일간은 오늘의 측정 하나하나</summary>
public class TrendsPage : ContentPage
{
    readonly Label periodCaption=Ui.Text("",12,false,Ui.Muted);
    readonly Label selectedDetail=Ui.Text("그래프의 점을 누르면 값을 볼 수 있어요.",13,true,Ui.Teal);
    readonly TrendChart heartChart=new("BPM");
    readonly TrendChart breathChart=new("회/분");
    List<(string Label, decimal? Hr, decimal? Rr, int Count)> points = new();

    public TrendsPage(){
        heartChart.PointSelected+=SelectPoint;breathChart.PointSelected+=SelectPoint;
        var periods=Ui.ThreeButtons(("일간",()=>_=SetPeriod("일간")),("주간",()=>_=SetPeriod("주간")),("월간",()=>_=SetPeriod("월간")));
        var heartCard=Ui.Card(Ui.Stack(Ui.Text("심박수 · BPM",16,true),heartChart));
        var breathCard=Ui.Card(Ui.Stack(Ui.Text("호흡수 · 회/분",16,true),breathChart));
        var stack=Ui.Stack(Ui.Text("추이 분석",24,true),periods,periodCaption,heartCard,breathCard,Ui.Card(Ui.Stack(Ui.Text("선택한 지점",15,true),selectedDetail)),Ui.Button("건강 리포트 만들기",async()=>await Ui.Go(this,new ReportPage())),Ui.Button("기록 목록으로 돌아가기",async()=>await Ui.Go(this,new HistoryPage()),false));
        Ui.Setup(this,"추이 분석",stack);
        _ = SetPeriod("주간");
    }

    async Task SetPeriod(string period)
    {
        var today = DateTime.Today;
        periodCaption.Text = "불러오는 중…";
        try
        {
            if (period == "일간")
            {
                var list = await ApiClient.ListMeasurementsAsync(limit: 50, from: new DateTimeOffset(today), to: new DateTimeOffset(today.AddDays(1)));
                points = list.Items.Where(i => i.Status == MeasurementStatus.Completed).OrderBy(i => i.CreatedAt)
                    .Select(i => (AppNav.Local(i.CreatedAt, "HH:mm"), i.HrMean, i.RrMean, 1)).ToList();
                periodCaption.Text = $"{today:yyyy.MM.dd} · 일간 · 측정 {points.Count}회";
            }
            else
            {
                var from = period == "월간" ? today.AddDays(-29) : today.AddDays(-6);
                var summary = await ApiClient.GetDailySummaryAsync(from, today);
                points = summary.Items.Select(i => (DateTime.Parse(i.Date).ToString("M/d"), i.HrMean, i.RrMean, i.MeasurementCount)).ToList();
                periodCaption.Text = $"{from:yyyy.MM.dd} – {today:yyyy.MM.dd} · {period} · 기록 있는 날 {points.Count}일";
            }
            var labels = points.Select(p => p.Label).ToArray();
            heartChart.SetData(points.Select(p => (float)(p.Hr ?? 0)).ToArray(), labels);
            breathChart.SetData(points.Select(p => (float)(p.Rr ?? 0)).ToArray(), labels);
            if (points.Count > 0) SelectPoint(points.Count - 1); else selectedDetail.Text = "이 기간에 분석이 끝난 측정이 없어요.";
        }
        catch (Exception ex) { periodCaption.Text = "불러오지 못했어요."; await AppNav.HandleErrorAsync(this, ex); }
    }

    void SelectPoint(int i)
    {
        if (points.Count == 0) return;
        i = Math.Clamp(i, 0, points.Count - 1);
        var p = points[i];
        selectedDetail.Text = $"{p.Label} · 심박수 {AppNav.Num(p.Hr)} BPM · 호흡수 {AppNav.Num(p.Rr)} 회/분" + (p.Count > 1 ? $" (측정 {p.Count}회 평균)" : "");
        heartChart.SelectedIndex = i; breathChart.SelectedIndex = i; heartChart.Invalidate(); breathChart.Invalidate();
    }
}

public sealed class TrendChart : GraphicsView, IDrawable
{
    float[] values; string[] labels; readonly string unit; float min,max; readonly bool autoScale;
    public int SelectedIndex {get;set;}
    public event Action<int>? PointSelected;

    /// <summary>값 범위를 데이터에 맞춰 자동으로 정하는 그래프 (서버 데이터용)</summary>
    public TrendChart(string unit) : this(Array.Empty<float>(), Array.Empty<string>(), unit, 0, 1) { autoScale = true; }

    public TrendChart(float[] values,string[] labels,string unit,float min,float max){this.values=values;this.labels=labels;this.unit=unit;this.min=min;this.max=max;SelectedIndex=Math.Max(0,values.Length-1);Drawable=this;HeightRequest=205;HorizontalOptions=LayoutOptions.Fill;GestureRecognizers.Add(new TapGestureRecognizer{Command=new Command<TappedEventArgs>(e=>{if(this.values.Length==0)return;var p=e?.GetPosition(this);if(p is null)return;float left=32,right=(float)Width-18;int i=(int)Math.Round(Math.Clamp((p.Value.X-left)/Math.Max(1,right-left),0,1)*(this.values.Length-1));SelectedIndex=i;Invalidate();PointSelected?.Invoke(i);})});}

    public void SetData(float[] newValues,string[] newLabels)
    {
        values=newValues;labels=newLabels;
        if(autoScale&&values.Length>0){var lo=values.Min();var hi=values.Max();var pad=Math.Max(2f,(hi-lo)*0.2f);min=MathF.Floor(lo-pad);max=MathF.Ceiling(hi+pad);}
        SelectedIndex=values.Length==0?0:Math.Clamp(SelectedIndex,0,values.Length-1);
        Invalidate();
    }

    public void Draw(ICanvas canvas,RectF dirtyRect)
    {
        float left=32,right=dirtyRect.Width-16,top=18,bottom=dirtyRect.Height-38;
        canvas.StrokeColor=Color.FromArgb("#E1EEEE");canvas.StrokeSize=1;
        for(int g=0;g<4;g++){float y=top+(bottom-top)*g/3;canvas.DrawLine(left,y,right,y);}
        canvas.FontColor=Color.FromArgb("#71858B");canvas.FontSize=11;
        if(values.Length==0){canvas.DrawString("기록이 없어요",left,top,right-left,bottom-top,HorizontalAlignment.Center,VerticalAlignment.Center);return;}
        var range=Math.Max(0.001f,max-min);
        int labelStep=Math.Max(1,(int)Math.Ceiling(values.Length/7.0)); // 점이 많으면 라벨을 듬성듬성
        bool showAllValues=values.Length<=10;
        for(int i=0;i<values.Length;i++)
        {
            float x=left+(right-left)*i/Math.Max(1,values.Length-1);
            canvas.FontColor=Color.FromArgb("#71858B");canvas.FontSize=10;
            if(i%labelStep==0||i==values.Length-1) canvas.DrawString(labels[i],x-21,bottom+8,42,18,HorizontalAlignment.Center,VerticalAlignment.Top);
            float y=bottom-(values[i]-min)/range*(bottom-top);
            if(i>0){float px=left+(right-left)*(i-1)/Math.Max(1,values.Length-1);float py=bottom-(values[i-1]-min)/range*(bottom-top);canvas.StrokeColor=Color.FromArgb("#078B91");canvas.StrokeSize=2.5f;canvas.DrawLine(px,py,x,y);}
            canvas.FillColor=i==SelectedIndex?Color.FromArgb("#163B46"):Color.FromArgb("#078B91");canvas.FillCircle(x,y,i==SelectedIndex?6:4);
            if(showAllValues||i==SelectedIndex){canvas.FontColor=Color.FromArgb("#078B91");canvas.FontSize=11;canvas.DrawString(values[i].ToString("0"),x-13,y-22,26,16,HorizontalAlignment.Center,VerticalAlignment.Center);}
        }
    }
}

/// <summary>측정 기록 상세 (서버 GET /measurements/{id}, /result) + 삭제</summary>
public class DetailPage : ContentPage
{
    readonly Guid measurementId;
    readonly Label dateLabel = Ui.Text("", 13, false, Ui.Muted);
    readonly Label statusLabel = Ui.Text("불러오는 중…", 14, true, Ui.Teal);
    readonly Label segmentLabel = Ui.Text("", 13, false, Ui.Muted);
    readonly (View Card, Label Value, Label Note) hr = Ui.LiveMetric("심박수 · HR", "BPM");
    readonly (View Card, Label Value, Label Note) rr = Ui.LiveMetric("호흡수 · RR", "회/분");

    public DetailPage(Guid measurementId)
    {
        this.measurementId = measurementId;
        var stack=Ui.Stack(Ui.Text("측정 기록 상세",24,true),dateLabel,statusLabel,Ui.TwoColumns(hr.Card, rr.Card),
            Ui.Card(Ui.Stack(Ui.Text("측정 품질",15,true),segmentLabel)),
            Ui.Note("유효 구간이란","측정 영상을 짧은 구간으로 나눠, 신호가 충분한 구간만 결과에 반영해요. 건강 상태의 정상·비정상 판정이 아니에요."),
            Ui.Button("추이 분석 보기",async()=>await Ui.Go(this,new TrendsPage())),
            Ui.Button("이 기록 삭제",async()=>await DeleteAsync(),false),
            Ui.Button("기록 목록으로 돌아가기",async()=>await Ui.Go(this,new HistoryPage()),false));
        Ui.Setup(this,"측정 기록 상세",stack);
        _ = LoadAsync();
    }

    async Task LoadAsync()
    {
        try
        {
            var m = await ApiClient.GetMeasurementAsync(measurementId);
            var r = await ApiClient.GetResultAsync(measurementId);
            dateLabel.Text = AppNav.Local(m.CreatedAt, "yyyy.MM.dd (ddd) HH:mm");
            statusLabel.Text = MeasurementStatus.ToKorean(r.Status);
            hr.Value.Text = AppNav.Num(r.Hr?.MeanValue); rr.Value.Text = AppNav.Num(r.Rr?.MeanValue);
            hr.Note.Text = r.Hr is null ? "결과 없음" : $"유효 {r.Hr.ValidRatio:P0}";
            rr.Note.Text = r.Rr is null ? "결과 없음" : $"유효 {r.Rr.ValidRatio:P0}";
            if (r.Hr is null && r.Rr is null) { segmentLabel.Text = r.Status == MeasurementStatus.Failed ? "분석에 실패한 기록이에요." : "아직 분석 중이에요."; return; }
            var holds = (r.Hr?.Segments ?? new()).Concat(r.Rr?.Segments ?? new()).Count(s => s.Status == "HOLD");
            segmentLabel.Text = $"심박수 유효 구간 {r.Hr?.ValidCount}/{r.Hr?.TotalCount} · 호흡수 유효 구간 {r.Rr?.ValidCount}/{r.Rr?.TotalCount}"
                + (holds > 0 ? $"\n신호가 약해 판단을 보류한 구간 {holds}개" : "");
        }
        catch (Exception ex) { statusLabel.Text = "불러오지 못했어요."; await AppNav.HandleErrorAsync(this, ex); }
    }

    async Task DeleteAsync()
    {
        if (!await DisplayAlertAsync("기록 삭제", "이 측정 기록을 삭제할까요? 삭제하면 되돌릴 수 없어요.", "삭제", "취소")) return;
        try { await ApiClient.DeleteMeasurementAsync(measurementId); await Ui.Go(this, new HistoryPage()); }
        catch (Exception ex) { await AppNav.HandleErrorAsync(this, ex, "삭제하지 못했어요"); }
    }
}

/// <summary>건강 리포트: 기간을 고르면 날짜별 평균으로 요약을 미리 보여준다</summary>
public class ReportPage : ContentPage
{
    readonly Label range=Ui.Text("",14,true,Ui.Teal);
    readonly DatePicker startDate=new(){Date=DateTime.Today.AddDays(-6),Format="yyyy.MM.dd"};
    readonly DatePicker endDate=new(){Date=DateTime.Today,Format="yyyy.MM.dd"};
    readonly Label countLabel = Ui.Text("-", 18, true);
    readonly Label daysLabel = Ui.Text("", 13);
    readonly Label hrRangeLabel = Ui.Text("", 13);
    readonly Label rrRangeLabel = Ui.Text("", 13);
    public ReportPage(){
        var periods=Ui.ThreeButtons(("주간",()=>SetRange(DateTime.Today.AddDays(-6),DateTime.Today)),("월간",()=>SetRange(new DateTime(DateTime.Today.Year,DateTime.Today.Month,1),DateTime.Today)),("직접 선택",()=>{startDate.Focus();}));
        startDate.DateSelected+=(_,_)=>UpdateRange();endDate.DateSelected+=(_,_)=>UpdateRange();
        var dateCard=Ui.Card(Ui.Stack(Ui.Text("기간 선택",14,true),periods,range,Ui.Text("시작일",13,true),startDate,Ui.Text("종료일",13,true),endDate));
        var stack=Ui.Stack(Ui.Text("건강 리포트",24,true),Ui.Text("어떤 기간을 살펴볼까요?",16,true),dateCard,Ui.Card(Ui.Stack(Ui.Text("포함할 측정 기록",14,true),countLabel,daysLabel,hrRangeLabel,rrRangeLabel)),Ui.Button("리포트 미리보기",async()=>await Ui.Go(this,new ReportSummaryPage(Start, End))),Ui.Button("취소",async()=>await Navigation.PopAsync(),false));
        Ui.Setup(this,"건강 리포트",stack);
        UpdateRange();
    }
    DateTime Start => (startDate.Date ?? DateTime.Today).Date;
    DateTime End => (endDate.Date ?? DateTime.Today).Date;
    void SetRange(DateTime start,DateTime end){startDate.Date=start;endDate.Date=end;UpdateRange();}
    void UpdateRange(){if(End<Start)endDate.Date=Start;range.Text=$"{Start:yyyy.MM.dd} – {End:yyyy.MM.dd}";_=LoadPreviewAsync();}

    async Task LoadPreviewAsync()
    {
        countLabel.Text = "불러오는 중…";
        try
        {
            var s = await ApiClient.GetDailySummaryAsync(Start, End);
            var total = s.Items.Sum(i => i.MeasurementCount);
            countLabel.Text = $"분석 완료 {total}회";
            daysLabel.Text = $"기록이 있는 날 {s.Items.Count}일";
            var hrs = s.Items.Where(i => i.HrMean is not null).Select(i => i.HrMean!.Value).ToList();
            var rrs = s.Items.Where(i => i.RrMean is not null).Select(i => i.RrMean!.Value).ToList();
            hrRangeLabel.Text = hrs.Count == 0 ? "심박수 기록 없음" : $"심박수 범위 {hrs.Min():0}–{hrs.Max():0} BPM (날짜별 평균 기준)";
            rrRangeLabel.Text = rrs.Count == 0 ? "호흡수 기록 없음" : $"호흡수 범위 {rrs.Min():0}–{rrs.Max():0} 회/분";
        }
        catch (Exception ex) { countLabel.Text = "불러오지 못했어요."; await AppNav.HandleErrorAsync(this, ex); }
    }
}

public class ReportSummaryPage : ContentPage
{
    readonly DateTime start, end;
    readonly Label hrAvg = Ui.Text("-", 25, true);
    readonly Label rrAvg = Ui.Text("-", 25, true);
    readonly TrendChart heartChart = new("BPM");
    readonly TrendChart breathChart = new("회/분");
    DailySummary? data;

    public ReportSummaryPage(DateTime start, DateTime end)
    {
        this.start = start; this.end = end;
        var stack=Ui.Stack(Ui.Text("건강 리포트 요약",24,true),Ui.Text($"{start:yyyy.MM.dd} – {end:yyyy.MM.dd}",12,false,Ui.Muted),Ui.Card(Ui.Stack(Ui.Text("평균 심박수 · HR",13,false,Ui.Muted),hrAvg,Ui.Text("평균 호흡수 · RR",13,false,Ui.Muted),rrAvg)),Ui.Card(Ui.Stack(Ui.Text("심박수 추이",15,true),heartChart,Ui.Text("호흡수 추이",15,true),breathChart)),Ui.Note("안내","웰니스용 추정치이며 의료 진단이나 치료 판단에 사용할 수 없습니다."),Ui.Button("PDF 생성 및 공유",ExportPdf),Ui.Button("기록으로 돌아가기",async()=>await Ui.Go(this,new HistoryPage()),false));
        Ui.Setup(this,"건강 리포트 요약",stack);
        _ = LoadAsync();
    }

    /// <summary>기간 평균은 날짜별 평균을 그날 측정 횟수로 가중해서 계산 (측정이 많은 날의 비중을 반영)</summary>
    static decimal? WeightedAverage(IEnumerable<DailySummaryItem> items, Func<DailySummaryItem, decimal?> pick)
    {
        var valid = items.Where(i => pick(i) is not null).ToList();
        var count = valid.Sum(i => i.MeasurementCount);
        return count == 0 ? null : Math.Round(valid.Sum(i => pick(i)!.Value * i.MeasurementCount) / count, 1);
    }

    async Task LoadAsync()
    {
        try
        {
            data = await ApiClient.GetDailySummaryAsync(start, end);
            hrAvg.Text = $"{AppNav.Num(WeightedAverage(data.Items, i => i.HrMean), "0.0")} BPM";
            rrAvg.Text = $"{AppNav.Num(WeightedAverage(data.Items, i => i.RrMean), "0.0")} 회/분";
            var labels = data.Items.Select(i => DateTime.Parse(i.Date).ToString("M/d")).ToArray();
            heartChart.SetData(data.Items.Select(i => (float)(i.HrMean ?? 0)).ToArray(), labels);
            breathChart.SetData(data.Items.Select(i => (float)(i.RrMean ?? 0)).ToArray(), labels);
        }
        catch (Exception ex) { await AppNav.HandleErrorAsync(this, ex); }
    }

    async void ExportPdf(){try{
        if (data is null || data.Items.Count == 0) { await DisplayAlertAsync("리포트를 만들 수 없어요", "이 기간에 분석이 끝난 측정이 없어요.", "확인"); return; }
        var path=System.IO.Path.Combine(FileSystem.CacheDirectory,$"WaveEye_Report_{DateTime.Now:yyyyMMdd_HHmmss}.pdf");
        var hr = WeightedAverage(data.Items, i => i.HrMean); var rr = WeightedAverage(data.Items, i => i.RrMean);
#if ANDROID
        using(var doc=new Android.Graphics.Pdf.PdfDocument()){var info=new Android.Graphics.Pdf.PdfDocument.PageInfo.Builder(595,842,1).Create();var page=doc.StartPage(info);var paint=new Android.Graphics.Paint{AntiAlias=true,Color=Android.Graphics.Color.Rgb(22,59,70),TextSize=24};
            page.Canvas!.DrawText("WaveEye 건강 리포트",48,72,paint);paint.TextSize=13;page.Canvas.DrawText($"기간: {start:yyyy.MM.dd} - {end:yyyy.MM.dd}",48,110,paint);page.Canvas.DrawText($"분석 완료 측정 {data.Items.Sum(i=>i.MeasurementCount)}회 · 기록이 있는 날 {data.Items.Count}일",48,138,paint);
            paint.TextSize=18;page.Canvas.DrawText($"평균 심박수: {AppNav.Num(hr,"0.0")} BPM",48,190,paint);page.Canvas.DrawText($"평균 호흡수: {AppNav.Num(rr,"0.0")} 회/분",48,225,paint);
            paint.TextSize=12;float y=275;page.Canvas.DrawText("날짜별 평균",48,y,paint);y+=22;
            foreach(var item in data.Items.TakeLast(20)){page.Canvas.DrawText($"{item.Date}  심박수 {AppNav.Num(item.HrMean,"0.0")} BPM · 호흡수 {AppNav.Num(item.RrMean,"0.0")} 회/분 ({item.MeasurementCount}회)",56,y,paint);y+=20;}
            paint.TextSize=11;page.Canvas.DrawText("웰니스용 추정치이며 의료 진단이나 치료 판단에 사용할 수 없습니다.",48,Math.Min(y+30,800),paint);doc.FinishPage(page);using var fs=File.Create(path);doc.WriteTo(fs);}
#else
        await File.WriteAllTextAsync(path,$"WaveEye 건강 리포트 {start:yyyy.MM.dd}-{end:yyyy.MM.dd}");
#endif
        await Share.Default.RequestAsync(new ShareFileRequest{Title="WaveEye 건강 리포트 PDF",File=new ShareFile(path,"application/pdf")});}
        catch(Exception ex){await DisplayAlertAsync("PDF 내보내기 실패",ex.Message,"확인");}}
}

public class LoginPage : ContentPage
{
    public LoginPage(){
        var email=new Entry{Placeholder="waveeye@example.com",Keyboard=Keyboard.Email,BackgroundColor=Colors.White};
        var password=new Entry{Placeholder="비밀번호",IsPassword=true,BackgroundColor=Colors.White};
        var busy = new ActivityIndicator { Color = Ui.Teal, IsVisible = false, IsRunning = true };
        Button? loginButton = null;
        loginButton = Ui.Button("로그인",async()=>{
            if(string.IsNullOrWhiteSpace(email.Text)||string.IsNullOrWhiteSpace(password.Text)){await DisplayAlertAsync("입력 확인 필요","이메일과 비밀번호를 입력해 주세요.","확인");return;}
            loginButton!.IsEnabled = false; busy.IsVisible = true;
            try { await AuthService.SignInAsync(email.Text, password.Text); AppNav.ShowMain(); }
            catch (ApiException ex) { await DisplayAlertAsync("로그인 실패", ex.Message, "확인"); }
            finally { loginButton.IsEnabled = true; busy.IsVisible = false; }
        });
        var stack=Ui.Stack(Ui.Text("WaveEye",24,true,Ui.Teal),Ui.Text("다시 만나 반가워요",24,true),Ui.Text("내 측정 기록을 이어서 관리해 보세요.",14,false,Ui.Muted),Ui.Card(Ui.Stack(Ui.Text("이메일 (필수)",13,true),email,Ui.Text("비밀번호 (필수)",13,true),password)),busy,loginButton,Ui.Button("회원가입",async()=>await Ui.Go(this,new SignupPage()),false));
        Ui.Setup(this,"로그인",stack);
    }
}

public class SignupPage : ContentPage
{
    public SignupPage(){
        var email=new Entry{Placeholder="waveeye@example.com",Keyboard=Keyboard.Email};
        var pw=new Entry{Placeholder="비밀번호 (6자 이상)",IsPassword=true};
        var terms=new CheckBox();var privacy=new CheckBox();
        var busy = new ActivityIndicator { Color = Ui.Teal, IsVisible = false, IsRunning = true };
        Button? signupButton = null;
        signupButton = Ui.Button("동의하고 회원가입",async()=>{
            if(string.IsNullOrWhiteSpace(email.Text)||string.IsNullOrWhiteSpace(pw.Text)||!terms.IsChecked||!privacy.IsChecked){await DisplayAlertAsync("입력 확인 필요","이메일, 비밀번호와 필수 약관 동의를 확인해 주세요.","확인");return;}
            signupButton!.IsEnabled = false; busy.IsVisible = true;
            try { await AuthService.SignUpAsync(email.Text, pw.Text); await Ui.Go(this,new ProfileSetupPage()); }
            catch (ApiException ex) { await DisplayAlertAsync("회원가입 실패", ex.Message, "확인"); }
            finally { signupButton.IsEnabled = true; busy.IsVisible = false; }
        });
        var stack=Ui.Stack(Ui.Text("계정 만들기",24,true),Ui.Text("나의 리듬을 이어가요",18,true),Ui.Text("기록 관리를 위한 계정 정보를 입력해 주세요.",14,false,Ui.Muted),Ui.Card(Ui.Stack(Ui.Text("이메일 (필수)",13,true),email,Ui.Text("비밀번호 (필수)",13,true),pw)),Ui.Card(Ui.Stack(new HorizontalStackLayout{Children={terms,Ui.Text("[필수] 서비스 이용약관",14)}},new HorizontalStackLayout{Children={privacy,Ui.Text("[필수] 개인정보 수집·이용 동의",14)}})),busy,signupButton,Ui.Button("로그인으로 돌아가기",async()=>await Ui.Go(this,new LoginPage()),false));
        Ui.Setup(this,"회원가입",stack);
    }
}

/// <summary>
/// 프로필(연령대·성별) — 선택 정보. DB 설계상 서버에는 식별 정보를 두지 않으므로 이 기기에만 저장한다.
/// </summary>
static class LocalProfile
{
    public static readonly List<string> AgeOptions = new() { "19세 이하", "20대", "30대", "40대", "50대", "60세 이상" };
    public static readonly List<string> GenderOptions = new() { "여성", "남성", "답변하지 않음" };
    public static Picker AgePicker() => new() { Title = "연령대 선택", ItemsSource = AgeOptions, SelectedItem = Preferences.Default.Get<string?>("profile_age", null) };
    public static Picker GenderPicker() => new() { Title = "성별 선택", ItemsSource = GenderOptions, SelectedItem = Preferences.Default.Get<string?>("profile_gender", null) };
    public static void Save(Picker age, Picker gender)
    {
        if (age.SelectedItem is string a) Preferences.Default.Set("profile_age", a);
        if (gender.SelectedItem is string g) Preferences.Default.Set("profile_gender", g);
    }
}

public class ProfileSetupPage : ContentPage
{
    public ProfileSetupPage(){var age=LocalProfile.AgePicker();var gender=LocalProfile.GenderPicker();var stack=Ui.Stack(Ui.Text("프로필 설정",24,true),Ui.Text("마지막으로, 나를 위한 설정",18,true),Ui.Text("모두 선택 정보예요. 이 기기에만 저장되고 서버로 보내지 않아요.",13,false,Ui.Muted),Ui.Card(Ui.Stack(Ui.Text("연령대 (선택)",14,true),age,Ui.Text("성별 (선택)",14,true),gender)),Ui.Button("설정하고 홈으로",()=>{LocalProfile.Save(age,gender);AppNav.ShowMain();}),Ui.Button("나중에 설정",()=>AppNav.ShowMain(),false));Ui.Setup(this,"프로필 설정",stack);}
}

public class ProfilePage : ContentPage
{
    public ProfilePage(){var stack=Ui.Stack(Ui.Text("마이페이지",24,true),Ui.Card(Ui.Stack(Ui.Text("◉  WaveEye 사용자",16,true),Ui.Text(AuthService.Email ?? "",13,false,Ui.Muted))),Ui.Button("프로필 조회 및 수정",async()=>await Ui.Go(this,new EditProfilePage()),false),Ui.Button("개발용 영상 보관 동의 철회",async()=>await WithdrawDevRetentionAsync(),false),Ui.Button("앱 사용 가이드",async()=>await Ui.Go(this,new GuidePage()),false),Ui.Button("개인정보 및 데이터 보호",async()=>await Ui.Go(this,new PrivacyPage()),false),Ui.Button("고객 지원",async()=>await Ui.Go(this,new SupportPage()),false),Ui.Button("공지사항",async()=>await Ui.Go(this,new NoticesPage()),false),Ui.Button("로그아웃",async()=>{await AuthService.SignOutAsync();AppNav.ShowLogin();},false),Ui.Button("회원 탈퇴",async()=>await DeleteAccountAsync(),false));Ui.Setup(this,"마이페이지",stack,true);}

    async Task WithdrawDevRetentionAsync()
    {
        if (!await DisplayAlertAsync("동의 철회", "개발용 영상 보관 동의를 철회할까요? 보관 중인 영상은 서버에서 곧 삭제돼요.", "철회", "취소")) return;
        try { await ApiClient.WithdrawConsentAsync("DEV_RETENTION"); await DisplayAlertAsync("철회 완료", "보관 중인 영상은 1분 안에 삭제돼요.", "확인"); }
        catch (ApiException ex) when (ex.Code == "CONSENT_NOT_FOUND") { await DisplayAlertAsync("철회할 동의가 없어요", "개발용 영상 보관에 동의한 기록이 없어요.", "확인"); }
        catch (Exception ex) { await AppNav.HandleErrorAsync(this, ex); }
    }

    async Task DeleteAccountAsync()
    {
        if (!await DisplayAlertAsync("회원 탈퇴", "탈퇴하면 측정 기록과 영상, 동의 기록이 모두 영구 삭제되고 되돌릴 수 없어요. 계속할까요?", "탈퇴", "취소")) return;
        if (!await DisplayAlertAsync("마지막 확인", "정말 탈퇴할까요?", "탈퇴하기", "취소")) return;
        try { await ApiClient.DeleteAccountAsync(); AuthService.ClearSession(); await DisplayAlertAsync("탈퇴 완료", "그동안 WaveEye를 이용해 주셔서 감사합니다.", "확인"); AppNav.ShowLogin(); }
        catch (Exception ex) { await AppNav.HandleErrorAsync(this, ex, "탈퇴하지 못했어요"); }
    }
}
public class EditProfilePage : ContentPage
{
    public EditProfilePage(){var age=LocalProfile.AgePicker();var gender=LocalProfile.GenderPicker();var stack=Ui.Stack(Ui.Text("나의 프로필",24,true),Ui.Text("선택 정보를 확인하고 수정할 수 있어요. 이 기기에만 저장돼요.",14,false,Ui.Muted),Ui.Card(Ui.Stack(Ui.Text("이메일",13,true),Ui.Text(AuthService.Email ?? "",14),Ui.Text("연령대 (선택)",13,true),age,Ui.Text("성별 (선택)",13,true),gender)),Ui.Button("변경 내용 저장",async()=>{LocalProfile.Save(age,gender);await Ui.Go(this,new ProfileSavedPage());}),Ui.Button("취소 · 저장하지 않고 돌아가기",async()=>await Navigation.PopAsync(),false));Ui.Setup(this,"프로필 수정",stack);}
}
public class ProfileSavedPage : ContentPage
{
    public ProfileSavedPage(){var stack=Ui.Stack(Ui.Text("✓",44,true,Ui.Teal),Ui.Text("프로필을 저장했어요",24,true),Ui.Note("저장 완료","프로필은 이 기기에만 저장돼요."),Ui.Button("마이페이지로",async()=>await Ui.Go(this,new ProfilePage())));Ui.Setup(this,"프로필",stack);}
}
public class GuidePage : ContentPage
{
    public GuidePage(){var stack=Ui.Stack(Ui.Text("WaveEye 시작 가이드",24,true),Ui.Text("이렇게 측정해 보세요",17,true),Ui.Card(Ui.Stack(Ui.Text("01  측정 전 준비해요",16,true),Ui.Text("밝은 조명 아래, 카메라를 눈높이에 맞춰요. 정면의 얼굴 전체와 상체가 보이게 앉아요."))),Ui.Card(Ui.Stack(Ui.Text("02  편안하게, 가만히 측정해요",16,true),Ui.Text("자연스럽게 호흡하며 말하거나 몸을 크게 움직이지 않아요."))),Ui.Card(Ui.Stack(Ui.Text("03  측정 품질을 확인해요",16,true),Ui.Text("조도와 구도 안내를 확인해요. 품질이 부족하면 환경을 조정해 다시 측정해요."))),Ui.Card(Ui.Stack(Ui.Text("04  결과를 저장하고 돌아봐요",16,true),Ui.Text("결과의 저장 상태를 확인한 뒤 기록에서 이전 측정과 나의 리듬을 살펴봐요."))),Ui.Note("웰니스 안내","의료 진단이나 치료 판단에 사용할 수 없어요."),Ui.Button("마이페이지로 돌아가기",async()=>await Ui.Go(this,new ProfilePage())));Ui.Setup(this,"앱 사용 가이드",stack);}
}
public class PrivacyPage : ContentPage
{
    public PrivacyPage(){var stack=Ui.Stack(Ui.Text("데이터 처리, 확인할 내용을 안내해요",23,true),Ui.Note("정책 검토 중","아래 내용은 실제 구현과 약관 확정 후 제공됩니다.",true),Ui.Card(Ui.Stack(Ui.Text("영상 처리 방식",15,true),Ui.Text("처리 위치와 원본 얼굴·상체 영상의 보관 여부를 확인할 예정이에요."))),Ui.Card(Ui.Stack(Ui.Text("측정값 저장·보관",15,true),Ui.Text("저장 위치, 암호화 방식, 보관 기간과 제3자 제공 여부를 확인할 예정이에요."))),Ui.Card(Ui.Stack(Ui.Text("삭제·문의 절차",15,true),Ui.Text("삭제 요청 방법, 처리 범위와 문의 채널은 정책 확정 후 안내할 예정이에요."))),Ui.Button("마이페이지로 돌아가기",async()=>await Ui.Go(this,new ProfilePage())));Ui.Setup(this,"개인정보 및 데이터 보호",stack);}
}
public class SupportPage : ContentPage
{
    public SupportPage(){var stack=Ui.Stack(Ui.Text("어떤 도움이 필요하세요?",23,true),Ui.Card(Ui.Stack(Ui.Text("카메라 · 측정",15,true),Ui.Text("기기 설정의 카메라 권한과 조명·구도를 확인해 주세요."))),Ui.Card(Ui.Stack(Ui.Text("계정 · 로그인",15,true),Ui.Text("이메일/아이디와 비밀번호 입력값을 다시 확인해 주세요."))),Ui.Card(Ui.Stack(Ui.Text("기록 · 프로필",15,true),Ui.Text("저장 상태를 확인하고 프로필 변경 후 저장을 눌러 주세요."))),Ui.Note("문의 채널 준비 중","공식 연락처와 운영 시간은 아직 정해지지 않았어요."),Ui.Button("앱 사용 가이드 보기",async()=>await Ui.Go(this,new GuidePage())));Ui.Setup(this,"고객 지원",stack);}
}
public class NoticesPage : ContentPage
{
    public NoticesPage(){var stack=Ui.Stack(Ui.Text("WaveEye 소식",24,true),Ui.GuideArt("📣"),Ui.Text("아직 등록된 공지가 없어요",17,true),Ui.Text("새로운 소식이 생기면 이곳에서 안내해 드릴게요.",14,false,Ui.Muted),Ui.Button("마이페이지로 돌아가기",async()=>await Ui.Go(this,new ProfilePage())));Ui.Setup(this,"공지사항",stack);}
}

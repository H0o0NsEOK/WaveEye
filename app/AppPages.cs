using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Media;
using Microsoft.Maui.Controls.Shapes;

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
        var body = new ScrollView { Content=new VerticalStackLayout { Padding=new Thickness(22,18,22,24), Spacing=16, Children={ content } } };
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
}

public class WelcomePage : ContentPage
{
    public WelcomePage(){ Title="WaveEye"; BackgroundColor=Ui.Bg; var logo=new Image{Source="waveeye_logo.png",HeightRequest=76,WidthRequest=76,Aspect=Aspect.AspectFit,HorizontalOptions=LayoutOptions.Center};
        var stack=Ui.Stack(logo,Ui.Text("WaveEye",27,true),Ui.Text("스마트폰 하나로 시작하는 웰니스",14,false,Ui.Muted),Ui.GuideArt("카메라로 만나는 나의 리듬"),Ui.Text("나의 심박과 호흡, 카메라로 가볍게",24,true),Ui.Text("웨어러블 없이 전면 카메라로 심박수와 호흡수를 추정해요. 밝은 조명과 편안한 자세가 도움이 돼요.",14,false,Ui.Muted),Ui.Note("웰니스용 추정치", "의료 진단이나 치료 판단에 사용할 수 없어요."),Ui.Button("로그인으로 이어가기",async()=>await Ui.Go(this,new LoginPage())),Ui.Button("홈 화면 둘러보기 · 테스트",async()=>await Ui.Go(this,new MainPage()),false));
        Content=new ScrollView{Content=new VerticalStackLayout{Padding=new Thickness(24,32),Spacing=16,Children={stack}}}; }
}

public static class HomePage
{
    public static void Build(ContentPage page){
        var hero=Ui.Card(Ui.Stack(Ui.Text("카메라로 만나는 나의 리듬",12,true,Ui.Teal),Ui.Text("오늘의 나를,\n가볍게 확인해요",27,true),Ui.Text("전면 카메라로 심박수와 호흡수를 추정해요. 잠깐의 여유로 나의 리듬을 확인하세요.",14,false,Ui.Muted),Ui.Button("⊙  측정 시작하기",async()=>await Ui.Go(page,new PrepPage()))));
        var metrics=new Grid{ColumnDefinitions={new ColumnDefinition(GridLength.Star),new ColumnDefinition(GridLength.Star)},ColumnSpacing=12};
        metrics.Add(Ui.Card(Ui.Stack(Ui.Text("심박수 · HR",13,false,Ui.Muted),Ui.Text("아직 기록이 없어요",15,true),Ui.Text("첫 측정 후 확인할 수 있어요",11,false,Ui.Muted),Ui.Text("측정 대기",11,false,Ui.Teal))),0,0);
        metrics.Add(Ui.Card(Ui.Stack(Ui.Text("호흡수 · RR",13,false,Ui.Muted),Ui.Text("아직 기록이 없어요",15,true),Ui.Text("첫 측정 후 확인할 수 있어요",11,false,Ui.Muted),Ui.Text("측정 대기",11,false,Ui.Teal))),1,0);
        var content=Ui.Stack(Ui.Text("WaveEye",25,true),Ui.Text("카메라로 만나는 나의 리듬",13,false,Ui.Muted),hero,Ui.Text("최근 측정",18,true),metrics,Ui.Note("측정 안내","밝은 곳에서 편안하게 앉아 측정해 보세요. 같은 환경에서 측정하면 비교하기 좋아요."),Ui.Text("WaveEye의 수치는 웰니스용 추정치예요. 의료 진단이나 치료 판단에 사용할 수 없어요.",11,false,Ui.Muted));
        Ui.Setup(page,"홈",content,true);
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
        var stack=Ui.Stack(Ui.Text("01 / 환경 확인",12,true,Ui.Teal),Ui.Text("나의 리듬을 확인할 준비",24,true),Ui.Text("밝은 곳에 앉아 카메라를 눈높이에 맞춰 주세요. 얼굴 전체와 양쪽 어깨가 가이드 안에 들어오도록 해 주세요.",14,false,Ui.Muted),preview,Ui.Note("카메라 프리뷰","실제 카메라 영상이 표시됩니다. 얼굴·상체 자동 검출과 조도 평가는 아직 연결되지 않았어요."),status,Ui.Button("카메라 권한 및 프리뷰 시작",async()=>await StartPreview()),Ui.Button("측정 시작",async()=>{if(!previewStarted) await StartPreview(); if(previewStarted) await Ui.Go(this,new MeasuringPage());}),Ui.Text("실제 심박수·호흡수 분석은 별도 알고리즘이 필요합니다.",11,false,Ui.Muted));
        Ui.Setup(this,"측정 준비",stack);
    }
    protected override async void OnAppearing(){base.OnAppearing(); await StartPreview();}
    protected override void OnDisappearing(){base.OnDisappearing(); try{camera.StopCameraPreview();}catch{} previewStarted=false;}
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
            previewStarted=true; status.Text="카메라 프리뷰가 실행 중이에요. 조명과 구도는 직접 확인해 주세요.";
        }
        catch(Exception ex){status.Text=$"카메라를 시작하지 못했어요: {ex.Message}";}
    }
}

public class MeasuringPage : ContentPage
{
    readonly CommunityToolkit.Maui.Views.CameraView camera = new() { HeightRequest=300, HorizontalOptions=LayoutOptions.Fill, BackgroundColor=Colors.Black };
    readonly Label timerLabel=Ui.Text("30초 남음",22,true);
    readonly ProgressBar progress=new(){Progress=0,ProgressColor=Ui.Teal};
    readonly Label status=Ui.Text("카메라 프리뷰 시작 중…",13,false,Ui.Muted);
    bool cancelled;
    public MeasuringPage()
    {
        var cameraStage = new Grid { HeightRequest = 300, BackgroundColor = Colors.Black };
        cameraStage.Children.Add(camera);
        cameraStage.Children.Add(new Border { WidthRequest = 218, HeightRequest = 258, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, BackgroundColor = Colors.Transparent, Stroke = Color.FromArgb("#66D5CB"), StrokeThickness = 2, StrokeShape = new RoundRectangle { CornerRadius = 110 }, InputTransparent = true });
        var preview=new Border{Content=cameraStage,Stroke=Ui.Line,StrokeShape=new RoundRectangle{CornerRadius=20},HeightRequest=300,BackgroundColor=Colors.Black};
        var stack=Ui.Stack(Ui.Text("02 / 측정 중",12,true,Ui.Teal),Ui.Text("실시간 측정",25,true),preview,Ui.Text("얼굴은 가이드 안에 · 어깨는 편안하게",13,true,Ui.Ink),timerLabel,progress,status,Ui.Note("상황별 안내","얼굴 이탈 시 가이드 안으로 맞춰 주세요. 조명 변화 시 일정한 밝기를 유지해 주세요."),Ui.Button("측정 중단",async()=>{cancelled=true;try{camera.StopCameraPreview();}catch{}await Navigation.PopAsync();},false));
        Ui.Setup(this,"실시간 측정",stack);
    }
    protected override async void OnAppearing(){base.OnAppearing();cancelled=false;await RunMeasurement();}
    protected override void OnDisappearing(){base.OnDisappearing();cancelled=true;try{camera.StopCameraPreview();}catch{}}
    async Task RunMeasurement()
    {
        try
        {
            var permission=await Permissions.CheckStatusAsync<Permissions.Camera>();
            if(permission!=PermissionStatus.Granted) permission=await Permissions.RequestAsync<Permissions.Camera>();
            if(permission!=PermissionStatus.Granted){status.Text="카메라 권한이 없어 측정을 진행할 수 없어요.";return;}
            var cameras=await camera.GetAvailableCameras(CancellationToken.None);
            camera.SelectedCamera=cameras.FirstOrDefault(c=>c.Position.ToString().Equals("Front",StringComparison.OrdinalIgnoreCase)) ?? cameras.FirstOrDefault();
            if(camera.SelectedCamera is null){status.Text="사용 가능한 카메라가 없어요.";return;}
            await camera.StartCameraPreview(new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token);
            status.Text="카메라 영상 표시 중 · 분석 알고리즘은 아직 연결되지 않았어요.";
            const int total=30;
            for(int remaining=total;remaining>=0;remaining--){if(cancelled)return;timerLabel.Text=$"{remaining}초 남음";progress.Progress=(double)(total-remaining)/total;if(remaining==0)break;await Task.Delay(1000);}
            if(!cancelled){try{camera.StopCameraPreview();}catch{} await Ui.Go(this,new ResultPage());}
        }
        catch(Exception ex){status.Text=$"카메라 또는 측정 흐름 오류: {ex.Message}";}
    }
}

public class ResultPage : ContentPage
{
    public ResultPage(){var grid=new Grid{ColumnDefinitions={new ColumnDefinition(GridLength.Star),new ColumnDefinition(GridLength.Star)},ColumnSpacing=12};grid.Add(Ui.Metric("♡ 심박수 · HR","72","BPM","품질 양호 · 예시"),0,0);grid.Add(Ui.Metric("◌ 호흡수 · RR","16","회/분","품질 양호 · 예시"),1,0);
        var wave=Ui.Card(Ui.Stack(Ui.Text("측정 구간 신호",15,true),Ui.Text("﹏﹏∿﹏﹏∿﹏﹏∿﹏",26,true,Ui.Teal),Ui.Text("시각화 예시 · 실제 원시 데이터나 심전도가 아닙니다.",11,false,Ui.Muted)));
        var stack=Ui.Stack(Ui.Text("03 / 측정 완료",12,true,Ui.Teal),Ui.Text("오늘의 리듬을 확인해 보세요",24,true),Ui.Text("2026.11.05 · 테스트 기록",13,false,Ui.Muted),grid,wave,Ui.Note("결과 안내","이 값은 화면 전환 확인용 예시 데이터예요. 실제 카메라 분석 결과가 아닙니다."),Ui.Button("결과 저장하기",async()=>await Ui.Go(this,new SavedPage())),Ui.Button("다시 측정하기",async()=>await Ui.Go(this,new PrepPage()),false));Ui.Setup(this,"측정 결과",stack);}
}

public class SavedPage : ContentPage
{
    public SavedPage(){var stack=Ui.Stack(Ui.Text("✓",44,true,Ui.Teal),Ui.Text("나의 리듬을 기록했어요",24,true),Ui.Text("테스트 기록 저장 흐름을 확인했어요. 실제 데이터베이스에는 저장되지 않습니다.",14,false,Ui.Muted),Ui.Card(Ui.Stack(Ui.Text("심박수  ·  72 BPM",18,true),Ui.Text("호흡수  ·  16 회/분",18,true),Ui.Text("예시 기록",12,false,Ui.Teal))),Ui.Button("기록 상세 보기",async()=>await Ui.Go(this,new DetailPage())),Ui.Button("홈으로 이동",async()=>await Ui.Go(this,new MainPage()),false));Ui.Setup(this,"저장 완료",stack);}
}

public class QualityHoldPage : ContentPage
{
    public QualityHoldPage(){var stack=Ui.Stack(Ui.Text("측정 품질 확인",12,true,Ui.Teal),Ui.Text("결과를 제공하기 어려워요",24,true),Ui.Text("신호가 불안정해 심박수·호흡수를 표시하지 않아요.",14,false,Ui.Muted),Ui.Note("측정 불가 · 품질 확인 필요","이번 예시에서는 움직임이 감지됐어요. 원인을 확인하고 다시 측정해 주세요.",true),Ui.Card(Ui.Stack(Ui.Text("움직임",16,true),Ui.Text("등을 기대고 몸을 편안하게 유지해 주세요."),Ui.Text("조명",16,true),Ui.Text("얼굴 앞쪽을 밝게 하고 역광을 피해 주세요."),Ui.Text("얼굴 위치",16,true),Ui.Text("얼굴 전체와 어깨를 가이드 안에 맞춰 주세요."))),Ui.Button("다시 측정하기",async()=>await Ui.Go(this,new PrepPage())));Ui.Setup(this,"측정 품질 확인",stack);}
}

public class HistoryPage : ContentPage
{
    readonly Label periodLabel=Ui.Text("주간 기록 · 예시 데이터",15,true,Ui.Teal);
    public HistoryPage(){
        var monthTitle=Ui.Text("2026년 11월",17,true);
        var calendar=Ui.Card(Ui.Stack(monthTitle,Ui.Text("일   월   화   수   목   금   토",12,true,Ui.Muted),Ui.Text("1     2     3     4     5     6     7\n8     9    10   11   12   13   14\n15   16   17   18   19   20   21\n22   23   24   25   26   27   28\n29   30",15,false),Ui.Text("● 기록이 있는 날 · 예시 데이터",11,false,Ui.Teal)));
        var periods=new Grid{ColumnDefinitions={new ColumnDefinition(GridLength.Star),new ColumnDefinition(GridLength.Star),new ColumnDefinition(GridLength.Star)},ColumnSpacing=8};
        periods.Add(Ui.Button("일간",()=>periodLabel.Text="일간 기록 · 2026.11.01",false),0,0);periods.Add(Ui.Button("주간",()=>periodLabel.Text="주간 기록 · 10/26–11/01",false),1,0);periods.Add(Ui.Button("월간",()=>periodLabel.Text="월간 기록 · 2026년 11월",false),2,0);
        var stack=Ui.Stack(Ui.Text("기록",25,true),periods,periodLabel,calendar,Ui.Card(Ui.Stack(Ui.Text("11월 1일 일요일 · 2회",14,true),Ui.Text("09:20  ·  심박수 70 BPM",14),Ui.Text("              호흡수 15 회/분",14),Ui.Text("품질 양호 · 예시 데이터",11,false,Ui.Teal),Ui.Button("기록 상세 보기",async()=>await Ui.Go(this,new DetailPage()),false))),Ui.Button("추이 분석 보기",async()=>await Ui.Go(this,new TrendsPage())),Ui.Button("기간별 건강 리포트 만들기",async()=>await Ui.Go(this,new ReportPage()),false),Ui.Text("기록은 UI 확인용 샘플이며 실제 저장 데이터가 아닙니다.",11,false,Ui.Muted));Ui.Setup(this,"기록",stack,true);
    }
}

public class TrendsPage : ContentPage
{
    readonly Label periodCaption=Ui.Text("2026.10.26 – 11.01 · 예시 데이터",12,false,Ui.Muted);
    readonly Label selectedDetail=Ui.Text("선택한 지점: 11/01 09:20 · 심박수 70 BPM · 호흡수 15 회/분",13,true,Ui.Teal);
    readonly TrendChart heartChart=new(new float[]{76,75,74,72,70},new string[]{"10/26","10/28","10/30","11/01","11/01"},"BPM",70,78);
    readonly TrendChart breathChart=new(new float[]{18,17,16,16,15},new string[]{"10/26","10/28","10/30","11/01","11/01"},"회/분",14,19);
    readonly int[] hr={76,75,74,72,70}; readonly int[] rr={18,17,16,16,15};
    readonly string[] dates={"10/26 09:20","10/28 09:20","10/30 09:20","11/01 09:20","11/01 20:10"};
    public TrendsPage(){
        heartChart.PointSelected+=i=>SelectPoint(i);breathChart.PointSelected+=i=>SelectPoint(i);
        var periods=new Grid{ColumnDefinitions={new ColumnDefinition(GridLength.Star),new ColumnDefinition(GridLength.Star),new ColumnDefinition(GridLength.Star)},ColumnSpacing=8};
        periods.Add(Ui.Button("일간",()=>SetPeriod("일간","2026.11.01"),false),0,0);periods.Add(Ui.Button("주간",()=>SetPeriod("주간","2026.10.26 – 11.01"),false),1,0);periods.Add(Ui.Button("월간",()=>SetPeriod("월간","2026.10.01 – 11.01"),false),2,0);
        var heartCard=Ui.Card(Ui.Stack(Ui.Text("심박수 · BPM",16,true),heartChart));
        var breathCard=Ui.Card(Ui.Stack(Ui.Text("호흡수 · 회/분",16,true),breathChart));
        var stack=Ui.Stack(Ui.Text("추이 분석",24,true),periods,periodCaption,heartCard,breathCard,Ui.Card(Ui.Stack(Ui.Text("선택한 측정 기록",15,true),selectedDetail,Ui.Text("그래프의 점을 누르면 해당 시각의 값으로 바뀝니다. 예시 데이터이며 실제 측정값이 아닙니다.",12,false,Ui.Muted),Ui.Button("선택 기록 상세 보기",async()=>await Ui.Go(this,new DetailPage())))),Ui.Button("건강 리포트 만들기",async()=>await Ui.Go(this,new ReportPage())),Ui.Button("기록 목록으로 돌아가기",async()=>await Ui.Go(this,new HistoryPage()),false));Ui.Setup(this,"추이 분석",stack);
    }
    void SetPeriod(string period,string range){
        periodCaption.Text=$"{range} · {period} · 예시 데이터";
        if(period=="일간") { heartChart.SetData(new float[]{70},new string[]{"11/01"}); breathChart.SetData(new float[]{15},new string[]{"11/01"}); selectedDetail.Text="선택한 지점: 11/01 · 심박수 70 BPM · 호흡수 15 회/분"; }
        else { heartChart.SetData(new float[]{76,75,74,72,70},new string[]{"10/26","10/28","10/30","11/01","11/01"}); breathChart.SetData(new float[]{18,17,16,16,15},new string[]{"10/26","10/28","10/30","11/01","11/01"}); SelectPoint(4); }
    }
    void SelectPoint(int i){i=Math.Clamp(i,0,hr.Length-1);selectedDetail.Text=$"선택한 지점: {dates[i]} · 심박수 {hr[i]} BPM · 호흡수 {rr[i]} 회/분";heartChart.SelectedIndex=i;breathChart.SelectedIndex=i;heartChart.Invalidate();breathChart.Invalidate();}
}

public sealed class TrendChart : GraphicsView, IDrawable
{
    float[] values; string[] labels; readonly string unit; readonly float min,max;
    public int SelectedIndex {get;set;}=4;
    public event Action<int>? PointSelected;
    public void SetData(float[] newValues,string[] newLabels){values=newValues;labels=newLabels;SelectedIndex=Math.Clamp(SelectedIndex,0,values.Length-1);Invalidate();}
    public TrendChart(float[] values,string[] labels,string unit,float min,float max){this.values=values;this.labels=labels;this.unit=unit;this.min=min;this.max=max;Drawable=this;HeightRequest=205;HorizontalOptions=LayoutOptions.Fill;GestureRecognizers.Add(new TapGestureRecognizer{Command=new Command<TappedEventArgs>(e=>{var p=e?.GetPosition(this);if(p is null)return;float left=32,right=(float)Width-18;int i=(int)Math.Round(Math.Clamp((p.Value.X-left)/Math.Max(1,right-left),0,1)*(values.Length-1));SelectedIndex=i;Invalidate();PointSelected?.Invoke(i);})});}
    public void Draw(ICanvas canvas,RectF dirtyRect){float left=32,right=dirtyRect.Width-16,top=18,bottom=dirtyRect.Height-38;canvas.StrokeColor=Color.FromArgb("#E1EEEE");canvas.StrokeSize=1;for(int g=0;g<4;g++){float y=top+(bottom-top)*g/3;canvas.DrawLine(left,y,right,y);}canvas.FontColor=Color.FromArgb("#71858B");canvas.FontSize=10;for(int i=0;i<values.Length;i++){float x=left+(right-left)*i/Math.Max(1,values.Length-1);canvas.DrawString(labels[i],x-21,bottom+8,42,18,HorizontalAlignment.Center,VerticalAlignment.Top);float y=bottom-(values[i]-min)/(max-min)*(bottom-top);if(i>0){float px=left+(right-left)*(i-1)/Math.Max(1,values.Length-1);float py=bottom-(values[i-1]-min)/(max-min)*(bottom-top);canvas.StrokeColor=Color.FromArgb("#078B91");canvas.StrokeSize=2.5f;canvas.DrawLine(px,py,x,y);}canvas.FillColor=i==SelectedIndex?Color.FromArgb("#163B46"):Color.FromArgb("#078B91");canvas.FillCircle(x,y,i==SelectedIndex?6:4);canvas.FontColor=Color.FromArgb("#078B91");canvas.FontSize=11;canvas.DrawString(values[i].ToString("0"),x-13,y-22,26,16,HorizontalAlignment.Center,VerticalAlignment.Center);}}
}

public class DetailPage : ContentPage
{
    public DetailPage(){var grid=new Grid{ColumnDefinitions={new ColumnDefinition(GridLength.Star),new ColumnDefinition(GridLength.Star)},ColumnSpacing=12};grid.Add(Ui.Metric("심박수 · HR","70","BPM","예시 데이터"),0,0);grid.Add(Ui.Metric("호흡수 · RR","15","회/분","예시 데이터"),1,0);var stack=Ui.Stack(Ui.Text("측정 기록 상세",24,true),Ui.Text("2026.11.01 · 09:20",13,false,Ui.Muted),grid,Ui.Note("측정 품질 양호 · 유효 기록","유효 여부는 측정 품질을 뜻하며 건강 상태에 대한 정상·비정상 판정이 아닙니다."),Ui.Card(Ui.Stack(Ui.Text("측정 구간 신호",15,true),Ui.Text("저장된 신호 그래프가 없어요",13,false,Ui.Muted))),Ui.Button("추이 분석 보기",async()=>await Ui.Go(this,new TrendsPage())),Ui.Button("기록 목록으로 돌아가기",async()=>await Ui.Go(this,new HistoryPage()),false));Ui.Setup(this,"측정 기록 상세",stack);}
}

public class ReportPage : ContentPage
{
    readonly Label range=Ui.Text("2026.10.26 – 2026.11.01",14,true,Ui.Teal);
    readonly DatePicker startDate=new(){Date=new DateTime(2026,10,26),Format="yyyy.MM.dd"};
    readonly DatePicker endDate=new(){Date=new DateTime(2026,11,1),Format="yyyy.MM.dd"};
    public ReportPage(){
        var periods=new Grid{ColumnDefinitions={new ColumnDefinition(GridLength.Star),new ColumnDefinition(GridLength.Star),new ColumnDefinition(GridLength.Star)},ColumnSpacing=8};
        periods.Add(Ui.Button("주간",()=>SetRange(DateTime.Today.AddDays(-6),DateTime.Today),false),0,0);periods.Add(Ui.Button("월간",()=>SetRange(new DateTime(DateTime.Today.Year,DateTime.Today.Month,1),DateTime.Today),false),1,0);periods.Add(Ui.Button("직접 선택",()=>{startDate.Focus();},false),2,0);
        startDate.DateSelected+=(_,_)=>UpdateRange();endDate.DateSelected+=(_,_)=>UpdateRange();
        var dateCard=Ui.Card(Ui.Stack(Ui.Text("기간 선택",14,true),periods,range,Ui.Text("시작일",13,true),startDate,Ui.Text("종료일",13,true),endDate));
        var stack=Ui.Stack(Ui.Text("건강 리포트",24,true),Ui.Text("어떤 기간을 살펴볼까요?",16,true),dateCard,Ui.Card(Ui.Stack(Ui.Text("포함할 측정 기록",14,true),Ui.Text("예시 데이터 · 5회",18,true),Ui.Text("기록이 있는 날 4일",13),Ui.Text("심박수 범위 70–76 BPM",13),Ui.Text("호흡수 범위 15–18 회/분",13))),Ui.Note("데이터 확인 완료","PDF에는 샘플 데이터임을 명시합니다. 실제 카메라 분석 결과는 포함하지 않습니다."),Ui.Button("리포트 미리보기",async()=>await Ui.Go(this,new ReportSummaryPage())),Ui.Button("취소",async()=>await Navigation.PopAsync(),false));Ui.Setup(this,"건강 리포트",stack);
    }
    void SetRange(DateTime start,DateTime end){startDate.Date=start;endDate.Date=end;UpdateRange();}
    void UpdateRange(){if(endDate.Date<startDate.Date)endDate.Date=startDate.Date;range.Text=$"{startDate.Date:yyyy.MM.dd} – {endDate.Date:yyyy.MM.dd}";}
}
public class ReportSummaryPage : ContentPage
{
    public ReportSummaryPage(){var stack=Ui.Stack(Ui.Text("건강 리포트 요약",24,true),Ui.Text("2026.10.26 – 11.01 · 예시 데이터",12,false,Ui.Muted),Ui.Card(Ui.Stack(Ui.Text("평균 심박수 · HR",13,false,Ui.Muted),Ui.Text("73.4 BPM",25,true),Ui.Text("평균 호흡수 · RR",13,false,Ui.Muted),Ui.Text("16.4 회/분",25,true))),Ui.Card(Ui.Stack(Ui.Text("심박수 추이",15,true),new TrendChart(new float[]{76,75,74,72,70},new string[]{"10/26","10/28","10/30","11/01","11/01"},"BPM",70,78),Ui.Text("호흡수 추이",15,true),new TrendChart(new float[]{18,17,16,16,15},new string[]{"10/26","10/28","10/30","11/01","11/01"},"회/분",14,19))),Ui.Note("안내","이 PDF는 샘플 데이터로 생성됩니다. 의료 진단이나 치료 판단에 사용할 수 없습니다."),Ui.Button("PDF 생성 및 공유",ExportPdf),Ui.Button("기록으로 돌아가기",async()=>await Ui.Go(this,new HistoryPage()),false));Ui.Setup(this,"건강 리포트 요약",stack);}
    async void ExportPdf(){try{var path=System.IO.Path.Combine(FileSystem.CacheDirectory,$"WaveEye_Report_{DateTime.Now:yyyyMMdd_HHmmss}.pdf");
#if ANDROID
        using(var doc=new Android.Graphics.Pdf.PdfDocument()){var info=new Android.Graphics.Pdf.PdfDocument.PageInfo.Builder(595,842,1).Create();var page=doc.StartPage(info);var paint=new Android.Graphics.Paint{AntiAlias=true,Color=Android.Graphics.Color.Rgb(22,59,70),TextSize=24};page.Canvas.DrawText("WaveEye 건강 리포트",48,72,paint);paint.TextSize=13;page.Canvas.DrawText("기간: 2026.10.26 - 2026.11.01",48,110,paint);page.Canvas.DrawText("샘플 데이터 · 실제 측정값이 아닙니다",48,138,paint);paint.TextSize=18;page.Canvas.DrawText("평균 심박수: 73.4 BPM",48,190,paint);page.Canvas.DrawText("평균 호흡수: 16.4 회/분",48,225,paint);paint.TextSize=14;page.Canvas.DrawText("심박수 추이: 76, 75, 74, 72, 70 BPM",48,285,paint);page.Canvas.DrawText("호흡수 추이: 18, 17, 16, 16, 15 회/분",48,320,paint);paint.TextSize=11;page.Canvas.DrawText("본 자료는 UI 검증용 예시이며 의료 진단용이 아닙니다.",48,390,paint);doc.FinishPage(page);using var fs=File.Create(path);doc.WriteTo(fs);}
#else
        await File.WriteAllTextAsync(path,"WaveEye 건강 리포트 - 예시 데이터");
#endif
        await Share.Default.RequestAsync(new ShareFileRequest{Title="WaveEye 건강 리포트 PDF",File=new ShareFile(path,"application/pdf")});}
        catch(Exception ex){await DisplayAlertAsync("PDF 내보내기 실패",ex.Message,"확인");}}
}

public class LoginPage : ContentPage
{
    public LoginPage(){var email=new Entry{Placeholder="waveeye@example.com",Keyboard=Keyboard.Email,BackgroundColor=Colors.White};var password=new Entry{Placeholder="비밀번호",IsPassword=true,BackgroundColor=Colors.White};var stack=Ui.Stack(Ui.Text("WaveEye",24,true,Ui.Teal),Ui.Text("다시 만나 반가워요",24,true),Ui.Text("내 측정 기록을 이어서 관리해 보세요.",14,false,Ui.Muted),Ui.Card(Ui.Stack(Ui.Text("이메일 또는 아이디 (필수)",13,true),email,Ui.Text("비밀번호 (필수)",13,true),password)),Ui.Note("입력 예시","실제 계정 인증은 연결되어 있지 않습니다."),Ui.Button("로그인 · 테스트",async()=>{if(string.IsNullOrWhiteSpace(email.Text)||string.IsNullOrWhiteSpace(password.Text)){await DisplayAlertAsync("입력 확인 필요","이메일과 비밀번호를 입력해 주세요.","확인");return;}await Ui.Go(this,new MainPage());}),Ui.Button("회원가입",async()=>await Ui.Go(this,new SignupPage()),false),Ui.Button("홈 화면으로 돌아가기",async()=>await Ui.Go(this,new MainPage()),false));Ui.Setup(this,"로그인",stack);}
}

public class SignupPage : ContentPage
{
    public SignupPage(){var email=new Entry{Placeholder="waveeye@example.com",Keyboard=Keyboard.Email};var pw=new Entry{Placeholder="비밀번호",IsPassword=true};var terms=new CheckBox();var privacy=new CheckBox();var stack=Ui.Stack(Ui.Text("계정 만들기",24,true),Ui.Text("나의 리듬을 이어가요",18,true),Ui.Text("기록 관리를 위한 계정 정보를 입력해 주세요.",14,false,Ui.Muted),Ui.Card(Ui.Stack(Ui.Text("이메일 (필수)",13,true),email,Ui.Text("비밀번호 (필수)",13,true),pw)),Ui.Card(Ui.Stack(new HorizontalStackLayout{Children={terms,Ui.Text("[필수] 서비스 이용약관",14)}},new HorizontalStackLayout{Children={privacy,Ui.Text("[필수] 개인정보 수집·이용 동의",14)}})),Ui.Button("동의하고 회원가입 · 테스트",async()=>{if(string.IsNullOrWhiteSpace(email.Text)||string.IsNullOrWhiteSpace(pw.Text)||!terms.IsChecked||!privacy.IsChecked){await DisplayAlertAsync("입력 확인 필요","이메일, 비밀번호와 필수 약관 동의를 확인해 주세요.","확인");return;}await Ui.Go(this,new ProfileSetupPage());}),Ui.Button("로그인으로 돌아가기",async()=>await Ui.Go(this,new LoginPage()),false));Ui.Setup(this,"회원가입",stack);}
}

public class ProfileSetupPage : ContentPage
{
    public ProfileSetupPage(){var stack=Ui.Stack(Ui.Text("프로필 설정",24,true),Ui.Text("마지막으로, 나를 위한 설정",18,true),Ui.Text("모두 선택 정보예요. 입력하지 않아도 다음으로 넘어갈 수 있어요.",13,false,Ui.Muted),Ui.Card(Ui.Stack(Ui.Text("연령대 (선택)",14,true),new Picker{Title="연령대 선택",ItemsSource=new List<string>{"19세 이하","20대","30대","40대","50대","60세 이상"}},Ui.Text("성별 (선택)",14,true),new Picker{Title="성별 선택",ItemsSource=new List<string>{"여성","남성","답변하지 않음"}})),Ui.Button("설정하고 홈으로",async()=>await Ui.Go(this,new MainPage())),Ui.Button("나중에 설정",async()=>await Ui.Go(this,new MainPage()),false));Ui.Setup(this,"프로필 설정",stack);}
}

public class ProfilePage : ContentPage
{
    public ProfilePage(){var stack=Ui.Stack(Ui.Text("마이페이지",24,true),Ui.Card(Ui.Stack(Ui.Text("◉  WaveEye 사용자",16,true),Ui.Text("waveeye@example.com",13,false,Ui.Muted),Ui.Text("예시 계정 · 실제 로그인 정보가 아닙니다.",11,false,Ui.Teal))),Ui.Button("프로필 조회 및 수정",async()=>await Ui.Go(this,new EditProfilePage()),false),Ui.Button("앱 사용 가이드",async()=>await Ui.Go(this,new GuidePage()),false),Ui.Button("개인정보 및 데이터 보호",async()=>await Ui.Go(this,new PrivacyPage()),false),Ui.Button("고객 지원",async()=>await Ui.Go(this,new SupportPage()),false),Ui.Button("공지사항",async()=>await Ui.Go(this,new NoticesPage()),false),Ui.Button("로그아웃",async()=>await Ui.Go(this,new WelcomePage()),false));Ui.Setup(this,"마이페이지",stack,true);}
}
public class EditProfilePage : ContentPage
{
    public EditProfilePage(){var age=new Picker{Title="연령대 선택",ItemsSource=new List<string>{"19세 이하","20대","30대","40대","50대","60세 이상"}};var gender=new Picker{Title="성별 선택",ItemsSource=new List<string>{"여성","남성","답변하지 않음"}};var stack=Ui.Stack(Ui.Text("나의 프로필",24,true),Ui.Text("선택 정보를 확인하고 수정할 수 있어요.",14,false,Ui.Muted),Ui.Card(Ui.Stack(Ui.Text("이메일",13,true),Ui.Text("waveeye@example.com",14),Ui.Text("연령대 (선택)",13,true),age,Ui.Text("성별 (선택)",13,true),gender)),Ui.Button("변경 내용 저장",async()=>await Ui.Go(this,new ProfileSavedPage())),Ui.Button("취소 · 저장하지 않고 돌아가기",async()=>await Navigation.PopAsync(),false));Ui.Setup(this,"프로필 수정",stack);}
}
public class ProfileSavedPage : ContentPage
{
    public ProfileSavedPage(){var stack=Ui.Stack(Ui.Text("✓",44,true,Ui.Teal),Ui.Text("프로필을 저장했어요",24,true),Ui.Note("저장 완료","이 화면은 UI 확인용입니다. 실제 프로필 데이터는 저장되지 않습니다."),Ui.Button("마이페이지로",async()=>await Ui.Go(this,new ProfilePage())));Ui.Setup(this,"프로필",stack);}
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

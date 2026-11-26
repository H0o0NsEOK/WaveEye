namespace WaveEye.Pages;

/// <summary>
/// AI 해설 카드(POST /reports/ai-summary, 재홍 지시문 v6 · Claude). 리포트 요약 화면과 기록 탭 "기간 별 AI리포트"가 같이 쓴다.
/// 상태: 처음(버튼) → 불러오는 중 → 결과 / 오류(다시 시도).
/// 동의가 없으면(403 AI_CONSENT_REQUIRED) 그 자리에서 동의 팝업 → 동의하면 기록하고 한 번 더 부른다. 해설 내용은 로그에 남기지 않는다.
/// </summary>
public sealed class AiSummaryCard : ContentView
{
    readonly Func<Page?> page;
    DateTime from, to;
    IReadOnlyCollection<DateTime>? dates;   // 기록 탭에서 하루씩 고른 날짜(있으면 from·to 대신 씀)
    bool wholeMonth;                        // [이번 달 전체 선택]으로 고름 → 서버가 "이번 달"로 해설하고 지난달과 비교
    bool busy;

    /// <param name="page">동의 팝업을 띄울 화면(기록 탭처럼 화면 안의 부품이면 그 탭 화면)</param>
    public AiSummaryCard(Func<Page?> page, DateTime from, DateTime to)
    {
        this.page = page;
        this.from = from.Date;
        this.to = to.Date;
        ShowIdle();
    }

    /// <summary>고른 날짜로(기록 탭 달력에서 하루씩). wholeMonth = [이번 달 전체 선택]으로 고른 그대로인지</summary>
    public AiSummaryCard(Func<Page?> page, IReadOnlyCollection<DateTime> dates, bool wholeMonth = false)
    {
        this.page = page;
        this.dates = dates.Select(d => d.Date).ToList();
        this.wholeMonth = wholeMonth;
        ShowIdle();
    }

    /// <summary>기간을 바꾼다(처음 상태로 돌아감)</summary>
    public void SetPeriod(DateTime from, DateTime to)
    {
        this.from = from.Date;
        this.to = to.Date;
        dates = null;
        wholeMonth = false;
        ShowIdle();
    }

    Task<AiSummary> Fetch() => dates is { } d ? ApiClient.GetAiSummaryAsync(d, wholeMonth) : ApiClient.GetAiSummaryAsync(from, to);

    static View Frame(View body) => Ui.Card(Ui.V(10,
            Ui.H(8, Icons.Get("info", 18, C.RrBlue), Ui.Text("AI 해설", LargeText.On ? 18 : 15, C.Ink, true)), body),   // 제목: 큰 글씨 모드는 조금 더(15+4 → 18+4)
        C.InfoBg, Colors.Transparent, 20, new Thickness(20, 16));

    void ShowIdle() =>
        Content = Frame(Ui.V(10,
            Ui.Text("이 기간의 기록을 AI가 쉬운 말로 요약해 드려요.", 13, C.Body, false, 1.45),
            new ActionButton("AI 해설 보기", false, null, 44).OnClick(() => _ = LoadAsync())));

    void ShowLoading() =>
        Content = Frame(Ui.H(10,
            new ActivityIndicator { IsRunning = true, Color = C.RrBlue, WidthRequest = 20, HeightRequest = 20 },
            Ui.Text("기록을 읽고 있어요", 13, C.Body)));

    void ShowResult(AiSummary s) =>
        Content = Frame(Ui.V(10,
            Ui.Text(s.Summary, 14, C.Ink, false, 1.6),
            Ui.Caption("AI가 측정 기록을 요약한 것으로, 의료 진단이 아니에요.")));

    void ShowError(string message) =>
        Content = Frame(Ui.V(10,
            Ui.Text(message, 13, C.Body, false, 1.45),
            new ActionButton("다시 시도", false, "refresh", 44).OnClick(() => _ = LoadAsync())));

    /// <summary>해설 불러오기(버튼을 누르지 않고 바로 시작할 때도 쓴다)</summary>
    public async Task LoadAsync()
    {
        if (busy) return;
        busy = true;
        ShowLoading();
        try
        {
            ShowResult(await GetWithConsentAsync());
        }
        catch (OperationCanceledException)
        {
            ShowIdle();   // 동의 팝업에서 취소
        }
        catch (ApiException ex)
        {
            AppLog.Warn($"ai summary failed: {ex.Code}");
            ShowError(ex.Code switch
            {
                "AI_SUMMARY_LIMIT" => ex.Message,
                "AI_SUMMARY_UNAVAILABLE" => "지금은 AI 해설을 만들 수 없어요. 잠시 후 다시 시도해 주세요.",
                "NETWORK_ERROR" or "TIMEOUT" => ex.Message,
                _ => "AI 해설을 불러오지 못했어요. 잠시 후 다시 시도해 주세요.",
            });
        }
        catch (Exception ex)
        {
            AppLog.Warn($"ai summary failed: {ex.GetType().Name}");
            ShowError("AI 해설을 불러오지 못했어요. 잠시 후 다시 시도해 주세요.");
        }
        finally
        {
            busy = false;
        }
    }

    async Task<AiSummary> GetWithConsentAsync()
    {
        try
        {
            return await Fetch();
        }
        catch (ApiException ex) when (ex.Code == "AI_CONSENT_REQUIRED")
        {
            var p = page() ?? throw new OperationCanceledException();
            bool agree = await Dialog.ConfirmAsync(p, LegalTexts.AiSummaryTitle, LegalTexts.AiSummaryConsent, "동의하고 보기", "취소");
            if (!agree) throw new OperationCanceledException();
            ShowLoading();
            await ApiClient.GiveConsentAsync(ServerErrors.AiSummary, LegalTexts.AiSummaryVersion);
            return await Fetch();
        }
    }
}

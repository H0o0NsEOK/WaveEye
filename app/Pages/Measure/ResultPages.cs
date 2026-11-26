namespace WaveEye.Pages;

/// <summary>[피그마 17] 측정 결과(저장 전).</summary>
public sealed class ResultPage : WePage
{
    readonly MeasurementRecord record;
    readonly ActionButton save = new("결과 저장하기");
    readonly ContentView context = new();
    readonly NoteEditor note;   // 지금 상황·컨디션(선택, 2026-11-25)
    bool saved, refreshed;

    /// <summary>나의 평소와 비교 카드(간격까지 한 상자에 넣어 카드가 없으면 상자째 비운다)</summary>
    void RenderContext()
    {
        var card = Widgets.ContextCard(record);
        context.Content = card is null ? null : Ui.V(0, Ui.Gap(12), card);
        context.IsVisible = card is not null;
    }

    /// <summary>
    /// 기록 목록을 아직 한 번도 받지 않았으면(예: 측정 알림을 눌러 바로 측정) 평소 값을 계산할 수 없으므로 한 번 받아 와서 카드를 다시 그린다.
    /// </summary>
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (refreshed || !AppConfig.UseServer || AppServices.Records.All(AppServices.UserEmail).Count > 1) return;
        refreshed = true;
        try { await AppServices.Records.RefreshAsync(); RenderContext(); }
        catch (Exception ex) { AppLog.Info($"history not loaded for context: {ex.Message}"); }
    }

    public ResultPage(MeasurementRecord record)
    {
        this.record = record;
        var signal = Ui.Card(Ui.V(10,
                Ui.Text("측정 구간 신호", 15, C.Ink, true),
                new WaveView(),
                Ui.Text("카메라 기반 신호 변화의 개념도예요. 실제 원시 데이터나 심전도(ECG)가 아니에요.", 12, C.Body, false, 1.5)),
            C.Surface, C.Line, 24, new Thickness(20, 18));

        // 측정 안정도: 낮은 값이 있으면 다시 측정 안내, 안정도를 표시했다면 뜻풀이 한 줄
        var stabilityNotes = new VerticalStackLayout { Spacing = 0 };
        if (Widgets.GuideNote(record) is { } guideNote) { stabilityNotes.Add(Ui.Gap(12)); stabilityNotes.Add(guideNote); }
        if (record.HasSegmentCounts) { stabilityNotes.Add(Ui.Gap(10)); stabilityNotes.Add(Widgets.StabilityCaption()); }
        RenderContext();

        // 심박·호흡 바로 아래에 측정 메모(상황·컨디션). [결과 저장하기]를 누를 때 함께 저장한다
        note = new NoteEditor(record, "지금 상태를 남겨 보세요");

        // 제목 부분 간격을 줄여(8·8·14·14 → 4·4·6·10) 메모 칸이 첫 화면에 더 보이게(2026-11-25)
        var content = Ui.V(0,
            Ui.Gap(4), Ui.Eyebrow("03 / 측정 완료"), Ui.Gap(4), Ui.Title("오늘의 리듬을 확인해 보세요", 22), Ui.Gap(6),
            Ui.Text(Widgets.DateLong(record.MeasuredAt), 13, C.Body), Ui.Gap(10),
            Widgets.MetricPair(record, true, "BPM", "품질 양호", showStability: true), Ui.Gap(12), note,
            stabilityNotes, context, Ui.Gap(16),
            signal, Ui.Gap(18),
            Ui.Body("이 결과는 카메라 기반 웰니스 추정값이에요. 의료적 진단이나 치료 판단에 사용할 수 없어요."));

        save.Clicked += async (_, _) => await SaveAsync();
        var bottom = Ui.V(10, save, new ActionButton("다시 측정하기", false).OnClick(() => _ = RemeasureAsync()));
        Content = Ui.Screen(Ui.TopBar("측정 결과", () => _ = LeaveAsync()), content, bottom);
    }

    async Task SaveAsync()
    {
        save.Enabled = false;
        try
        {
            await AppServices.Records.SaveAsync(AppServices.UserEmail, record);
            saved = true;
            await SaveNoteAsync();
            await Nav.Replace(new SavedPage(record));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"save failed: {ex}");
            save.Enabled = true;
            // 핵심 측정 플로우: 저장 실패 시 결과를 유지하고 재시도
            await Notify("저장하지 못했어요", "측정 결과는 그대로 있어요. 잠시 후 다시 저장해 주세요.");
        }
    }

    /// <summary>
    /// 고른 메모가 있으면 저장(PUT /measurements/{id}/note). 측정 결과는 이미 저장돼 있으므로 메모 저장에 실패해도
    /// 저장 흐름은 막지 않고 알려만 준다(기록 상세에서 다시 남길 수 있음).
    /// </summary>
    async Task SaveNoteAsync()
    {
        if (!note.HasSelection) return;
        try
        {
            await AppServices.Records.SaveNoteAsync(AppServices.UserEmail, record, note.SelectedTags, note.Condition);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"note save failed: {(ex as ApiException)?.Code ?? ex.GetType().Name}");
            await Notify("메모를 저장하지 못했어요", "측정 결과는 저장됐어요. 상황·컨디션은 기록 상세에서 다시 남길 수 있어요.");
        }
    }

    /// <summary>
    /// 다시 측정하기: 저장하지 않은 결과면 나가기와 같은 규칙으로 확인한 뒤 서버 기록을 지우고 준비 화면으로 간다.
    /// (결과는 측정이 끝나는 순간 이미 서버에 저장돼 있어서, 그냥 넘어가면 "저장하기"를 누르지 않은 결과가 기록에 남았다 — 2026-11-19 점검에서 발견)
    /// </summary>
    async Task RemeasureAsync()
    {
        if (!saved)
        {
            bool again = await Dialog.ConfirmAsync(this, "이번 결과는 저장하지 않고 다시 측정할까요?",
                "다시 측정하면 이번 측정 결과는 기록에 남지 않아요.", "다시 측정", "돌아가기");
            if (!again) return;
            try { await AppServices.Records.DeleteAsync(AppServices.UserEmail, record); }
            catch (Exception ex) { AppLog.Warn($"discard failed: {ex.Message}"); }
        }
        await Nav.Replace(new PrepPage(useServer: !record.OnDevice));
    }

    /// <summary>미저장 상태로 나가려 하면 반드시 확인한다.</summary>
    async Task LeaveAsync()
    {
        if (saved) { await MainTabsPage.GoHomeAsync(); return; }
        bool leave = await Dialog.ConfirmAsync(this, "결과를 저장하지 않고 나가시겠어요?", "저장하지 않으면 이번 측정 결과는 기록에 남지 않아요.", "저장하지 않고 나가기", "돌아가기", DialogTone.Danger);
        if (!leave) return;
        // 결과는 이미 서버에 저장돼 있으므로(서버 분석·휴대폰 분석 모두), "저장 안 함"은 서버 기록 삭제로 처리한다.
        try { await AppServices.Records.DeleteAsync(AppServices.UserEmail, record); }
        catch (Exception ex) { AppLog.Warn($"discard failed: {ex.Message}"); }
        await MainTabsPage.GoHomeAsync();
    }

    protected override bool OnBackButtonPressed()
    {
        if (Dialog.TryDismiss(this)) return true;
        _ = LeaveAsync();
        return true;
    }
}

/// <summary>[피그마 18] 저장 완료.</summary>
public sealed class SavedPage : WePage
{
    readonly MeasurementRecord record;
    readonly ShareSheet share;   // 결과지 공유 시트(기록 상세와 같이 씀, Pages/Measure/ShareSheet.cs)

    public SavedPage(MeasurementRecord record)
    {
        this.record = record;
        var check = Ui.IconBadge("check", 76, 36, C.Teal, C.Mint, 38);
        check.HorizontalOptions = LayoutOptions.Center;
        var info = Ui.Card(Ui.V(8,
                Ui.H(10, Icons.Get("bookmark-check", 22, C.RrBlue), Ui.Text("오늘의 측정이 기록에 추가됐어요", 15, C.Ink, true)),
                Ui.Text("카메라 기반 웰니스 추정값으로, 의료 진단이나 치료 판단에 사용할 수 없어요.", 12, C.Body, false, 1.5)),
            C.InfoBg, Colors.Transparent, 18, new Thickness(18, 16));

        var content = Ui.V(0,
            Ui.Gap(28), check, Ui.Gap(24),
            Ui.Text("나의 리듬을 기록했어요", 27, C.Ink, true, 1.3, TextAlignment.Center), Ui.Gap(10),
            Ui.Text("측정 기록 저장이 완료됐어요. 기록에서 오늘의 결과를 다시 확인해 보세요.", 13, C.Body, false, 1.5, TextAlignment.Center),
            Ui.Gap(28), Ui.Text(Widgets.DateLong(record.MeasuredAt), 14, C.Body), Ui.Gap(14),
            Widgets.MetricPair(record, true, "BPM", "품질 양호"), Ui.Gap(16), info);
        // 결과 화면에서 저장한 측정 메모(상황·컨디션)를 보기만(고치기는 기록 상세). 없으면 자리 없음(2026-11-25)
        if (NoteEditor.Summary(record) is { } noteCard)
        {
            int at = content.Children.IndexOf(info);
            content.Children.Insert(at, noteCard);
            content.Children.Insert(at + 1, Ui.Gap(12));
        }

        // [상세 보기] [결과지 공유하기] 나란히 + [홈으로 이동] (2026-11-24 결과지 공유)
        var bottom = Ui.V(10,
            Ui.Columns(10,
                new ActionButton("상세 보기").OnClick(() => _ = OpenDetailAsync(record)),
                // 큰 글씨 모드는 아이콘 없이 짧게(반 칸에 글자가 잘렸음, 2026-11-26)
                (LargeText.On ? new ActionButton("결과 공유하기") : new ActionButton("결과지 공유하기", true, "share")).OnClick(() => _ = share!.OpenAsync())),
            new ActionButton("홈으로 이동", false).OnClick(() => _ = MainTabsPage.GoHomeAsync()));
        var root = Ui.Screen(Ui.TopBar("저장 완료", () => { if (!share!.Close()) _ = MainTabsPage.GoHomeAsync(); }), content, bottom);
        share = new ShareSheet(root, record, Notify);
        Content = root;
        Loaded += async (_, _) => await AskInactivityOnceAsync();
    }

    /// <summary>
    /// 잊지 않게 알림(2026-11-25): 첫 결과 저장 뒤 한 번만, 알림 권한이 없으면 먼저 우리 말로 이유를 설명하고 허용을 묻는다
    /// (안드로이드 13 이상은 권한이 없으면 예약해도 알림이 뜨지 않는다). [괜찮아요]를 고르면 이 알림을 끈다.
    /// </summary>
    async Task AskInactivityOnceAsync()
    {
        try
        {
            if (!await InactivityReminder.ShouldAskAsync()) return;
            InactivityReminder.MarkAsked();
            bool yes = await Dialog.ConfirmAsync(this, "측정을 잊지 않게 알려 드릴까요?",
                "3일 넘게 측정을 쉬면 저녁 8시에 한 번 알려 드려요.\n내 정보 → 측정 알림에서 언제든 끌 수 있어요.", "알림 받기", "괜찮아요");
            if (!yes) { InactivityReminder.SetEnabled(false); return; }
            await MeasureReminder.EnsurePermissionAsync();
        }
        catch (Exception ex) { AppLog.Warn($"inactivity ask failed: {ex.Message}"); }
    }

    static async Task OpenDetailAsync(MeasurementRecord record)
    {
        await MainTabsPage.GoHomeAsync(MainTabsPage.TabHistory);
        await Nav.Push(new RecordDetailPage(record));
    }

    protected override bool OnBackButtonPressed()
    {
        if (Dialog.TryDismiss(this) || share.Close()) return true;
        _ = MainTabsPage.GoHomeAsync();
        return true;
    }
}

/// <summary>[피그마 19] 측정 품질 확인(판단 보류): 수치 대신 원인과 해결 방법을 안내.</summary>
public sealed class QualityHoldPage : WePage
{
    /// <param name="useServer">서버 분석 흐름(숨은 화면)에서 왔으면 true → '다시 측정하기'도 서버 분석 준비 화면으로</param>
    public QualityHoldPage(string reason, bool useServer = false)
    {
        var items = new (string code, string icon, string title, string body)[]
        {
            (HoldReason.ExcessiveMotion, "move", "움직임", "등을 기대고 몸을 편안하게 유지해 주세요."),
            (HoldReason.LowLight, "sun", "조명", "얼굴 앞쪽을 밝게 하고, 역광을 피해 주세요."),
            (HoldReason.FaceNotDetected, "scan", "얼굴 위치", "얼굴 전체와 어깨를 가이드 안에 맞춰 주세요."),
            (HoldReason.LowSnr, "signal", "신호 부족", "얼굴을 가리지 말고, 환경과 자세를 조정한 뒤 다시 측정해 주세요."),
        };
        string detectedKey = reason == HoldReason.FrameDrop ? HoldReason.LowSnr : reason;
        var detected = items.FirstOrDefault(i => i.code == detectedKey);
        if (detected.code is null) detected = items[3];

        var list = new VerticalStackLayout { Spacing = 10 };
        foreach (var it in items.OrderBy(i => i.code == detected.code ? 0 : 1))
        {
            bool hit = it.code == detected.code;
            var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 14 };
            row.Add(Icons.Get(it.icon, 24, hit ? C.Amber : C.Body), 0, 0);
            row.Add(Ui.V(4, Ui.Text(it.title, 15, C.Ink, true), Ui.Text(it.body, 12, C.Body, false, 1.5)), 1, 0);
            var tag = Ui.Text(hit ? "감지됨" : "점검 항목", 11, hit ? C.Amber : C.Body, true);
            tag.VerticalOptions = LayoutOptions.Start;
            row.Add(tag, 2, 0);
            list.Add(Ui.Card(row, hit ? C.AmberBg : C.Surface, hit ? C.AmberLine : C.Line, 18, new Thickness(18, 16)));
        }

        var content = Ui.V(0,
            Ui.Gap(8), Ui.Eyebrow("판단 보류 · 다시 측정이 필요해요"), Ui.Gap(8),
            Ui.Title("결과를 제공하기 어려워요", 24), Ui.Gap(8),
            Ui.Body("신호가 불안정해 심박수·호흡수를 표시하지 않아요."), Ui.Gap(18),
            Ui.AmberCard("alert", "측정 불가 · 품질 확인 필요", $"이번 측정에서는 {detected.title} 문제가 감지됐어요."),
            Ui.Gap(22), Ui.Text("원인을 확인하고 다시 측정해 주세요", 15, C.Ink, true), Ui.Gap(12),
            list, Ui.Gap(14),
            Ui.Caption("나머지 항목은 점검을 위한 안내예요. 모든 문제가 동시에 감지된 것은 아니에요."));

        var bottom = Ui.V(10,
            new ActionButton("다시 측정하기").OnClick(() => _ = Nav.Replace(new PrepPage(useServer))),
            Ui.FootNote("환경과 자세를 조정한 뒤 다시 시작해 주세요."));
        Content = Ui.Screen(Ui.TopBar("측정 품질 확인", () => _ = MainTabsPage.GoHomeAsync()), content, bottom);
    }

    protected override bool OnBackButtonPressed()
    {
        if (Dialog.TryDismiss(this)) return true;
        _ = MainTabsPage.GoHomeAsync();
        return true;
    }
}

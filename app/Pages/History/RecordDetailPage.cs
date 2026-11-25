namespace WaveEye.Pages;

/// <summary>[피그마 21] 측정 기록 상세. 심박수·호흡수 카드에 측정 안정도(유효 구간 수)를 함께 보여 준다.</summary>
public sealed class RecordDetailPage : WePage
{
    readonly MeasurementRecord record;
    readonly ContentView metrics = new();
    readonly ContentView stabilityNotes = new();
    readonly ContentView quality = new();
    readonly NoteEditor note;                                   // 측정 메모(상황·컨디션) 고치기, 2026-11-25
    readonly ActionButton saveNote = new("메모 저장", true, null, 40);
    readonly Label noteStatus = Ui.Text("", 12, C.Body, false, 1.35);
    readonly ShareSheet share;                                   // 결과지 공유(저장 완료 화면과 같은 시트), 2026-11-25
    Task? countsTask;                                            // 구간 결과 받아 오기(결과지 안정도 칸에 필요)
    bool countsRequested, savingNote, sharing;

    public RecordDetailPage(MeasurementRecord record)
    {
        this.record = record;

        var signalRow = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 16 };
        signalRow.Add(Icons.Get("trend", 28, C.Body), 0, 0);
        signalRow.Add(Ui.V(4, Ui.Text("저장된 신호 그래프가 없어요", 14, C.Ink, true), Ui.Text("측정 요약을 확인할 수 있어요.", 13, C.Body)), 1, 0);
        var signal = Ui.Card(Ui.V(14, Ui.Text("측정 구간 신호", 15, C.Ink, true), signalRow), C.Surface, C.Line, 24, new Thickness(20, 18));

        RenderMetrics();

        // 측정 메모: 지난 기록에서도 상황·컨디션을 고르고 [메모 저장]으로 덮어쓴다(바꾼 게 있을 때만 버튼이 켜짐)
        var noteFooter = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 10 };
        noteStatus.VerticalOptions = LayoutOptions.Center;
        saveNote.WidthRequest = 120;
        saveNote.Enabled = false;
        saveNote.OnClick(() => _ = SaveNoteAsync());
        noteFooter.Add(noteStatus, 0, 0);
        noteFooter.Add(saveNote, 1, 0);
        note = new NoteEditor(record, "측정 메모", noteFooter);
        note.Changed += UpdateNoteState;
        UpdateNoteState();

        var content = Ui.V(0,
            Ui.Gap(8), Ui.Text($"{record.MeasuredAt:yyyy.MM.dd} · {record.MeasuredAt:HH:mm}", 16, C.Ink, true), Ui.Gap(14),
            metrics, Ui.Gap(12), note, stabilityNotes,
            quality, Ui.Gap(12), signal, Ui.Gap(16),
            Ui.Body("의료 진단이 아닌 카메라 기반 추정 기록입니다. 의료적 진단이나 치료 판단에 사용할 수 없어요."));

        // 한 줄에 [삭제(빨강)] [추이 분석 보기(파랑)]를 반씩. 약관("사용자가 삭제하거나 탈퇴할 때까지 보관")대로 저장한 기록도 지울 수 있게(2026-11-19)
        var bottom = Ui.V(10,
            Ui.Columns(10,
                new ActionButton("삭제").AsDanger().OnClick(() => _ = DeleteAsync()),
                new ActionButton("추이 분석 보기").OnClick(() => _ = Nav.Push(new TrendPage()))),
            new ActionButton("기록 목록으로 돌아가기", false).OnClick(() => _ = LeaveAsync(toHistoryTab: true)));
        // 지난 기록도 결과지 이미지를 저장·공유할 수 있게 제목줄 오른쪽에 [공유] (2026-11-25, 사용자 결정 B안)
        var root = Ui.Screen(Ui.TopBar("측정 기록 상세", () => { if (!share!.Close()) _ = LeaveAsync(toHistoryTab: false); }, ShareButton()), content, bottom);
        share = new ShareSheet(root, record, Notify);
        Content = root;
    }

    // ───────── 결과지 공유 ─────────

    /// <summary>제목줄 오른쪽 공유 버튼(아이콘 + "공유" 글자, 누르기 쉬운 크기)</summary>
    View ShareButton()
    {
        var label = Ui.Text("공유", 14, C.Teal, true);
        label.VerticalOptions = LayoutOptions.Center;
        var row = Ui.H(4, Icons.Get("share", 20, C.Teal), label);
        row.VerticalOptions = LayoutOptions.Center;
        var button = new ContentView { HeightRequest = 44, MinimumWidthRequest = 64, Padding = new Thickness(8, 0, 4, 0), Content = row };
        SemanticProperties.SetDescription(button, "결과지 공유");
        Ui.OnTap(button, () => _ = OpenShareAsync());
        return button;
    }

    /// <summary>
    /// 결과지 시트 열기. 고친 메모가 저장 전이면 먼저 물어보고(결과지에 들어갈 "오늘의 상태"가 화면과 달라지지 않게),
    /// 구간 결과를 아직 받는 중이면 끝날 때까지 기다린다(안정도 칸이 비지 않게).
    /// </summary>
    async Task OpenShareAsync()
    {
        if (sharing || leaving || deleting || share.IsOpen) return;
        sharing = true;
        try
        {
            if (NoteDirty)
            {
                const string Save = "저장하고 공유하기", Saved = "저장된 메모로 공유하기";
                var choice = await Dialog.ChooseOrDismissAsync(this, "메모가 저장되지 않았어요",
                    "결과지에는 저장된 메모가 들어가요.\n바꾼 상황·컨디션을 먼저 저장할까요?", Save, Saved);
                if (choice is null) return;
                if (choice == Save && !await SaveNoteAsync()) return;
            }
            if (countsTask is { IsCompleted: false })
            {
                try { await countsTask; } catch { /* 못 받아도 안정도 없이 그린다 */ }
            }
            await share.OpenAsync();
        }
        finally { sharing = false; }
    }

    // ───────── 측정 메모 ─────────

    bool NoteDirty => note.DiffersFrom(record);

    void UpdateNoteState()
    {
        saveNote.Enabled = NoteDirty && !savingNote;
        noteStatus.Text = NoteDirty ? "바꾼 내용이 아직 저장되지 않았어요"
            : record.HasNote ? "저장된 메모예요" : "아직 남긴 메모가 없어요";
        noteStatus.TextColor = NoteDirty ? C.Amber : C.Body;
    }

    /// <summary>메모 덮어쓰기(PUT /measurements/{id}/note). 모두 해제하고 저장하면 메모를 지운다.</summary>
    async Task<bool> SaveNoteAsync()
    {
        if (savingNote) return false;
        savingNote = true;
        UpdateNoteState();
        try
        {
            await AppServices.Records.SaveNoteAsync(AppServices.UserEmail, record, note.SelectedTags, note.Condition);
            share.Invalidate();   // 결과지의 "오늘의 상태"가 바뀌었으니 다음 공유 때 새로 만든다
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"note save failed: {(ex as ApiException)?.Code ?? ex.GetType().Name}");
            await Notify("메모를 저장하지 못했어요", "인터넷 연결을 확인한 뒤 다시 시도해 주세요.");
            return false;
        }
        finally
        {
            savingNote = false;
            UpdateNoteState();
            if (!NoteDirty) noteStatus.Text = record.HasNote ? "메모를 저장했어요" : "메모를 지웠어요";
        }
    }

    bool leaving;

    /// <summary>나가기 전에 저장하지 않은 메모가 있으면 [변경 사항 저장] / [저장하지 않고 나가기]를 묻는다(팝업을 뒤로 가기로 닫으면 머묾).</summary>
    async Task LeaveAsync(bool toHistoryTab)
    {
        if (leaving || deleting) return;
        leaving = true;
        try
        {
            if (NoteDirty)
            {
                const string Save = "변경 사항 저장", Discard = "저장하지 않고 나가기";
                var choice = await Dialog.ChooseOrDismissAsync(this, "메모가 저장되지 않았어요",
                    "바꾼 상황·컨디션을 저장할까요?\n저장하지 않고 나가면 이전 메모가 그대로 남아요.", Save, Discard);
                if (choice is null) return;
                if (choice == Save && !await SaveNoteAsync()) return;
            }
            if (toHistoryTab) await MainTabsPage.GoHomeAsync(MainTabsPage.TabHistory);
            else await Nav.Pop();
        }
        finally { leaving = false; }
    }

    protected override bool OnBackButtonPressed()
    {
        if (Dialog.TryDismiss(this) || share.Close()) return true;
        _ = LeaveAsync(toHistoryTab: false);
        return true;
    }

    bool deleting;

    /// <summary>
    /// 기록 삭제: 빨간 확인 팝업 → 서버 삭제(DELETE /measurements/{id}, 소프트 삭제) → 기록 탭으로.
    /// 실패하면 기록은 그대로 두고 알려 준다(다시 누를 수 있게).
    /// </summary>
    async Task DeleteAsync()
    {
        if (deleting) return;
        if (!await Dialog.ConfirmAsync(this, "이 기록을 삭제할까요?",
                "삭제한 기록은 되돌릴 수 없어요. 추이 분석과 리포트에서도 빠져요.", "삭제", "취소", DialogTone.Danger)) return;
        deleting = true;
        try
        {
            await AppServices.Records.DeleteAsync(AppServices.UserEmail, record);
            await MainTabsPage.GoHomeAsync(MainTabsPage.TabHistory);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"record delete failed: {ex.Message}");
            await Notify("삭제하지 못했어요", "인터넷 연결을 확인한 뒤 다시 시도해 주세요.");
        }
        finally { deleting = false; }
    }

    void RenderMetrics()
    {
        metrics.Content = Widgets.MetricPair(record, true, "BPM", "추정값 · 품질 양호", $"{record.MeasuredAt:MM.dd} · {record.MeasuredAt:HH:mm}", showStability: true);
        var notes = new VerticalStackLayout { Spacing = 0 };
        if (Widgets.GuideNote(record) is { } guide) { notes.Add(Ui.Gap(12)); notes.Add(guide); }
        if (record.HasSegmentCounts) { notes.Add(Ui.Gap(10)); notes.Add(Widgets.StabilityCaption()); }
        // 나의 평소와 비교: 이 기록 시각 기준 앞선 7일과 비교(측정 직후 결과 화면과 같은 카드)
        if (Widgets.ContextCard(record) is { } context) { notes.Add(Ui.Gap(12)); notes.Add(context); }
        stabilityNotes.Content = notes;

        // 결과 안내 카드가 있으면 "품질" 카드는 숨긴다(주황 카드 두 개가 같은 말을 반복했음, 2026-11-23).
        // 간격까지 함께 숨기도록 카드와 위 간격을 한 상자에 넣어 상자째 비운다
        bool hasGuide = record.Guide is { Level: not WaveEye.Analysis.GuideLevel.Ok };
        quality.Content = hasGuide ? null : Ui.V(0, Ui.Gap(14), Ui.Card(Ui.V(6,
                Ui.H(8, Icons.Get("check-circle", 22, C.Teal), Ui.Text(record.QualityGood ? "측정 품질 양호 · 유효 기록" : "일부 구간 판단 보류", 15, C.Teal, true)),
                Ui.Text("유효 여부는 측정 품질을 뜻해요. 건강 상태에 대한 정상·비정상 판정이 아니에요.", 12, C.Body, false, 1.5)),
            C.Mint, Colors.Transparent, 18, new Thickness(20, 16)));
        quality.IsVisible = !hasGuide;
    }

    /// <summary>
    /// 기록 목록 API는 평균값만 주므로, 구간 개수를 모르면 이미 있는 결과 조회 API(GET /measurements/{id}/result)로 한 번 받아온다.
    /// 실패해도 화면은 그대로(안정도 없이 기존 표시) 둔다. 받아온 값은 같은 기록 객체에 남아 다시 열 때는 조회하지 않는다.
    /// </summary>
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        // 구간 개수나 결과 안내를 아직 모르면(기록 목록에서 온 기록) 결과를 한 번 받아온다
        if (countsRequested || (record.HasSegmentCounts && record.Guide is not null) || !AppConfig.UseServer) return;
        countsRequested = true;
        countsTask = LoadCountsAsync();
        await countsTask;
    }

    async Task LoadCountsAsync()
    {
        try
        {
            var result = await ApiClient.GetResultAsync(record.SessionId);
            ServerMapping.ApplyCounts(record, result);
            RenderMetrics();
            share.Invalidate();   // 받기 전에 만든 결과지가 있으면 안정도를 넣어 새로 만든다
        }
        catch (Exception ex)
        {
            AppLog.Info($"segment counts not loaded: {ex.Message}");
        }
    }
}

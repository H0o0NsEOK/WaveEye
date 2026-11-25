using MShapes = Microsoft.Maui.Controls.Shapes;

namespace WaveEye.Pages;

/// <summary>
/// 측정 알림 설정(마이페이지 → 측정 알림): 알림 받기 / 시간 / 반복 요일 / 알림 방식(소리·진동·무음).
/// 저장하면 휴대폰에 다음 알림을 예약한다(서버에는 보내지 않음). 알림을 누르면 앱이 열리고 측정 준비로 간다.
/// 시간은 휴대폰 기본 시계 대신 앱 디자인의 시간 선택 시트(아래에서 올라옴)로 고른다.
/// </summary>
public sealed class ReminderPage : WePage
{
    readonly Switch enabled = new() { OnColor = C.Teal, ThumbColor = Colors.White, VerticalOptions = LayoutOptions.Center };
    readonly Label timeLabel = Ui.Text("", 30, C.Teal, true, 1.1);
    readonly HorizontalStackLayout dayChips = new() { Spacing = 6, HorizontalOptions = LayoutOptions.Center };
    readonly Grid alertGrid = new() { ColumnSpacing = 8, RowSpacing = 8, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) }, RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto) } };
    readonly Label alertDescription = Ui.Text("", 12, C.Body, false, 1.45);
    readonly Label nextLabel = Ui.Text("", 13, C.Body, false, 1.45);
    readonly VerticalStackLayout detail;
    readonly ActionButton save = new("저장하기");
    readonly Grid root;
    readonly ReminderSettings saved;   // 이 화면을 열 때의 저장값(바뀌었는지 비교용)
    // 잊지 않게 알림(2026-11-25): 측정 알림을 꺼 둔 동안 3일 넘게 앱을 쓰지 않으면 알려 준다. 측정 알림과 함께 [저장하기]로 저장
    readonly Switch nudge = new() { OnColor = C.Teal, ThumbColor = Colors.White, VerticalOptions = LayoutOptions.Center };
    readonly Label nudgeNote = Ui.Text("", 12, C.Body, false, 1.45);
    readonly bool nudgeSaved;
    View? sheetOverlay;
    int hour, minute, days;
    ReminderAlert alert;
    bool saving;

    public ReminderPage()
    {
        var current = MeasureReminder.Load();
        saved = current;
        enabled.IsToggled = current.Enabled;
        hour = current.Hour;
        minute = current.Minute;
        days = current.DaysMask;
        alert = current.Alert;

        // ── 알림 받기
        var toggleRow = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 14 };
        toggleRow.Add(Ui.IconBadge("bell", 44, 22, C.Teal, C.Mint, 14), 0, 0);
        var toggleText = Ui.V(3, Ui.Text("측정 알림 받기", 16, C.Ink, true), Ui.Text("정한 시간에 측정을 알려 드려요", 12, C.Body));
        toggleText.VerticalOptions = LayoutOptions.Center;
        toggleRow.Add(toggleText, 1, 0);
        toggleRow.Add(enabled, 2, 0);
        enabled.Toggled += (_, _) => Refresh();

        // ── 알림 시간: 시간 글자와 [변경] 어디를 눌러도 시간 선택 시트가 열린다
        var timeRow = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, HeightRequest = 52, BackgroundColor = Colors.Transparent };
        timeLabel.VerticalOptions = LayoutOptions.Center;
        timeRow.Add(timeLabel, 0, 0);
        var change = new Border
        {
            BackgroundColor = C.Mint, StrokeThickness = 0, Padding = new Thickness(14, 7),
            StrokeShape = new MShapes.RoundRectangle { CornerRadius = 12 },
            VerticalOptions = LayoutOptions.Center,
            Content = Ui.Text("변경", 14, C.Teal, true),
        };
        timeRow.Add(change, 1, 0);
        SemanticProperties.SetDescription(timeRow, "알림 시간 변경");
        Ui.OnTap(timeRow, OpenTimeSheet);
        Ui.OnTap(change, OpenTimeSheet);

        // ── 반복 요일: 월~일 순서로 보여 준다
        var quick = Ui.Columns(8,
            QuickButton("매일", ReminderSettings.EveryDay),
            QuickButton("평일", ReminderSettings.Weekdays),
            QuickButton("주말", 0b100_0001));

        detail = Ui.V(0,
            Ui.Text("알림 시간", 13, C.Body, true), Ui.Gap(4), timeRow,
            Ui.Gap(14), Ui.Divider(), Ui.Gap(14),
            Ui.Text("반복 요일", 13, C.Body, true), Ui.Gap(10), dayChips, Ui.Gap(12), quick,
            Ui.Gap(14), Ui.Divider(), Ui.Gap(14),
            Ui.Text("알림 방식", 13, C.Body, true), Ui.Gap(10), alertGrid, Ui.Gap(10), alertDescription,
            Ui.Gap(12), Ui.ArrowLink("이 방식으로 알림 미리 받아 보기", () => _ = PreviewAsync()));

        // ── 잊지 않게 알림
        nudgeSaved = InactivityReminder.IsEnabled;
        nudge.IsToggled = nudgeSaved;
        nudge.Toggled += (_, _) => Refresh();
        var nudgeRow = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 14 };
        var nudgeText = Ui.V(3, Ui.Text("잊지 않게 알림", 16, C.Ink, true), nudgeNote);
        nudgeText.VerticalOptions = LayoutOptions.Center;
        nudgeRow.Add(nudgeText, 0, 0);
        nudgeRow.Add(nudge, 1, 0);

        var content = Ui.V(0,
            Ui.Gap(8), Ui.Card(toggleRow, C.Surface, C.Line, 20, new Thickness(18, 16)),
            Ui.Gap(14), Ui.Card(detail, C.Surface, C.Line, 20, new Thickness(18, 16)),
            Ui.Gap(14), Ui.Card(Ui.H(8, Icons.Get("calendar", 18, C.Teal), nextLabel), C.Mint, Colors.Transparent, 16, new Thickness(16, 12)),
            Ui.Gap(14), Ui.Card(nudgeRow, C.Surface, C.Line, 20, new Thickness(18, 16)),
            Ui.Gap(14),
            Ui.Caption("알림은 이 휴대폰에만 예약돼요. 휴대폰이 무음·진동 모드이면 그 설정이 먼저 적용돼요. 알림을 누르면 바로 측정 준비 화면으로 가요."));

        save.Clicked += async (_, _) => await SaveAsync();
        root = Ui.Screen(Ui.TopBar("측정 알림", () => { if (!CloseTimeSheet()) _ = LeaveAsync(); }), content, save);
        Content = root;
        Refresh();
    }

    ActionButton QuickButton(string text, int mask) =>
        new ActionButton(text, false, null, 40).OnClick(() => { days = mask; Refresh(); });

    ReminderSettings Current => new(enabled.IsToggled, hour, minute, days, alert);

    void Refresh()
    {
        var s = Current;
        timeLabel.Text = s.TimeText;
        detail.Opacity = s.Enabled ? 1 : 0.45;
        detail.InputTransparent = !s.Enabled;

        dayChips.Children.Clear();
        foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday })
            dayChips.Add(DayChip(day, s.IsOn(day)));

        alertGrid.Children.Clear();
        var modes = new[] { ReminderAlert.SoundAndVibrate, ReminderAlert.SoundOnly, ReminderAlert.VibrateOnly, ReminderAlert.Silent };
        for (int i = 0; i < modes.Length; i++)
        {
            var mode = modes[i];
            var chip = new ChoiceChip(ReminderSettings.AlertName(mode)) { Selected = mode == alert };
            chip.Tapped += (_, _) => { alert = mode; Refresh(); };
            alertGrid.Add(chip, i % 2, i / 2);
        }
        alertDescription.Text = ReminderSettings.AlertDescription(alert);

        if (!s.Enabled) nextLabel.Text = "알림이 꺼져 있어요";
        else if (s.NextTrigger(DateTime.Now) is { } next)
            nextLabel.Text = $"다음 알림 · {next:M월 d일}({ReminderSettings.DayName(next.DayOfWeek)}) {ReminderSettings.FormatTime(next.Hour, next.Minute)}";
        else nextLabel.Text = "알림 받을 요일을 하나 이상 골라 주세요";

        nudgeNote.Text = !nudge.IsToggled ? "꺼져 있어요"
            : s.Enabled ? "측정 알림이 켜져 있는 동안은 보내지 않아요"
            : "3일 넘게 앱을 쓰지 않으면 저녁 8시에 한 번, 7일째 한 번 더 알려 드려요";
    }

    bool Changed => Current != saved || nudge.IsToggled != nudgeSaved;

    View DayChip(DayOfWeek day, bool on)
    {
        var label = Ui.Text(ReminderSettings.DayName(day), 14, on ? Colors.White : C.Body, on, 1.0, TextAlignment.Center);
        label.VerticalTextAlignment = TextAlignment.Center;
        var chip = new Border
        {
            WidthRequest = 38, HeightRequest = 38, StrokeThickness = on ? 0 : 1, Stroke = C.Line,
            BackgroundColor = on ? C.Teal : C.Surface,
            StrokeShape = new MShapes.Ellipse(),
            Content = label,
        };
        SemanticProperties.SetDescription(chip, $"{ReminderSettings.DayName(day)}요일 {(on ? "선택됨" : "선택 안 됨")}");
        Ui.OnTap(chip, () => { days ^= 1 << (int)day; Refresh(); });
        return chip;
    }

    // ───────── 시간 선택 시트 ─────────

    void OpenTimeSheet()
    {
        if (sheetOverlay is not null) return;
        var sheet = new TimeSheet(hour, minute,
            (h, m) => { hour = h; minute = m; CloseTimeSheet(); Refresh(); },
            () => CloseTimeSheet());

        var overlay = new Grid { BackgroundColor = C.Scrim, ZIndex = 1000, Children = { sheet } };
        Ui.OnTap(overlay, () => CloseTimeSheet());   // 시트 바깥(어두운 부분)을 누르면 취소
        Grid.SetRowSpan(overlay, Math.Max(1, root.RowDefinitions.Count));
        root.Add(overlay);
        sheetOverlay = overlay;
    }

    bool CloseTimeSheet()
    {
        if (sheetOverlay is null) return false;
        root.Remove(sheetOverlay);
        sheetOverlay = null;
        return true;
    }

    /// <summary>안드로이드 뒤로 가기: 시간 시트 닫기 → 열린 팝업 닫기 → (바뀐 게 있으면 묻고) 나가기</summary>
    protected override bool OnBackButtonPressed()
    {
        if (CloseTimeSheet() || Dialog.TryDismiss(this)) return true;
        _ = LeaveAsync();
        return true;
    }

    bool leaving;

    /// <summary>
    /// 화면 나가기. 저장하지 않은 변경이 있으면 [변경 사항 저장] / [저장하지 않고 나가기]를 묻는다.
    /// 팝업을 뒤로 가기로 닫으면 이 화면에 그대로 머문다.
    /// </summary>
    async Task LeaveAsync()
    {
        if (leaving || saving) return;
        leaving = true;
        try
        {
            if (!Changed) { await Nav.Pop(); return; }
            const string Save = "변경 사항 저장", Discard = "저장하지 않고 나가기";
            var choice = await Dialog.ChooseOrDismissAsync(this, "변경 사항이 저장되지 않았어요",
                "바꾼 알림 설정을 저장할까요?\n저장하지 않고 나가면 이전 설정이 그대로 유지돼요.", Save, Discard);
            if (choice == Save) await SaveAsync();
            else if (choice == Discard) await Nav.Pop();
        }
        finally { leaving = false; }
    }

    // ───────── 저장·미리 보기 ─────────

    async Task PreviewAsync()
    {
        if (!await MeasureReminder.EnsurePermissionAsync())
        {
            await AskOpenSettingsAsync();
            return;
        }
        MeasureReminder.SendPreview(alert);
    }

    async Task AskOpenSettingsAsync()
    {
        if (await Dialog.ConfirmAsync(this, "알림이 꺼져 있어요",
                "휴대폰 설정에서 WaveEye 알림을 허용해야 측정 알림을 받을 수 있어요.", "설정 열기", "나중에"))
            AppInfo.Current.ShowSettingsUI();
    }

    async Task SaveAsync()
    {
        if (saving) return;
        var s = Current;
        if (s.Enabled && (s.DaysMask & ReminderSettings.EveryDay) == 0)
        {
            await Notify("요일을 골라 주세요", "알림 받을 요일을 하나 이상 골라 주세요.");
            return;
        }
        saving = true;
        try
        {
            // 켤 때만 알림 권한을 묻는다(안드로이드 13 이상). 거절해도 설정은 저장하고, 설정 화면으로 안내한다.
            bool nudgeTurnedOn = nudge.IsToggled && !nudgeSaved && !s.Enabled;
            if ((s.Enabled || nudgeTurnedOn) && !await MeasureReminder.EnsurePermissionAsync()) await AskOpenSettingsAsync();
            InactivityReminder.SetEnabled(nudge.IsToggled);   // 측정 알림 저장(Save)이 잊지 않게 알림도 다시 예약하므로 먼저 적는다
            var next = MeasureReminder.Save(s);
            string nudgeLine = !s.Enabled && nudge.IsToggled ? "\n3일 넘게 앱을 쓰지 않으면 잊지 않게 알려 드릴게요." : "";
            string title = s.Enabled ? "측정 알림을 저장했어요" : saved.Enabled ? "측정 알림을 껐어요" : "알림 설정을 저장했어요";
            await Notify(title,
                next is { } n
                    ? $"{s.DaysText} {s.TimeText}에 {ReminderSettings.AlertName(s.Alert)}(으)로 알려 드릴게요.\n다음 알림은 {n:M월 d일}({ReminderSettings.DayName(n.DayOfWeek)}) {ReminderSettings.FormatTime(n.Hour, n.Minute)}이에요."
                    : "측정 알림은 언제든 다시 켤 수 있어요." + nudgeLine);
            await Nav.Pop();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"reminder save failed: {ex.Message}");
            await Notify("저장하지 못했어요", "잠시 후 다시 시도해 주세요.");
        }
        finally { saving = false; }
    }
}

/// <summary>
/// 앱 디자인의 시간 선택 시트(아래에서 올라오는 흰 카드).
///   [오전 | 오후] → 시(1~12) 칩 → 분(5분 단위 칩 + −1분/+1분) → [취소] [확인]
/// 맨 위 큰 글자가 고르는 대로 바로 바뀐다.
/// </summary>
sealed class TimeSheet : Border
{
    readonly Label preview = Ui.Text("", 34, C.Teal, true, 1.1, TextAlignment.Center);
    readonly Segmented ampm = new("오전", "오후");
    readonly List<ChoiceChip> hourChips = new();
    readonly List<ChoiceChip> minuteChips = new();
    readonly Label minuteValue = Ui.Text("", 18, C.Ink, true, 1.0, TextAlignment.Center);
    int hour, minute;   // hour: 0~23

    public TimeSheet(int hour, int minute, Action<int, int> onDone, Action onCancel)
    {
        this.hour = hour;
        this.minute = minute;
        BackgroundColor = C.Surface;
        StrokeThickness = 0;
        StrokeShape = new MShapes.RoundRectangle { CornerRadius = new CornerRadius(28, 28, 0, 0) };
        Padding = new Thickness(Space.Side, 12, Space.Side, 20);
        VerticalOptions = LayoutOptions.End;
        GestureRecognizers.Add(new TapGestureRecognizer());   // 시트 안을 눌러도 바깥 막(취소)으로 전달되지 않게

        ampm.Select(hour < 12 ? 0 : 1, false);
        ampm.Changed += (_, index) => { this.hour = this.hour % 12 + (index == 1 ? 12 : 0); Refresh(); };

        // 시: 1~12 (6칸 × 2줄)
        var hourGrid = ChipGrid(6);
        for (int h = 1; h <= 12; h++)
        {
            int value = h;
            var chip = new ChoiceChip(h.ToString()) { HeightRequest = 42 };
            chip.Tapped += (_, _) => { this.hour = value % 12 + (ampm.Index == 1 ? 12 : 0); Refresh(); };
            hourGrid.Add(chip, (h - 1) % 6, (h - 1) / 6);
            hourChips.Add(chip);
        }
        AddRows(hourGrid, 2);

        // 분: 00~55 5분 단위 (6칸 × 2줄) + 1분씩 조정
        var minuteGrid = ChipGrid(6);
        for (int i = 0; i < 12; i++)
        {
            int value = i * 5;
            var chip = new ChoiceChip(value.ToString("00")) { HeightRequest = 42 };
            chip.Tapped += (_, _) => { this.minute = value; Refresh(); };
            minuteGrid.Add(chip, i % 6, i / 6);
            minuteChips.Add(chip);
        }
        AddRows(minuteGrid, 2);

        var fine = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star), new(GridLength.Star) }, ColumnSpacing = 8 };
        fine.Add(new ActionButton("− 1분", false, null, 42).OnClick(() => { this.minute = (this.minute + 59) % 60; Refresh(); }), 0, 0);
        minuteValue.VerticalOptions = LayoutOptions.Center;
        fine.Add(minuteValue, 1, 0);
        fine.Add(new ActionButton("+ 1분", false, null, 42).OnClick(() => { this.minute = (this.minute + 1) % 60; Refresh(); }), 2, 0);

        Content = Ui.V(0,
            new BoxView { WidthRequest = 36, HeightRequest = 4, CornerRadius = 2, Color = C.Line, HorizontalOptions = LayoutOptions.Center },
            Ui.Gap(14),
            Ui.Text("알림 시간", 17, C.Ink, true, 1.2, TextAlignment.Center),
            Ui.Gap(6), preview, Ui.Gap(16),
            ampm, Ui.Gap(16),
            Ui.Text("시", 13, C.Body, true), Ui.Gap(8), hourGrid, Ui.Gap(16),
            Ui.Text("분", 13, C.Body, true), Ui.Gap(8), minuteGrid, Ui.Gap(10), fine, Ui.Gap(22),
            Ui.Columns(10,
                new ActionButton("취소", false).OnClick(onCancel),
                new ActionButton("확인").OnClick(() => onDone(this.hour, this.minute))));
        Refresh();
    }

    static Grid ChipGrid(int columns)
    {
        var grid = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
        for (int c = 0; c < columns; c++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        return grid;
    }

    static void AddRows(Grid grid, int rows)
    {
        for (int r = 0; r < rows; r++) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
    }

    void Refresh()
    {
        preview.Text = ReminderSettings.FormatTime(hour, minute);
        int h12 = hour % 12 == 0 ? 12 : hour % 12;
        for (int i = 0; i < hourChips.Count; i++) hourChips[i].Selected = i + 1 == h12;
        for (int i = 0; i < minuteChips.Count; i++) minuteChips[i].Selected = i * 5 == minute;
        minuteValue.Text = $"{minute:00}분";
    }
}

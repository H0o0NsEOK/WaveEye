namespace WaveEye.Pages;

/// <summary>
/// 측정 알림 설정(마이페이지 → 측정 알림): 알림 받기 / 시간 / 반복 요일.
/// 저장하면 휴대폰에 다음 알림을 예약한다(서버에는 보내지 않음). 알림을 누르면 앱이 열리고 측정 준비로 간다.
/// </summary>
public sealed class ReminderPage : WePage
{
    readonly Switch enabled = new() { OnColor = C.Teal, ThumbColor = Colors.White, VerticalOptions = LayoutOptions.Center };
    readonly Label timeLabel = Ui.Text("", 30, C.Teal, true, 1.1);
    readonly TimePicker picker = new() { Opacity = 0.01, Format = "HH:mm" };
    readonly HorizontalStackLayout dayChips = new() { Spacing = 6, HorizontalOptions = LayoutOptions.Center };
    readonly Label nextLabel = Ui.Text("", 13, C.Body, false, 1.45);
    readonly VerticalStackLayout detail;
    readonly ActionButton save = new("저장하기");
    int hour, minute, days;
    bool saving;

    public ReminderPage()
    {
        var current = MeasureReminder.Load();
        enabled.IsToggled = current.Enabled;
        hour = current.Hour;
        minute = current.Minute;
        days = current.DaysMask;
        picker.Time = new TimeSpan(hour, minute, 0);

        // ── 알림 받기
        var toggleRow = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 14 };
        toggleRow.Add(Ui.IconBadge("bell", 44, 22, C.Teal, C.Mint, 14), 0, 0);
        var toggleText = Ui.V(3, Ui.Text("측정 알림 받기", 16, C.Ink, true), Ui.Text("정한 시간에 측정을 알려 드려요", 12, C.Body));
        toggleText.VerticalOptions = LayoutOptions.Center;
        toggleRow.Add(toggleText, 1, 0);
        toggleRow.Add(enabled, 2, 0);
        enabled.Toggled += (_, _) => Refresh();

        // ── 알림 시간: 글자를 누르면 그 위에 투명하게 겹친 시간 선택기가 열린다
        var timeBox = new Grid { HeightRequest = 52 };
        timeLabel.VerticalOptions = LayoutOptions.Center;
        timeBox.Add(timeLabel);
        timeBox.Add(picker);
        picker.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(TimePicker.Time)) return;
            if (picker.Time is not { } t) return;
            hour = t.Hours;
            minute = t.Minutes;
            Refresh();
        };
        var timeRow = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        timeRow.Add(timeBox, 0, 0);
        var change = Ui.Text("변경", 14, C.Teal, true);
        change.VerticalOptions = LayoutOptions.Center;
        change.InputTransparent = true;
        timeRow.Add(change, 1, 0);

        // ── 반복 요일: 월~일 순서로 보여 준다
        var quick = Ui.Columns(8,
            QuickButton("매일", ReminderSettings.EveryDay),
            QuickButton("평일", ReminderSettings.Weekdays),
            QuickButton("주말", 0b100_0001));

        detail = Ui.V(0,
            Ui.Text("알림 시간", 13, C.Body, true), Ui.Gap(4), timeRow,
            Ui.Gap(14), Ui.Divider(), Ui.Gap(14),
            Ui.Text("반복 요일", 13, C.Body, true), Ui.Gap(10), dayChips, Ui.Gap(12), quick);

        var content = Ui.V(0,
            Ui.Gap(8), Ui.Card(toggleRow, C.Surface, C.Line, 20, new Thickness(18, 16)),
            Ui.Gap(14), Ui.Card(detail, C.Surface, C.Line, 20, new Thickness(18, 16)),
            Ui.Gap(14), Ui.Card(Ui.H(8, Icons.Get("calendar", 18, C.Teal), nextLabel), C.Mint, Colors.Transparent, 16, new Thickness(16, 12)),
            Ui.Gap(14),
            Ui.Caption("알림은 이 휴대폰에만 예약돼요. 휴대폰 절전 상태에 따라 몇 분 늦게 올 수 있어요. 알림을 누르면 바로 측정 준비 화면으로 가요."));

        save.Clicked += async (_, _) => await SaveAsync();
        Content = Ui.Screen(Ui.TopBar("측정 알림", () => _ = Nav.Pop()), content, save);
        Refresh();
    }

    ActionButton QuickButton(string text, int mask) =>
        new ActionButton(text, false, null, 40).OnClick(() => { days = mask; Refresh(); });

    ReminderSettings Current => new(enabled.IsToggled, hour, minute, days);

    void Refresh()
    {
        var s = Current;
        timeLabel.Text = s.TimeText;
        detail.Opacity = s.Enabled ? 1 : 0.45;
        detail.InputTransparent = !s.Enabled;

        dayChips.Children.Clear();
        foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday })
            dayChips.Add(DayChip(day, s.IsOn(day)));

        if (!s.Enabled) nextLabel.Text = "알림이 꺼져 있어요";
        else if (s.NextTrigger(DateTime.Now) is { } next)
            nextLabel.Text = $"다음 알림 · {next:M월 d일}({ReminderSettings.DayName(next.DayOfWeek)}) {ReminderSettings.FormatTime(next.Hour, next.Minute)}";
        else nextLabel.Text = "알림 받을 요일을 하나 이상 골라 주세요";
    }

    View DayChip(DayOfWeek day, bool on)
    {
        var label = Ui.Text(ReminderSettings.DayName(day), 14, on ? Colors.White : C.Body, on, 1.0, TextAlignment.Center);
        label.VerticalTextAlignment = TextAlignment.Center;
        var chip = new Border
        {
            WidthRequest = 38, HeightRequest = 38, StrokeThickness = on ? 0 : 1, Stroke = C.Line,
            BackgroundColor = on ? C.Teal : C.Surface,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.Ellipse(),
            Content = label,
        };
        SemanticProperties.SetDescription(chip, $"{ReminderSettings.DayName(day)}요일 {(on ? "선택됨" : "선택 안 됨")}");
        Ui.OnTap(chip, () => { days ^= 1 << (int)day; Refresh(); });
        return chip;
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
            if (s.Enabled && !await MeasureReminder.EnsurePermissionAsync())
            {
                if (await Dialog.ConfirmAsync(this, "알림이 꺼져 있어요",
                        "휴대폰 설정에서 WaveEye 알림을 허용해야 측정 알림을 받을 수 있어요.", "설정 열기", "나중에"))
                    AppInfo.Current.ShowSettingsUI();
            }
            var next = MeasureReminder.Save(s);
            await Notify(s.Enabled ? "측정 알림을 저장했어요" : "측정 알림을 껐어요",
                next is { } n
                    ? $"{s.DaysText} {s.TimeText}에 알려 드릴게요.\n다음 알림은 {n:M월 d일}({ReminderSettings.DayName(n.DayOfWeek)}) {ReminderSettings.FormatTime(n.Hour, n.Minute)}이에요."
                    : "언제든 다시 켤 수 있어요.");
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

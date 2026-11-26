namespace WaveEye.Pages;

/// <summary>
/// 결과지 공유 시트(2026-11-25): 결과지 이미지 미리 보기 + [이미지 저장] [공유하기].
/// 저장 완료 화면(SavedPage)과 기록 상세(RecordDetailPage)가 같이 쓴다.
///   - 이미지는 처음 열 때 한 번 만들고 다시 열면 그대로 쓴다. 메모를 고쳐 저장하면 Invalidate()로 버린다.
///   - 화면 맨 바깥 Grid(Ui.Screen) 위에 어두운 배경과 함께 올린다. 어두운 곳·뒤로 가기로 닫는다.
/// </summary>
public sealed class ShareSheet
{
    readonly Grid root;
    readonly MeasurementRecord record;
    readonly Func<string, string, Task> notify;
    View? overlay;
    string? imagePath;
    bool busy;

    /// <param name="root">화면 맨 바깥 Grid(Ui.Screen이 만든 것)</param>
    /// <param name="notify">안내 팝업(화면의 Notify)</param>
    public ShareSheet(Grid root, MeasurementRecord record, Func<string, string, Task> notify)
    {
        this.root = root;
        this.record = record;
        this.notify = notify;
    }

    public bool IsOpen => overlay is not null;

    /// <summary>만들어 둔 결과지를 버린다(메모를 바꿔 저장한 뒤 등, 다음에 열 때 새로 만든다)</summary>
    public void Invalidate() => imagePath = null;

    /// <summary>결과지 이미지를 만들고(처음 한 번) 시트를 띄운다.</summary>
    public async Task OpenAsync()
    {
        if (busy || overlay is not null) return;
        busy = true;
        try
        {
            // 그리기는 수십 ms라 화면이 멈추지 않도록 작업 스레드에서 한다
            imagePath ??= await Task.Run(() => ResultShareCard.Create(record));
            Show(imagePath);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"share image failed: {ex}");
            await notify("결과지를 만들지 못했어요", "잠시 후 다시 시도해 주세요.");
        }
        finally { busy = false; }
    }

    /// <summary>열려 있으면 닫고 true(뒤로 가기에서 먼저 부른다)</summary>
    public bool Close()
    {
        if (overlay is null) return false;
        root.Remove(overlay);
        overlay = null;
        return true;
    }

    void Show(string path)
    {
        // 결과지는 내용에 따라 세로 길이가 달라지므로 높이 340에 맞춰 가로를 정한다
        var (pw, ph) = ResultShareCard.PixelSize(record);
        double previewH = 340, previewW = Math.Round(previewH * pw / ph);
        var preview = new Image
        {
            Source = ImageSource.FromFile(path),
            Aspect = Aspect.AspectFit,
            WidthRequest = previewW,
            HeightRequest = previewH,
        };
        var frame = new Border
        {
            Content = preview,
            StrokeThickness = 1,
            Stroke = C.Line,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 14 },
            HorizontalOptions = LayoutOptions.Center,
            Shadow = new Shadow { Brush = Colors.Black, Opacity = 0.15f, Radius = 14, Offset = new Point(0, 4) },
        };
        SemanticProperties.SetDescription(frame, "결과지 미리 보기");

        var actions = Ui.Columns(10,
            new ActionButton("이미지 저장", false, LargeText.On ? null : "download", 50).OnClick(() => _ = SaveImageAsync()),
            new ActionButton("공유하기", true, LargeText.On ? null : "share", 50).OnClick(() => _ = ShareImageAsync()));   // 큰 글씨 모드는 아이콘 없이

        var sheet = new Border
        {
            BackgroundColor = C.Surface,
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(28, 28, 0, 0) },
            Padding = new Thickness(Space.Side, 12, Space.Side, 24),
            VerticalOptions = LayoutOptions.End,
            Content = Ui.V(0,
                new BoxView { WidthRequest = 36, HeightRequest = 4, CornerRadius = 2, Color = C.Line, HorizontalOptions = LayoutOptions.Center },
                Ui.Gap(14),
                Ui.Text("결과지 공유", 17, C.Ink, true),
                Ui.Gap(14), frame, Ui.Gap(12),
                Ui.Caption("측정 결과를 이미지 한 장으로 저장하거나 공유해요. 이메일 등 개인 정보는 들어가지 않아요.", TextAlignment.Center),
                Ui.Gap(18), actions),
        };
        sheet.GestureRecognizers.Add(new TapGestureRecognizer());   // 시트 안을 눌러도 바깥(닫기)으로 전달되지 않게

        var o = new Grid { BackgroundColor = C.Scrim, ZIndex = 1000, Children = { sheet } };
        Ui.OnTap(o, () => Close());   // 어두운 곳을 누르면 닫기
        Grid.SetRowSpan(o, Math.Max(1, root.RowDefinitions.Count));
        root.Add(o);
        overlay = o;
    }

    /// <summary>휴대폰 공유 창(메시지·메신저·이메일 등)으로 이미지 보내기</summary>
    async Task ShareImageAsync()
    {
        if (imagePath is null || busy) return;
        busy = true;
        try
        {
            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = "WaveEye 결과지 공유",
                File = new ShareFile(imagePath, "image/png"),
            });
        }
        catch (Exception ex)
        {
            AppLog.Warn($"share failed: {ex.Message}");
            await notify("공유하지 못했어요", "잠시 후 다시 시도해 주세요.");
        }
        finally { busy = false; }
    }

    /// <summary>사진첩(Pictures/WaveEye)에 저장</summary>
    async Task SaveImageAsync()
    {
        if (imagePath is null || busy) return;
        busy = true;
        try
        {
#if ANDROID
            // 안드로이드 9 이하만 저장 권한이 필요하다(10 이상은 앱이 만든 사진이라 권한 없이 저장)
            if (!OperatingSystem.IsAndroidVersionAtLeast(29))
            {
                var status = await Permissions.CheckStatusAsync<Permissions.StorageWrite>();
                if (status != PermissionStatus.Granted) status = await Permissions.RequestAsync<Permissions.StorageWrite>();
                if (status != PermissionStatus.Granted)
                {
                    await notify("저장 권한이 필요해요", "휴대폰 설정에서 WaveEye의 저장 공간 권한을 허용한 뒤 다시 시도해 주세요.");
                    return;
                }
            }
            var path = imagePath;
            await Task.Run(() => WaveEye.Platforms.Android.ImageGallery.SavePng(path, ResultShareCard.FileName(record)));
            Close();
            await notify("사진첩에 저장했어요", "사진첩의 WaveEye 앨범에서 확인할 수 있어요.");
#else
            await Task.CompletedTask;
#endif
        }
        catch (Exception ex)
        {
            AppLog.Warn($"save image failed: {ex.Message}");
            await notify("저장하지 못했어요", "휴대폰 저장 공간을 확인한 뒤 다시 시도해 주세요.");
        }
        finally { busy = false; }
    }
}

using System.Text;
using System.Text.Json;

namespace WaveEye.Pages;

/// <summary>
/// '지도' 탭: 내 주변 병원·약국·응급실 찾기.
/// 흐름: 위치 허용 → 병원/약국/응급실 고르기 → 지도 마커·목록 → 전화 / 지도 위치 / 길찾기
///   - 목록·영업 여부: 백엔드 GET /places/nearby(국립중앙의료원 공공데이터, 키는 서버에만 있음)
///   - 지도: 카카오 지도(웹 SDK)를 앱 안 WebView로 띄운다(Resources/Raw/places_map.html). 키는 GET /places/config
///   - 지도를 불러오지 못해도(도메인 미등록·네트워크) 목록·전화·길찾기는 그대로 쓸 수 있다.
/// 위치는 검색할 때만 서버로 보내고, 앱·서버 어디에도 저장하지 않는다.
/// </summary>
public sealed class MapView : ContentView
{
    const double MapHeight = 300;
    static readonly TimeSpan MapReadyTimeout = TimeSpan.FromSeconds(12);

    readonly Segmented typeTabs = new(PlaceTypes.Labels);
    readonly ContentView mapHost = new() { HeightRequest = MapHeight };
    readonly VerticalStackLayout list = new() { Spacing = 12 };
    readonly ContentView status = new();
    readonly Label openOnlyLabel = Ui.Text("영업 중만", 13, C.Body, true);
    readonly Border openOnlyChip;
    readonly Label sourceLabel = Ui.Caption("");
    readonly Dictionary<string, PlacesResult> loaded = new();   // 종류별 마지막 결과(탭을 오갈 때 다시 부르지 않게)

    WebView? web;
    bool mapReady, mapFailed, started, busy, openOnly = true;
    bool waitingForPermission;   // "위치를 허용해 주세요" 카드가 떠 있음 → 설정에서 허용하고 돌아오면 저절로 다시 불러온다
    Window? resumeHooked;
    Location? here;
    string? selectedId;

    string CurrentType => PlaceTypes.All[typeTabs.Index];

    public MapView()
    {
        var header = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, Padding = new Thickness(0, 12, 0, 0) };
        header.Add(Ui.Title("지도", 26), 0, 0);
        var refresh = Ui.ArrowLink("내 위치 다시 찾기", () => _ = ReloadAsync(relocate: true));
        refresh.VerticalOptions = LayoutOptions.Center;
        header.Add(refresh, 1, 0);

        openOnlyChip = new Border
        {
            StrokeThickness = 1, Padding = new Thickness(12, 6),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 14 },
            Content = Ui.H(6, Icons.Get("check", 14, C.Teal), openOnlyLabel),
            HorizontalOptions = LayoutOptions.Start,
        };
        Ui.OnTap(openOnlyChip, () => { openOnly = !openOnly; StyleOpenOnly(); RenderList(pushMap: true); });
        StyleOpenOnly();

        typeTabs.Changed += (_, _) => { selectedId = null; _ = ReloadAsync(relocate: false); };

        var mapCard = new Border
        {
            Content = mapHost, StrokeThickness = 1, Stroke = C.Line, BackgroundColor = C.Segment,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 20 },
        };

        // 지도는 스크롤 영역 밖에 고정한다(지도 안에서 끄는 동작과 화면 스크롤이 서로 엉키지 않게)
        // 길찾기는 앱 안이 아니라 카카오맵에서 열린다는 것을 미리 알려 준다
        var routeNote = Ui.H(4, Icons.Get("info", 13, C.Body), Ui.Text("길찾기는 카카오맵(앱이 없으면 웹)에서 열려요", 11, C.Body));
        var top = Ui.V(0, header, Ui.Gap(14), typeTabs, Ui.Gap(12), mapCard, Ui.Gap(6), routeNote, Ui.Gap(10), openOnlyChip);
        top.Padding = new Thickness(Space.Side, 0, Space.Side, 8);
        var body = Ui.V(0, status, list, Ui.Gap(10), sourceLabel, Ui.Gap(16));
        body.Padding = new Thickness(Space.Side, 4, Space.Side, 0);

        var root = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, BackgroundColor = C.Bg };
        root.Add(top, 0, 0);
        root.Add(new ScrollView { Content = body }, 0, 1);
        Content = root;

        // 설정 앱에서 위치를 허용하고 돌아오면(앱이 다시 앞으로 나옴) 다시 불러오기 위해, 화면에 붙을 때 창의 Resumed 신호를 받는다
        Loaded += (_, _) => HookResume();
        Unloaded += (_, _) => UnhookResume();
    }

    void HookResume()
    {
        if (Window is not { } window || ReferenceEquals(window, resumeHooked)) return;
        UnhookResume();
        resumeHooked = window;
        window.Resumed += OnWindowResumed;
    }

    void UnhookResume()
    {
        if (resumeHooked is null) return;
        resumeHooked.Resumed -= OnWindowResumed;
        resumeHooked = null;
    }

    /// <summary>
    /// 앱이 다시 앞으로 나왔을 때(설정 앱에서 돌아옴 등). 위치 안내 카드가 떠 있었고 이제 권한이 있으면 바로 찾는다.
    /// (2026-11-19 실기기: 설정에서 허용하고 돌아와도 화면이 그대로라 [위치 허용]을 한 번 더 눌러야 했음)
    /// </summary>
    void OnWindowResumed(object? sender, EventArgs e)
    {
        if (!waitingForPermission) return;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                if (await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>() == PermissionStatus.Granted)
                    await ReloadAsync(relocate: true);
            }
            catch (Exception ex) { AppLogSafe($"resume check failed: {ex.Message}"); }
        });
    }

    /// <summary>탭을 열 때마다 불린다. 처음 한 번만 위치·지도를 준비한다.</summary>
    public void Bind()
    {
        if (started) return;
        started = true;
        _ = ReloadAsync(relocate: true);
    }

    void StyleOpenOnly()
    {
        openOnlyChip.BackgroundColor = openOnly ? C.Mint : C.Surface;
        openOnlyChip.Stroke = openOnly ? C.Mint : C.Line;
        openOnlyLabel.TextColor = openOnly ? C.Teal : C.Body;
        if (openOnlyChip.Content is HorizontalStackLayout row && row.Children[0] is View icon) icon.IsVisible = openOnly;
        // 응급실은 모두 24시간이라 필터가 필요 없다
        openOnlyChip.IsVisible = CurrentType != PlaceTypes.Emergency;
    }

    // ── 위치 ────────────────────────────────────────────

    async Task<bool> EnsureLocationPermissionAsync()
    {
        var status = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
        if (status == PermissionStatus.Granted) return true;
        status = await Permissions.RequestAsync<Permissions.LocationWhenInUse>();
        return status == PermissionStatus.Granted;
    }

    /// <summary>
    /// 안내 카드의 [위치 허용]. 안드로이드는 사용자가 거부를 거듭하면 그 앱을 "다시 묻지 않음"으로 바꾸고, 그 뒤로는 앱이 요청해도
    /// 허용 창을 띄우지 않는다(2026-11-19 실기기: 버튼을 눌러도 아무 반응이 없었음).
    /// 이 카드는 한 번 요청해서 거부된 뒤에만 뜨므로, 이때 ShouldShowRationale이 false면 더 물어볼 수 없는 상태다 → 설정 화면으로 안내한다.
    /// </summary>
    async Task AskLocationAsync()
    {
        try
        {
            if (await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>() != PermissionStatus.Granted
                && !Permissions.ShouldShowRationale<Permissions.LocationWhenInUse>())
            {
                await OpenLocationSettingsAsync();
                return;
            }
        }
        catch (Exception ex) { AppLogSafe($"permission check failed: {ex.Message}"); }
        await ReloadAsync(relocate: true);
    }

    /// <summary>설정에서 위치를 허용하도록 안내하고 앱 설정 화면을 연다. 허용하고 돌아오면 OnWindowResumed가 다시 불러온다</summary>
    static async Task OpenLocationSettingsAsync()
    {
        if (MainTabsPage.Instance is { } page &&
            !await Dialog.ConfirmAsync(page, "설정에서 위치를 허용해 주세요",
                "위치 권한이 '허용 안 함'으로 되어 있어 앱에서 다시 물어볼 수 없어요. 설정의 권한 → 위치에서 '앱 사용 중에만 허용'을 골라 주세요. 허용하고 돌아오면 바로 찾아 드릴게요.",
                "설정 열기", "취소"))
            return;
        AppInfo.Current.ShowSettingsUI();
    }

    static async Task<Location?> FindLocationAsync()
    {
        try
        {
            var fresh = await Geolocation.Default.GetLocationAsync(new GeolocationRequest(GeolocationAccuracy.Medium, TimeSpan.FromSeconds(10)));
            return fresh ?? await Geolocation.Default.GetLastKnownLocationAsync();
        }
        catch (FeatureNotEnabledException) { return null; }   // 휴대폰 위치(GPS)가 꺼져 있음
        catch (Exception ex)
        {
            AppLogSafe($"location failed: {ex.Message}");
            return await Geolocation.Default.GetLastKnownLocationAsync();
        }
    }

    // ── 불러오기 ────────────────────────────────────────

    async Task ReloadAsync(bool relocate)
    {
        if (busy) return;
        busy = true;
        var typeAtStart = CurrentType;
        StyleOpenOnly();
        try
        {
            if (relocate || here is null)
            {
                if (!await EnsureLocationPermissionAsync()) { ShowPermissionNeeded(); return; }
                waitingForPermission = false;
                ShowLoading("내 위치를 찾고 있어요");
                here = await FindLocationAsync();
                if (here is null) { ShowLocationOff(); return; }
                loaded.Clear();
            }

            await EnsureMapAsync();

            var type = CurrentType;
            if (!loaded.TryGetValue(type, out var result))
            {
                ShowLoading($"주변 {PlaceTypes.Labels[typeTabs.Index]}을 찾고 있어요");
                result = await ApiClient.GetNearbyPlacesAsync(type, here.Latitude, here.Longitude);
                loaded[type] = result;
            }
            if (type != CurrentType) return;   // 기다리는 동안 다른 탭을 눌렀으면 아래 finally에서 그 탭을 다시 불러온다
            status.Content = null;
            RenderList(pushMap: true);
        }
        catch (ApiException ex)
        {
            ShowError(ex.Code switch
            {
                "PLACES_NOT_CONFIGURED" => "주변 병원 찾기가 아직 준비되지 않았어요. 잠시 후 다시 시도해 주세요.",
                "PLACES_UNAVAILABLE" => "병원·약국 정보를 잠시 불러올 수 없어요. 잠시 후 다시 시도해 주세요.",
                "INVALID_LOCATION" => "국내 위치에서만 찾을 수 있어요.",
                _ => ex.Message,
            });
        }
        catch (Exception ex)
        {
            AppLogSafe($"places failed: {ex}");
            ShowError("목록을 불러오지 못했어요. 잠시 후 다시 시도해 주세요.");
        }
        finally
        {
            busy = false;
            // 불러오는 동안 다른 종류를 눌렀으면(그때는 busy라 무시됨) 지금 고른 종류를 이어서 불러온다
            if (CurrentType != typeAtStart && here is not null) _ = ReloadAsync(relocate: false);
        }
    }

    // ── 지도(WebView) ───────────────────────────────────

    /// <summary>카카오 지도 페이지를 한 번만 만든다. 키를 받아 HTML에 넣고, 기준 주소는 서버 주소(카카오 콘솔에 등록한 도메인)로 둔다.</summary>
    async Task EnsureMapAsync()
    {
        if (web is not null || mapFailed) return;
        try
        {
            var config = await ApiClient.GetPlacesConfigAsync();
            string html;
            await using (var stream = await FileSystem.OpenAppPackageFileAsync("places_map.html"))
            using (var reader = new StreamReader(stream))
                html = (await reader.ReadToEndAsync()).Replace("{{KAKAO_JS_KEY}}", Uri.EscapeDataString(config.KakaoJavaScriptKey));

            web = new WebView { Source = new HtmlWebViewSource { Html = html, BaseUrl = AppConfig.ApiBaseUrl.TrimEnd('/') + "/" } };
            web.Navigating += OnMapNavigating;
            mapHost.Content = web;

            var until = DateTime.UtcNow + MapReadyTimeout;
            while (DateTime.UtcNow < until)
            {
                await Task.Delay(300);
                var ready = await web.EvaluateJavaScriptAsync("window.mapReady ? 'yes' : (window.mapError ? 'error' : 'no')");
                if (ready == "yes") { mapReady = true; break; }
                if (ready == "error") break;
            }
            if (!mapReady) ShowMapUnavailable();
        }
        catch (ApiException) { throw; }   // 설정이 없는 경우 등은 화면 안내로
        catch (Exception ex)
        {
            AppLogSafe($"map init failed: {ex.Message}");
            ShowMapUnavailable();
        }
    }

    void ShowMapUnavailable()
    {
        mapFailed = true;
        mapHost.Content = new VerticalStackLayout
        {
            Spacing = 8, VerticalOptions = LayoutOptions.Center, Padding = new Thickness(24, 0),
            Children =
            {
                Icons.Get("map-pin", 28, C.Body),
                Ui.Text("지도를 불러오지 못했어요", 15, C.Ink, true, 1.3, TextAlignment.Center),
                Ui.Text("아래 목록의 '길찾기'로 위치를 볼 수 있어요.", 12, C.Body, false, 1.4, TextAlignment.Center),
            },
        };
    }

    /// <summary>지도에서 마커를 누르면 페이지가 waveeye-map://select/{id}로 이동하려 한다 → 막고 그 장소를 고른다.</summary>
    void OnMapNavigating(object? sender, WebNavigatingEventArgs e)
    {
        if (!e.Url.StartsWith("waveeye-map://", StringComparison.OrdinalIgnoreCase)) return;
        e.Cancel = true;
        const string prefix = "waveeye-map://select/";
        if (e.Url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            selectedId = Uri.UnescapeDataString(e.Url[prefix.Length..].TrimEnd('/'));
            MainThread.BeginInvokeOnMainThread(() => RenderList(pushMap: false));   // 지도는 이미 그 마커로 옮겨 갔다
        }
    }

    async Task PushToMapAsync()
    {
        if (web is null || !mapReady || here is null) return;
        var items = Visible().Select(p => new
        {
            id = p.Id, name = p.Name, lat = p.Latitude, lng = p.Longitude, open = p.IsOpenNow,
            mark = CurrentType == PlaceTypes.Emergency ? "응" : CurrentType == PlaceTypes.Pharmacy ? "약" : MarkLetter(p.Kind),
        });
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(items)));
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string lat = here.Latitude.ToString(inv), lng = here.Longitude.ToString(inv);
        var zoomEmergencyInOneLevel = CurrentType == PlaceTypes.Emergency ? "true" : "false";
        await web.EvaluateJavaScriptAsync($"setMe({lat},{lng}); setPlacesB64('{b64}','{PlaceTypes.MarkerColor(CurrentType)}',{lat},{lng},{zoomEmergencyInOneLevel})");
        if (selectedId is not null) await FocusOnMapAsync(selectedId);
    }

    async Task FocusOnMapAsync(string id)
    {
        if (web is null || !mapReady) return;
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(id));
        await web.EvaluateJavaScriptAsync($"focusPlace(new TextDecoder().decode(Uint8Array.from(atob('{b64}'), c => c.charCodeAt(0))))");
    }

    /// <summary>병원 마커 글자: 세부 종류의 첫 글자(의원→의, 병원→병, 종합병원→종, 한의원→한, 치과의원→치)</summary>
    static string MarkLetter(string kind) => string.IsNullOrWhiteSpace(kind) ? "병" : kind.Trim()[..1];

    // ── 목록 ────────────────────────────────────────────

    /// <summary>이 종류로 보여 줄 곳(병원은 심박·호흡과 관계가 적은 진료과를 뺀다, PlaceTypes.IsRelevant)</summary>
    IEnumerable<PlaceItem> Relevant()
    {
        if (!loaded.TryGetValue(CurrentType, out var result)) return Array.Empty<PlaceItem>();
        return CurrentType == PlaceTypes.Hospital ? result.Items.Where(PlaceTypes.IsRelevant) : result.Items;
    }

    IEnumerable<PlaceItem> Visible()
    {
        var items = Relevant();
        return openOnly && CurrentType != PlaceTypes.Emergency ? items.Where(p => p.IsOpenNow) : items;
    }

    /// <param name="pushMap">true면 지도 마커도 다시 그린다(종류·필터가 바뀐 경우). 한 곳을 고른 경우는 false(지도 확대 상태 유지)</param>
    void RenderList(bool pushMap)
    {
        list.Children.Clear();
        sourceLabel.Text = "";
        if (!loaded.TryGetValue(CurrentType, out var result)) return;

        var items = Visible().ToList();
        // 고른 곳을 맨 위로
        if (selectedId is not null && items.FirstOrDefault(p => p.Id == selectedId) is { } sel)
        {
            items.Remove(sel);
            items.Insert(0, sel);
        }

        var label = PlaceTypes.Labels[typeTabs.Index];
        int relevantCount = Relevant().Count();
        if (relevantCount == 0)
        {
            list.Add(EmptyCard($"근처에서 {label}을 찾지 못했어요", "다른 종류를 고르거나, 위치를 옮긴 뒤 '내 위치 다시 찾기'를 눌러 주세요."));
        }
        else if (items.Count == 0)
        {
            var showAll = new ActionButton($"전체 {label} {relevantCount}곳 보기", false, null, 46)
                .OnClick(() => { openOnly = false; StyleOpenOnly(); RenderList(pushMap: true); });
            list.Add(EmptyCard($"지금 영업 중으로 확인된 {label}이 없어요", "영업시간 정보가 없는 곳은 '영업 중'으로 표시하지 않아요.", showAll));
        }
        else
        {
            list.Add(Ui.Text($"가까운 순 · {items.Count}곳", 13, C.Body, true));
            if (CurrentType == PlaceTypes.Hospital)
                list.Add(Ui.Caption("치과·한의원·피부과처럼 심박·호흡과 관계가 적은 진료과는 빼고 보여 드려요."));
            foreach (var p in items) list.Add(PlaceCard(p));
        }
        sourceLabel.Text = $"자료: {result.Source} · {result.CheckedAt:HH:mm} 기준. 영업시간은 기관 사정에 따라 다를 수 있으니 방문 전 전화로 확인해 주세요.";
        if (pushMap) _ = PushToMapAsync();
    }

    View PlaceCard(PlaceItem p)
    {
        bool selected = p.Id == selectedId;
        var head = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 8 };
        head.Add(Ui.Text(p.Name, 16, C.Ink, true), 0, 0);
        var badge = OpenBadge(p.OpenStatus);
        badge.VerticalOptions = LayoutOptions.Start;
        head.Add(badge, 1, 0);

        var meta = $"{p.Kind} · {p.DistanceText}" + (p.TodayHours is { } h && p.OpenStatus != "ALWAYS" ? $" · 오늘 {h}" : "");
        var body = Ui.V(6, head, Ui.Text(meta, 13, C.Body));
        if (!string.IsNullOrWhiteSpace(p.Address)) body.Add(Ui.Caption(p.Address));

        var call = new ActionButton("전화", false, "phone", 42);
        if (p.CallNumber is { } number) call.OnClick(() => Call(number));
        else call.Enabled = false;
        var onMap = new ActionButton("지도", false, "map-pin", 42).OnClick(() => Select(p));
        var route = new ActionButton("길찾기", false, "navigation", 42).OnClick(() => _ = OpenRouteAsync(p));
        body.Add(Ui.Gap(4));
        body.Add(Ui.Columns(8, call, onMap, route));

        var card = Ui.Card(body, selected ? C.Mint : C.Surface, selected ? C.Teal : C.Line, 18, new Thickness(16, 14));
        Ui.OnTap(card, () => Select(p));
        return card;
    }

    static View OpenBadge(string status) => status switch
    {
        "OPEN" => Ui.Badge("영업 중", C.Teal, C.Mint),
        "ALWAYS" => Ui.Badge("24시간", C.Teal, C.Mint),
        "CLOSED" => Ui.Badge("영업 종료", C.Body, C.Chip),
        _ => Ui.Badge("시간 정보 없음", C.Body, C.Chip),
    };

    void Select(PlaceItem p)
    {
        selectedId = p.Id;
        RenderList(pushMap: false);
        _ = FocusOnMapAsync(p.Id);
    }

    void Call(string number)
    {
        try { PhoneDialer.Default.Open(number); }   // 전화 앱을 번호가 입력된 채로 연다(바로 걸지는 않음)
        catch (Exception ex)
        {
            AppLogSafe($"dial failed: {ex.Message}");
            _ = Clipboard.Default.SetTextAsync(number);
        }
    }

    /// <summary>
    /// 카카오맵 길찾기(앱이 있으면 앱, 없으면 웹). 도착지만 정하면 출발지는 카카오맵이 내 위치로 잡는다.
    /// 앱 안 지도(카카오 지도 웹 SDK)에는 경로 안내 기능이 없어서, 길 안내는 카카오맵으로 넘긴다. 넘기기 전에 한 번 확인한다.
    /// </summary>
    static async Task OpenRouteAsync(PlaceItem p)
    {
        if (MainTabsPage.Instance is { } page &&
            !await Dialog.ConfirmAsync(page, "카카오맵으로 이동할까요?",
                $"'{p.Name}'까지의 길찾기는 카카오맵에서 안내해요. 카카오맵 앱이 없으면 웹 브라우저로 열려요.",
                "카카오맵 열기", "취소"))
            return;

        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var url = $"https://map.kakao.com/link/to/{Uri.EscapeDataString(p.Name)},{p.Latitude.ToString(inv)},{p.Longitude.ToString(inv)}";
        try { await Launcher.Default.OpenAsync(new Uri(url)); }
        catch (Exception ex) { AppLogSafe($"route open failed: {ex.Message}"); }
    }

    // ── 상태 안내 ────────────────────────────────────────

    void ShowLoading(string text)
    {
        list.Children.Clear();
        sourceLabel.Text = "";
        status.Content = Ui.V(10,
            new ActivityIndicator { IsRunning = true, Color = C.Teal, WidthRequest = 28, HeightRequest = 28 },
            Ui.Text(text, 14, C.Body, false, 1.3, TextAlignment.Center));
    }

    void ShowPermissionNeeded()
    {
        waitingForPermission = true;
        list.Children.Clear();
        // 버튼은 하나만: [위치 허용]이 물어볼 수 있으면 허용 창을, 더 물어볼 수 없으면 설정 안내를 띄운다(AskLocationAsync).
        // 예전의 [설정 열기]는 같은 일을 더 번거롭게 해서 뺐다(2026-11-20 사용자 의견).
        var actions = new ActionButton("위치 허용", true, "map-pin", 46).OnClick(() => _ = AskLocationAsync());
        status.Content = Ui.AmberCard("map-pin", "위치를 허용해 주세요",
            "내 주변 병원·약국·응급실을 찾으려면 위치가 필요해요. 위치는 찾을 때만 쓰고 저장하지 않아요.", actions);
    }

    void ShowLocationOff()
    {
        list.Children.Clear();
        var retry = new ActionButton("다시 찾기", false, "refresh", 46).OnClick(() => _ = ReloadAsync(relocate: true));
        status.Content = Ui.AmberCard("map-pin", "내 위치를 찾지 못했어요", "휴대폰의 위치(GPS)가 켜져 있는지 확인한 뒤 다시 찾아 주세요.", retry);
    }

    void ShowError(string message)
    {
        list.Children.Clear();
        var retry = new ActionButton("다시 시도", false, "refresh", 46).OnClick(() => { loaded.Remove(CurrentType); _ = ReloadAsync(relocate: false); });
        status.Content = Ui.AmberCard("alert", "목록을 불러오지 못했어요", message, retry);
    }

    static View EmptyCard(string title, string body, View? action = null)
    {
        var stack = Ui.V(10, Ui.IconBadge("map-pin", 44, 22, C.Teal, C.Mint, 22),
            Ui.Text(title, 16, C.Ink, true, 1.35, TextAlignment.Center),
            Ui.Text(body, 13, C.Body, false, 1.5, TextAlignment.Center));
        if (action is not null) stack.Add(action);
        return Ui.Card(stack, C.Surface, C.Line, 20, new Thickness(18, 20));
    }

    static void AppLogSafe(string message) => AppLog.Warn($"places: {message}");   // 배포용 빌드에서도 logcat(WaveEye)에 남는다
}

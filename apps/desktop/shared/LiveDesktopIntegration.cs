using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Maqtoop.Desktop.Core;
using Microsoft.Win32;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    static string ApiAddressPreference(string role) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Maqtoop", role, "api-url.txt");

    static string ConnectedFile => Path.Combine(AppContext.BaseDirectory,"connected-url.txt");
    static bool ConnectedInstall => File.Exists(ConnectedFile);
    internal static InterfaceWindow OpenSignIn(string role)
    {
        if (ConnectedInstall || Environment.GetCommandLineArgs().Contains("--connected"))
        {
            var configured=File.ReadAllText(ConnectedFile).Trim();
            if (!Uri.TryCreate(configured,UriKind.Absolute,out var server) ||
                !CatalogApi.IsSupportedBaseUri(server) || server.Scheme!=Uri.UriSchemeHttps || server.IsLoopback)
                throw new InvalidOperationException("عنوان خادم الشبكة غير صالح.");
            return new InterfaceWindow(role,server);
        }
        var preference = ApiAddressPreference(role);
        var packaged = Path.Combine(AppContext.BaseDirectory, "api-url.txt");
        var localAddress = new Uri("http://127.0.0.1:3000");
        string? value = "";
        try
        {
            value = Environment.GetEnvironmentVariable("MAQTOOP_API_URL")
                ?? (File.Exists(preference) ? File.ReadAllText(preference) : null)
                ?? (File.Exists(packaged) ? File.ReadAllText(packaged) : null);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        if (value == null) return new InterfaceWindow(role, localAddress);
        if (Uri.TryCreate(value.Trim(), UriKind.Absolute, out var address) && CatalogApi.IsSupportedBaseUri(address))
            return new InterfaceWindow(role, address);
        var window = new InterfaceWindow(role, localAddress);
        window.signIn?.SetMessage("تحقق من عنوان الخادم من إعداد الاتصال.");
        return window;
    }

    internal static InterfaceWindow OpenLocalDemoSignIn(string role) =>
        new(role, startLive: true, apiUri: LocalDemoRuntime.ServiceUri, localDemoMode: true);

    readonly bool liveMode;
    readonly bool localDemoMode;
    CatalogApi? liveApi;
    SessionGuard? liveGuard;
    readonly ScrollViewer liveScrollViewer = new();
    bool liveClosing;
    Border? livePrivacyCover;
    TextBlock? livePrivacyStatus;
    Button? livePrivacyResume;
    SignInView? signIn;
    bool openingWorkspace;


#if ADMIN
    readonly List<OptionItem> liveMerchants = new();
    readonly List<OptionItem> liveMerchantBranches = new();
    readonly List<Draft> liveAdminDrafts = new();
    readonly List<AdminAccountItem> liveAccounts = new();
    readonly List<AdminSkuItem> liveSkus = new();
    readonly List<AdminOfferItem> liveOffers = new();
    readonly List<JsonObject> liveAdminOrders = new();
    readonly List<JsonObject> liveAdminCouriers = new();
    readonly List<JsonObject> liveAdminMessages = new();
    Draft? liveSelectedAdminDraft;
    readonly List<BitmapSource> liveAdminImages = new();
#else
    readonly List<OptionItem> liveBranches = new();
    readonly List<Draft> liveMerchantDrafts = new();
    readonly List<JsonObject> liveMerchantOrders = new();
    readonly List<JsonObject> liveMerchantPos = new();
    readonly List<JsonObject> liveMerchantBatches = new();
    OptionItem? liveSelectedBranch;
    Draft? liveEditingDraft;
    JsonObject liveDraftContent = new();
    readonly Dictionary<string, BitmapSource> liveDraftImages = new();
    WriteIntent? livePendingMerchantWrite;
    string? liveSavedMerchantPayloadJson;
    string? liveMerchantPriceError;
    string? liveMerchantConflictMessage;
#endif

    public InterfaceWindow(string role, Uri apiUri) : this(role, startLive: true, apiUri: apiUri)
    {
    }

    InterfaceWindow(string role, bool startLive, Uri? apiUri, bool localDemoMode = false)
    {
        this.role = role;
        liveMode = startLive;
        this.localDemoMode = localDemoMode;
        var manifest = JsonDocument.Parse(File.ReadAllText(System.IO.Path.Combine(assets, "screens.json")));
        screens = manifest.RootElement.GetProperty("screens").EnumerateArray()
            .Where(s => s.GetProperty("role").GetString() == role && s.GetProperty("platform").GetString() == "windows")
            .Select(s => s.Clone()).ToList();
        var fonts = manifest.RootElement.GetProperty("fonts").EnumerateArray().ToList();
        var font = fonts.First(f => f.GetProperty("family").GetString() == "Maqtoob");
        var fontFile = System.IO.Path.Combine(assets, font.GetProperty("path").GetString()!);
        var fontDirectory = Directory.Exists(System.IO.Path.Combine(assets, "fonts"))
            ? System.IO.Path.Combine(assets, "fonts")
            : System.IO.Path.GetDirectoryName(fontFile)!;
        var fontBase = new Uri(fontDirectory + System.IO.Path.DirectorySeparatorChar);
        var exactFonts = Fonts.GetFontFamilies(fontBase).ToList();
        if (!exactFonts.Any(f => f.FamilyNames.Values.Contains("Noto Sans Arabic")) ||
            !exactFonts.Any(f => f.FamilyNames.Values.Contains("Noto Sans")))
            throw new InvalidOperationException("Original reference fonts are missing; system-font substitution is not allowed.");
        arabic = new FontFamily(fontBase, "./#Noto Sans Arabic, ./#Noto Sans");
        FontFamily = arabic;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"/{GetType().Assembly.GetName().Name};component/Views/ReferenceTheme.xaml", UriKind.Relative)
        });
        Title = role == "admin" ? "مقطوب | الإدارة" : "مقطوب | التاجر";
        Width = Math.Min(1280, SystemParameters.WorkArea.Width);
        Height = Math.Min(850, SystemParameters.WorkArea.Height);
        MinWidth = Math.Min(400, Width); MinHeight = Math.Min(320, Height);
        if (liveMode) Loaded += (_, _) => WindowState = WindowState.Maximized;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        Background = ColorBrush("#f6f6f8");

        // Continue the original surface under the Viewbox when the window is taller than the reference.
        var workspace = new DockPanel { FlowDirection = FlowDirection.LeftToRight };
        var edge = SidebarStart / ReferenceWidth;
        var rail = Color.FromRgb(32, 33, 42);
        var surface = Color.FromRgb(246, 246, 249);
        workspace.Background = new LinearGradientBrush(new GradientStopCollection
        {
            new(surface, 0), new(surface, edge), new(rail, edge), new(rail, 1)
        }, 0);
        workspace.Background.Freeze();
        canvas.Background = workspace.Background;
        referenceViewport.Children.Add(canvas);
        canvas.RenderTransform = new TranslateTransform(0, -30);
        var view = new Viewbox
        {
            Stretch = Stretch.Uniform,
            StretchDirection = System.Windows.Controls.StretchDirection.Both,
            Child = referenceViewport,
            VerticalAlignment = VerticalAlignment.Top
        };
        liveScrollViewer.Content = view;
        liveScrollViewer.VerticalScrollBarVisibility = role=="merchant" && liveMode ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Auto;
        liveScrollViewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        workspace.Children.Add(liveScrollViewer);

        if (liveMode)
        {
            var host = new Grid { FlowDirection = FlowDirection.LeftToRight };
            host.Children.Add(workspace);
            if (SynchronizationContext.Current == null)
                SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(Dispatcher));
            ConfigureLiveApi(apiUri ?? new Uri("http://127.0.0.1:3000"));
            livePrivacyCover = BuildPrivacyCover();
            host.Children.Add(livePrivacyCover);
            signIn = new SignInView(role, ReferenceIcon("i-eye", ColorBrush("#5b6069")),
                ReferenceIcon("i-user", ColorBrush("#68758a")),
                SignInFromFormAsync, localDemoMode || ConnectedInstall ? null : ShowLiveServerDialogAsync);
            host.Children.Add(signIn);
            HookLiveWindowLifecycle();
            Content = host;
            UpdateLivePrivacyCover();
        }
        else
        {
            Content = workspace;
        }

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && history.Count > 0)
            {
                var prev = history.Pop();
                if (!liveMode || CanLiveNavigate(prev)) Navigate(prev, false);
                e.Handled = true;
            }
            if (e.Key == Key.F2)
            {
                if (!liveMode || liveGuard?.IsActive == true) OpenReferenceDirectory();
                else ShowLiveMessage("تسجيل الدخول مطلوب", "سجّل الدخول بحسابك المخول قبل استعراض الشاشات.");
                e.Handled = true;
            }
            if (liveMode && liveGuard?.IsActive != true) return;
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.P)
            {
                e.Handled=true;
#if !ADMIN
                if (liveMode)
                {
                    if (current=="M45" && SelectedSale() is { } receipt) ShowLocalInvoice(receipt);
                    else if (IsMerchantRegister(current) && activeTables.FirstOrDefault()?.Visible.Count>0) PrintMerchantRegister();
                    else ShowLiveMessage("الطباعة","افتح فاتورة بيع أو كشفًا يحتوي على سجلات للطباعة.");
                    return;
                }
#endif
#if ADMIN
                if (liveMode && deskSheet is not {Rows.Count: > 0})
                {
                    ShowLiveMessage("الطباعة","افتح جدولاً يحتوي على نتائج للطباعة.");
                    return;
                }
#endif
                PrintDesktopPage();
            }
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.J) { ShowJournal(); e.Handled = true; }
        };

        if (screens.Count > 0)
        {
            var startId = liveMode ? (role == "admin" ? "A01" : "M16") : (role == "admin" ? "A02" : "M16");
            Navigate(startId, false);
        }
    }

    void ConfigureLiveApi(Uri apiUri)
    {
        liveGuard?.Dispose();
        liveApi?.Dispose();
        liveApi = new CatalogApi(apiUri, useProxy: !localDemoMode);
        liveGuard = new SessionGuard(liveApi, role);
        var hadSession = false;
        liveGuard.Changed += (_, _) => Dispatcher.Invoke(() =>
        {
            UpdateLivePrivacyCover();
            if (liveGuard?.IsActive != true) CloseSessionDialogs();
            var sessionEnded = hadSession && liveGuard?.Current == null;
            hadSession = liveGuard?.Current != null;
            if (!sessionEnded) return;

            ClearLiveSessionData();
            Navigate(role == "admin" ? "A01" : "M16", false);
            signIn?.SetMessage(liveGuard?.Error ?? "");
        });
    }

    Border BuildPrivacyCover()
    {
        var panel = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Width = 420,
            FlowDirection = FlowDirection.RightToLeft
        };
        panel.Children.Add(new TextBlock
        {
            Text = "البيانات الخاصة محجوبة",
            FontFamily = arabic,
            FontSize = 20,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 8)
        });
        livePrivacyStatus = new TextBlock
        {
            FontFamily = arabic,
            TextWrapping = TextWrapping.Wrap,
            Foreground = ColorBrush("#626774"),
            Margin = new Thickness(0, 0, 0, 14)
        };
        panel.Children.Add(livePrivacyStatus);
        var resumeBtn = new Button { Content = "إعادة التحقق من الجلسة", Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 0, 8) };
        livePrivacyResume = resumeBtn;
        resumeBtn.Click += async (_, _) =>
        {
            if (liveGuard != null) await liveGuard.ResumeAsync();
            UpdateLivePrivacyCover();
        };
        var logoutBtn = new Button { Content = "تسجيل الخروج", Padding = new Thickness(14, 8, 14, 8) };
        logoutBtn.Click += async (_, _) => await LiveLogoutAsync();
        panel.Children.Add(resumeBtn);
        panel.Children.Add(logoutBtn);
        return new Border { Background = ColorBrush("#f6f6f8"), Visibility = Visibility.Collapsed, Child = panel };
    }

    void UpdateLivePrivacyCover()
    {
        if (livePrivacyCover == null || liveGuard == null) return;
        if (signIn != null) signIn.Visibility = (openingWorkspace || liveGuard.Current == null) ? Visibility.Visible : Visibility.Collapsed;
        liveScrollViewer.Visibility = liveGuard.IsActive && !openingWorkspace ? Visibility.Visible : Visibility.Collapsed;
        if (livePrivacyResume != null) livePrivacyResume.IsEnabled = !liveGuard.IsBusy;
        if (livePrivacyStatus != null)
            livePrivacyStatus.Text = liveGuard.IsBusy
                ? "جارٍ التحقق من الجلسة مع الخادم…"
                : liveGuard.Error ?? "أعد التحقق من الجلسة لإظهار البيانات.";
        livePrivacyCover.Visibility = liveGuard.Current != null && !liveGuard.IsActive
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    void HookLiveWindowLifecycle()
    {
#if !ADMIN
        StartMerchantNoticeRefresh();
#endif
        var application = Application.Current;
        void OnAppDeactivated(object? sender, EventArgs e)
        {
            if (liveClosing) return;
            ClearPasswordInputs();
            if (role == "admin" && liveGuard?.Current != null) liveGuard.Suspend();
        }
        async void OnAppActivated(object? sender, EventArgs e)
        {
            if (liveClosing || liveGuard == null) return;
            if (liveGuard.IsSuspended) await liveGuard.ResumeAsync();
            UpdateLivePrivacyCover();
        }
        application.Deactivated += OnAppDeactivated;
        application.Activated += OnAppActivated;
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized)
            {
                ClearPasswordInputs();
                liveGuard?.Suspend();
            }
        };
        SystemEvents.SessionSwitch += OnLiveSessionSwitch;
        Closed += (_, _) =>
        {
            liveClosing = true;
            application.Deactivated -= OnAppDeactivated;
            application.Activated -= OnAppActivated;
            SystemEvents.SessionSwitch -= OnLiveSessionSwitch;
            ClearPasswordInputs();
            liveGuard?.Dispose();
            liveApi?.Dispose();
        };
    }

    void OnLiveSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionLogoff)
        {
            Dispatcher.Invoke(() =>
            {
                ClearPasswordInputs();
                liveGuard?.Suspend();
            });
        }
    }

    void ClearPasswordInputs()
    {
        foreach (var pw in canvas.Children.OfType<PasswordBox>()) pw.Clear();
        signIn?.ClearPassword();
    }

    void ClearLiveSessionData()
    {
        history.Clear();
        edits.Clear();
        referenceTables.Clear();
        selectedReferenceRow = null;
#if ADMIN
        ClearDesk();
        liveMerchants.Clear();
        liveMerchantBranches.Clear();
        liveAdminDrafts.Clear();
        liveAccounts.Clear();
        liveSkus.Clear();
        liveOffers.Clear();
        liveAdminOrders.Clear();
        liveAdminCouriers.Clear();
        liveAdminMessages.Clear();
        liveSelectedAdminDraft = null;
        liveAdminImages.Clear();
#else
        ClearMerchantBranchContext();
        liveBranches.Clear();
        liveMerchantDrafts.Clear();
        liveMerchantOrders.Clear();
        liveMerchantPos.Clear();
        liveMerchantBatches.Clear();
        dashboardOrdersLoaded = dashboardPosLoaded = dashboardBatchesLoaded = false;
        liveSelectedBranch = null;
        liveEditingDraft = null;
        liveDraftContent = new();
        liveDraftImages.Clear();
        merchantImage = null;
        livePendingMerchantWrite = null;
        liveMerchantConflictMessage = null;
        trade = new();
        expandedTradeSection = null;
        tradeMenu = null;
        tradeScroller = null;
        ResetMerchantNotices();
#endif
    }

    string LiveIdentityText(string value)
    {
        var session = liveGuard?.IsActive == true ? liveGuard.Current : null;
        return value switch
        {
            "المقر الرئيسي · صنعاء" => "إدارة مقطوب",
            "متصل بالخادم" => session == null ? "بانتظار تسجيل الدخول" : "جلسة نشطة",
            "سلمى يحيى · العمليات" or "أحمد علي · مالك الحساب" => session?.LoginName ?? "",
#if !ADMIN
            "فرع حدة" => liveSelectedBranch?.Label ?? "لا يوجد فرع مخول",
            "نظرة اليوم · فرع حدة" => liveSelectedBranch?.Label ?? "لا يوجد فرع مخول",
#endif
            _ => value
        };
    }

    string? LiveScrubText(JsonElement node, string text, double[] box)
    {
        if (!liveMode) return text;
        if (text is "operations@maqtoob.example" or "••••••••••") return null;
        text = LiveIdentityText(text);
#if !ADMIN
        if (box[0] < SidebarStart && box[1] >= 70)
        {
            if (current is "M18" or "M26" or "M39" && box[1] is >= 148 and < 175 && text.Any(char.IsDigit))
                return "—";
            if (current is "M18" or "M24" && text.Contains("من ٢٤ سجلًا")) return null;
            if (current == "M31" && text == "حالتان") return null;
            if (current == "M17" && text == "٤ منتجات") return null;
            if (current == "M17" && text == "بيع من المتجر مباشرة · فرع حدة")
                return "بيع من المتجر مباشرة · " + (liveSelectedBranch?.Label ?? "لا يوجد فرع مخول");
        }
#endif
        var liveDashboard = current == (role == "admin" ? "A02" : "M16");
        if (liveDashboard && box[0] < 926)
        {
            if (box[1] >= 148 && box[1] < 175 && text.Any(char.IsDigit)) return "—";
            if (box[1] >= 478 && (text.Contains("سجلًا") || text.Contains("حركات حديثة"))) return null;
        }
        if (box[0] < 926 && box[1] >= 120 && activeTables.Count == 0 && current is not ("A01" or "M01"))
        {
            if (text.Contains("مصباح محمول") || text.Contains("مصباح منزلي") || text.Contains("حقيبة يد سوداء") ||
                text.Contains("MQ-20") || text.Contains("PAY-") || text.Contains("SKU-0") || text.Contains("INV-0"))
            {
#if ADMIN
                if (current == "A09" && liveSelectedAdminDraft != null)
                    return text.Replace("مصباح محمول يشحن عبر USB", liveSelectedAdminDraft.Title).Replace("مصباح منزلي", liveSelectedAdminDraft.Title);
#else
                if (current == "M37" && liveEditingDraft != null)
                    return text.Replace("مصباح قابل للحمل", liveEditingDraft.Title).Replace("مصباح محمول يشحن عبر USB", liveEditingDraft.Title);
#endif
                return "—";
            }
            if (current is not ("A02" or "M16" or "A37") && text.Contains("ر.ي") && text.Any(char.IsDigit))
            {
#if !ADMIN
                if (current == "M37" && liveDraftContent["supplyAmount"]?.ToString() is { Length: > 0 } sup)
                    return $"{sup} ر.ي";
#endif
                return "—";
            }
        }
        return text;
    }

    bool HasLiveWorkspace(string id) =>
#if ADMIN
        id is "A01" or "A02" or "A03" or "A06" or "A07" or "A08" or "A09" or "A11" or "A37" or "A46" or "A48";
#else
        id is "M16" or "M17" or "M18" or "M20" or "M22" or "M24" or "M26" or "M29" or "M31" or "M33" or "M37" or "M39" or MerchantNoticesScreen;
#endif

    void RenderUnavailableWorkspace()
    {
        var panel = new Border
        {
            Width = 520, Padding = new Thickness(18, 14, 18, 14),
            Background = Brushes.White, BorderThickness = new Thickness(1),
            BorderBrush = ColorBrush("#e4e6eb"), CornerRadius = new CornerRadius(10),
            FlowDirection = FlowDirection.RightToLeft,
            Child = new TextBlock
            {
                Text = "لا توجد بيانات مسجلة بعد. هذه الشاشة بانتظار الربط.", Foreground = ColorBrush("#5b6069"),
                TextWrapping = TextWrapping.Wrap, FontSize = 14
            }
        };
        Canvas.SetTop(panel, 155);
        Canvas.SetLeft(panel, 380);
        canvas.Children.Add(panel);
    }

#if ADMIN
    static bool IsReviewDisplayField(string label) => label is
        "سعر التاجر" or "سعر العرض للعميل" or "المتغير" or "الوصف" or "سبب الرفض" or "ملاحظة للتاجر";

    string ReviewFieldValue(string label)
    {
        var content = liveSelectedAdminDraft?.Content;
        return label switch
        {
            "سعر العرض للعميل" => CustomerPriceForReview(liveSelectedAdminDraft),
            "سعر التاجر" => content?["supplyAmount"]?.ToString() is { Length: > 0 } amount ? $"{amount} ر.ي" : "—",
            "المتغير" => content?["color"]?.ToString() is { Length: > 0 } color ? color : "—",
            "الوصف" => content?["description"]?.ToString() is { Length: > 0 } description ? description : "—",
            "سبب الرفض" => "أدخل السبب في نافذة المراجعة",
            _ => "—"
        };
    }

    static string CustomerPriceForReview(Draft? draft)
    {
        if (draft == null) return "—";
        return draft.WarrantyApprovals.Count switch
        {
            0 => "بانتظار الاعتماد",
            1 => $"{draft.WarrantyApprovals[0].SaleAmount} ر.ي",
            _ => "بحسب خيار الضمان"
        };
    }
#endif

    void RenderLiveScreenOverlay()
    {
        if (!liveMode || liveGuard?.IsActive != true) return;
#if !ADMIN
        if (current == MerchantNoticesScreen)
        {
            RenderMerchantNotices();
            return;
        }
        if (current == "M33")
        {
            RenderMerchantSettings();
            return;
        }
        if (current == "M29")
        {
            RenderMerchantEmployees();
            return;
        }
        if (current == "M16")
        {
            RenderMerchantDashboard();
            return;
        }
        RenderMerchantLiveEmptyPanels();
#endif
#if ADMIN
        if (current == "A02")
        {
            var grid = new System.Windows.Controls.Primitives.UniformGrid
            {
                Columns = 4,
                Width = 900,
                Height = 114,
                FlowDirection = FlowDirection.RightToLeft
            };
            var pending = liveAdminDrafts.Count(d => d.State == "pending_review");
            var cards = new (string Title, string Value, string Hint)[]
            {
                ("التجار المسجلون", liveMerchants.Count.ToString(), $"الحسابات النشطة: {liveAccounts.Count(a => a.Active)}"),
                ("مسودات بانتظار المراجعة", pending.ToString(), $"إجمالي المسودات: {liveAdminDrafts.Count}"),
                ("الكتالوج المعتمد", liveSkus.Count.ToString(), $"العروض المسجلة: {liveOffers.Count}"),
                ("الطلبات النشطة", liveAdminOrders.Count.ToString(), localDemoMode
                    ? $"فواتير الكاشير: {liveAdminCashSaleCount}"
                    : $"المندوبون: {liveAdminCouriers.Count}")
            };
            foreach (var c in cards)
            {
                var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                stack.Children.Add(new TextBlock { Text = c.Title, FontFamily = arabic, FontSize = 11, Foreground = ColorBrush("#626774"), TextTrimming = TextTrimming.CharacterEllipsis });
                stack.Children.Add(new TextBlock { Text = c.Value, FontFamily = arabic, FontSize = 18, FontWeight = FontWeights.Bold, Foreground = ColorBrush("#151923"), Margin = new Thickness(0, 3, 0, 2), TextTrimming = TextTrimming.CharacterEllipsis });
                stack.Children.Add(new TextBlock { Text = c.Hint, FontFamily = arabic, FontSize = 10, Foreground = ColorBrush("#137333"), TextTrimming = TextTrimming.CharacterEllipsis });
                grid.Children.Add(new Border
                {
                    Background = Brushes.White,
                    BorderBrush = ColorBrush("#e2e4ea"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Margin = new Thickness(6, 0, 6, 0),
                    Padding = new Thickness(12, 8, 12, 8),
                    Child = stack
                });
            }
            grid.Height = 96;
            Canvas.SetLeft(grid, 20);
            Canvas.SetTop(grid, 254);
            canvas.Children.Add(grid);
        }
        else if (current == "A09")
        {
            var reason = liveSelectedAdminDraft?.Reviews.LastOrDefault()?["reason"]?.ToString();
            var bannerText = liveSelectedAdminDraft == null
                ? "لا توجد مسودة محددة — افتح سجلًا من الكتالوج A08 للمراجعة."
                : $"المراجعة الحية: {liveSelectedAdminDraft.Title} · {liveSelectedAdminDraft.Id[..Math.Min(8, liveSelectedAdminDraft.Id.Length)]} · {liveSelectedAdminDraft.State} · v{liveSelectedAdminDraft.Version}/r{liveSelectedAdminDraft.Revision}"
                  + (string.IsNullOrWhiteSpace(reason) ? "" : $" · الملاحظة: {reason}");
            var bar = new Border
            {
                Width = 360, MaxHeight = 36, Background = ColorBrush("#fff8f9"), BorderBrush = ColorBrush("#f3c7ce"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 4, 10, 4), FlowDirection = FlowDirection.RightToLeft,
                Child = new TextBlock { Text = bannerText, FontFamily = arabic, FontSize = 10, Foreground = ColorBrush("#151923"), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis }
            };
            Canvas.SetLeft(bar, 315);
            Canvas.SetTop(bar, 76);
            canvas.Children.Add(bar);
        }
#else
        if (current == "M37")
        {
            RenderDashboardHeader(allowBranchChange: false);
            var reason = liveEditingDraft?.Reviews.LastOrDefault()?["reason"]?.ToString();
            var bannerText = liveEditingDraft == null
                ? $"مسودة جديدة · الفرع: {liveSelectedBranch?.Label ?? "غير محدد"}"
                : $"المسودة الحية: {liveEditingDraft.Title} · {liveEditingDraft.Id[..Math.Min(8, liveEditingDraft.Id.Length)]} · {liveEditingDraft.State} · v{liveEditingDraft.Version}/r{liveEditingDraft.Revision}"
                  + (string.IsNullOrWhiteSpace(reason) ? "" : $" · سبب الإدارة: {reason}");
            var bar = new Border
            {
                MaxWidth = 205, MaxHeight = 37, Background = ColorBrush("#fff8f9"), BorderBrush = ColorBrush("#f3c7ce"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 5, 10, 5), FlowDirection = FlowDirection.RightToLeft,
                Child = new TextBlock { Text = bannerText, FontFamily = arabic, FontSize = 10, Foreground = ColorBrush("#151923"), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis }
            };
            bar.IsHitTestVisible = false;
            Canvas.SetRight(bar, canvas.Width - 650);
            Canvas.SetTop(bar, 82);
            canvas.Children.Add(bar);
            if (liveEditingDraft?.State == "pending_review")
            {
                var withdrawBtn = new Button
                {
                    Content = "سحب من المراجعة",
                    Height = 32,
                    Padding = new Thickness(12, 4, 12, 4),
                    FontFamily = arabic,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Background = Brushes.White,
                    Foreground = ColorBrush("#AB142A"),
                    BorderBrush = ColorBrush("#F3C7CE"),
                    BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand
                };
                System.Windows.Automation.AutomationProperties.SetName(withdrawBtn, "سحب من المراجعة");
                withdrawBtn.Click += async (_, _) => await RunLiveActionAsync(WithdrawMerchantLiveDraftAsync);
                Canvas.SetLeft(withdrawBtn, 234);
                Canvas.SetTop(withdrawBtn, 84.89);
                canvas.Children.Add(withdrawBtn);
            }
        }
#endif
    }

    bool CanLiveNavigate(string targetId)
    {
        if (!liveMode) return true;
        var loginId = role == "admin" ? "A01" : "M16";
        if (targetId == loginId) return true;
        return liveGuard?.IsActive == true;
    }

    async Task LiveLogoutAsync()
    {
        ClearPasswordInputs();
        if (liveGuard != null) await liveGuard.LogoutAsync();
    }

    void ShowLiveMessage(string title, string body) =>
        ShowReferencePrompt(this, title, body);

    static string NormalizeDecimalInput(string raw)
    {
        var sb = new System.Text.StringBuilder(raw.Length);
        foreach (var ch in raw.Trim())
        {
            if (ch is >= '٠' and <= '٩') sb.Append((char)('0' + ch - '٠'));
            else if (ch is >= '۰' and <= '۹') sb.Append((char)('0' + ch - '۰'));
            else if (ch == '٫') sb.Append('.');
            else if (ch is '٬' or ',' or ' ') continue;
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    static bool TryParsePositiveAmount(string raw, out string normalized)
    {
        normalized = NormalizeDecimalInput(raw);
        return normalized.Length <= 27
            && System.Text.RegularExpressions.Regex.IsMatch(normalized, @"^(0|[1-9][0-9]{0,17})(\.[0-9]{1,8})?$")
            && normalized.Any(c => c is >= '1' and <= '9');
    }

    async Task ShowLiveServerDialogAsync()
    {
        if (liveApi == null || localDemoMode || ConnectedInstall) return;
        var ready = await liveApi.ReadyAsync();
        var body = new StackPanel { Margin = new Thickness(18), FlowDirection = FlowDirection.RightToLeft };
        body.Children.Add(new TextBlock
        {
            Text = $"الحالة الحالية للخادم: {(ready ? "متصل وجاهز (PostgreSQL + API)" : "غير متاح أو يتعذر الوصول")}",
            FontWeight = FontWeights.SemiBold,
            Foreground = ColorBrush(ready ? "#137333" : "#ab142a"),
            Margin = new Thickness(0, 0, 0, 12)
        });
        body.Children.Add(new TextBlock { Text = "عنوان الخادم (HTTPS أو خادم محلي للتجربة):" });
        var urlBox = new TextBox
        {
            Text = liveApi.BaseUri.ToString(), FlowDirection = FlowDirection.LeftToRight,
            Margin = new Thickness(0, 6, 0, 12), Padding = new Thickness(8, 6, 8, 6),
            BorderThickness = new Thickness(1), BorderBrush = ColorBrush("#d9dde5")
        };
        body.Children.Add(urlBox);
        var statusText = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = ColorBrush("#ab142a"), Margin = new Thickness(0, 0, 0, 10) };
        body.Children.Add(statusText);
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left };
        var testBtn = new Button { Content = "فحص الاتصال", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0) };
        var saveBtn = new Button { Content = "حفظ وتطبيق", Padding = new Thickness(14, 6, 14, 6), Background = ColorBrush("#e60022"), Foreground = Brushes.White };
        buttons.Children.Add(testBtn); buttons.Children.Add(saveBtn);
        body.Children.Add(buttons);
        var dialog = new Window
        {
            Owner = this,
            Title = "إعداد الاتصال بالخادم",
            Content = body,
            Width = 460,
            SizeToContent = SizeToContent.Height,
            FontFamily = arabic,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        testBtn.Click += async (_, _) =>
        {
            if (!Uri.TryCreate(urlBox.Text.Trim(), UriKind.Absolute, out var u)) { statusText.Text = "أدخل عنوانًا صحيحًا."; return; }
            try
            {
                using var probe = new CatalogApi(u);
                var ok = await probe.ReadyAsync();
                statusText.Foreground = ColorBrush(ok ? "#137333" : "#ab142a");
                statusText.Text = ok ? "نجح الاتصال وفحص جاهزية القاعدة (200)." : "تعذر الوصول إلى نقطة الجاهزية /readyz.";
            }
            catch (Exception ex) { statusText.Foreground = ColorBrush("#ab142a"); statusText.Text = ex.Message; }
        };
        saveBtn.Click += (_, _) =>
        {
            if (liveGuard?.Current != null) { statusText.Text = "سجل الخروج قبل تغيير عنوان الخادم."; return; }
            if (!Uri.TryCreate(urlBox.Text.Trim(), UriKind.Absolute, out var u)) { statusText.Text = "أدخل عنوان HTTPS صالحًا أو خادمًا محليًا."; return; }
            try
            {
                using var validation = new CatalogApi(u);
                var addressFile = ApiAddressPreference(role);
                Directory.CreateDirectory(Path.GetDirectoryName(addressFile)!);
                File.WriteAllText(addressFile + ".tmp", u.AbsoluteUri);
                File.Move(addressFile + ".tmp", addressFile, overwrite: true);
                ConfigureLiveApi(u);
                dialog.Close();
            }
            catch (Exception ex) { statusText.Text = ex.Message; }
        };
        ShowReferenceDialog(dialog);
    }

    async void PerformLiveLogin()
    {
        if (liveGuard == null) return;
        var loginBox = canvas.Children.OfType<TextBox>().FirstOrDefault(t =>
            System.Windows.Automation.AutomationProperties.GetName(t) is "حساب الموظف" or "رقم الهاتف");
        var pwBox = canvas.Children.OfType<PasswordBox>().FirstOrDefault();
        var loginName = loginBox?.Text.Trim() ?? "";
        var password = pwBox?.Password ?? "";
        pwBox?.Clear();
        if (string.IsNullOrWhiteSpace(loginName) || string.IsNullOrEmpty(password))
        {
            ShowLiveMessage("دخول مقطوب", "أدخل اسم الدخول وكلمة المرور.");
            return;
        }
        var ok = await liveGuard.LoginAsync(loginName, password);
        if (!ok)
        {
            ShowLiveMessage("تعذر تسجيل الدخول", liveGuard.Error ?? "تحقق من بيانات الحساب وعنوان الخادم.");
            return;
        }
#if ADMIN
        await RefreshAdminLiveAsync();
        UpdateLivePrivacyCover();
        Navigate("A02", false);
#else
        await RefreshMerchantLiveAsync();
        UpdateLivePrivacyCover();
        Navigate("M16", false);
#endif
    }

    void ApplyLiveTableOverride(JsonElement screen)
    {
        if (!liveMode || activeTables.Count == 0) return;
        var id = Text(screen, "id");
#if ADMIN
        if (id == "A11")
        {
            var t = activeTables[0];
            t.All.Clear();
            foreach (var m in liveMerchants)
            {
                var acc = liveAccounts.FirstOrDefault(a => a.MerchantId == m.Id);
                t.All.Add(new ReferenceRow
                {
                    Cells = [acc?.DisplayName ?? m.Label, m.Label, "—", acc?.LoginName ?? "—",
                        acc == null ? "—" : acc.Active ? "نشط" : "معطّل", "عرض"],
                    Actions = [new ReferenceRowAction(9001, "فتح", new ReferenceRow(), null) { VisibleLabel = "فتح" }]
                });
            }
            ApplyDesktopFilters();
        }
        else if (id == "A08")
        {
            var t = activeTables[0];
            t.All.Clear();
            foreach (var d in liveAdminDrafts)
            {
                var stateLbl = d.State switch
                {
                    "pending_review" => "بانتظار المراجعة",
                    "approved" => "معتمدة",
                    "changes_requested" => "مطلوب تعديل",
                    "rejected" => "مرفوضة",
                    "withdrawn" => "مسحوبة",
                    _ => "مسودة"
                };
                if (d.Published) stateLbl += " · مفعّل للديمو";
                t.All.Add(new ReferenceRow
                {
                    Cells = [d.Title, d.MerchantName ?? d.MerchantId ?? "—", d.Content["supplyAmount"]?.ToString() ?? "—", stateLbl,
                        $"الفرع {d.BranchId} · v{d.Version}", d.Published ? "منشور" : "غير منشور"]
                });
            }
            ApplyDesktopFilters();
        }
        else if (id == "A03")
        {
            var t = activeTables[0];
            t.All.Clear();
            foreach (var o in liveAdminOrders)
            {
                var st = o["delivered"]?.GetValue<bool>() == true ? "مسلّم"
                    : o["pickedUp"]?.GetValue<bool>() == true ? "مع المندوب" : "بانتظار الاستلام";
                t.All.Add(new ReferenceRow
                {
                    Cells = [
                        o["orderId"]?.ToString() ?? "—",
                        o["skuName"]?.ToString() ?? "—",
                        o["merchantName"]?.ToString() ?? "—",
                        o["price"]?.ToString() ?? "—",
                        o["courierLogin"]?.ToString() ?? "غير مسند",
                        $"{st}{(o["pickupCode"] != null ? $" · {o["pickupCode"]}" : "")}"
                    ]
                });
            }
            ApplyDesktopFilters();
        }
        else if (id == "A46")
        {
            var t = activeTables[0];
            t.All.Clear();
            foreach (var acc in liveAccounts)
            {
                t.All.Add(new ReferenceRow
                {
                    Cells = [acc.DisplayName == "" ? acc.LoginName : acc.DisplayName, acc.Role, acc.LoginName, acc.MerchantId ?? "—", acc.Active ? "نشط" : "معطل"]
                });
            }
            ApplyDesktopFilters();
        }
        else if (id is "A06" or "A07")
        {
            var t = activeTables[0];
            t.All.Clear();
            foreach (var off in liveOffers)
            {
                var skuName = liveSkus.FirstOrDefault(s => s.SkuId == off.SkuId)?.Name ?? off.SkuId;
                t.All.Add(new ReferenceRow
                {
                    Cells = Enumerable.Range(0, t.Columns.Length).Select(ci => ci switch
                    {
                        0 => skuName,
                        1 => off.MerchantName,
                        2 => off.SupplyAmount,
                        3 => off.OnHand.ToString(),
                        4 => off.Eligible ? "مؤهل" : "موقوف",
                        _ => off.OfferId[..Math.Min(8, off.OfferId.Length)]
                    }).ToList()
                });
            }
            ApplyDesktopFilters();
        }
        else if (id == "A48")
        {
            var t = activeTables[0];
            t.All.Clear();
            foreach (var msg in liveAdminMessages)
            {
                t.All.Add(new ReferenceRow
                {
                    Cells = Enumerable.Range(0, t.Columns.Length).Select(ci => ci switch
                    {
                        0 => msg["sender"]?.ToString() ?? "—",
                        1 => msg["body"]?.ToString() ?? "—",
                        2 => msg["createdAt"]?.ToString() ?? "—",
                        _ => "مقروء"
                    }).ToList()
                });
            }
            ApplyDesktopFilters();
        }
#else
        if (id == "M20")
        {
            var t = activeTables[0];
            t.All.Clear();
            foreach (var d in liveMerchantDrafts.Where(d=>d.BranchId==liveSelectedBranch?.Id))
            {
                var supply = d.Content["supplyAmount"]?.ToString() ?? "—";
                var qty = d.Content["initialQuantity"]?.ToString() ?? "—";
                var stateLbl = d.State switch
                {
                    "approved" => "معتمدة",
                    "pending_review" => "قيد المراجعة",
                    "changes_requested" => "مطلوب تعديل",
                    "rejected" => "مرفوضة",
                    "withdrawn" => "مسحوبة",
                    _ => "مسودة"
                };
                t.All.Add(new ReferenceRow
                {
                    Cells = [d.Title, d.Id[..8], qty, supply, stateLbl, $"v{d.Version} / r{d.Revision}"]
                });
            }
            ApplyDesktopFilters();
        }
        else if (id == "M31")
        {
            var t = activeTables[0];
            t.All.Clear();
            foreach (var o in BranchRows(liveMerchantOrders))
            {
                var st = o["delivered"]?.GetValue<bool>() == true ? "مسلّم"
                    : o["pickedUp"]?.GetValue<bool>() == true ? "مع المندوب" : "بانتظار الاستلام";
                t.All.Add(new ReferenceRow
                {
                    Cells = [
                        o["orderId"]?.ToString() ?? "—",
                        o["skuName"]?.ToString() ?? "—",
                        o["price"]?.ToString() ?? "—",
                        o["payable"]?.ToString() ?? "—",
                        o["paymentMethod"]?.ToString() switch {"prepaid"=>"مسبق","cod"=>"عند الاستلام",_=>"—"},
                        st
                    ]
                });
            }
            ApplyDesktopFilters();
        }
        else if (id == "M17")
        {
            var t = activeTables[0];
            t.All.Clear();
            foreach (var p in BranchRows(liveMerchantPos))
            {
                t.All.Add(new ReferenceRow
                {
                    Cells = [p["title"]?.ToString() ?? "—", p["quantity"]?.ToString() ?? "—", p["unitAmount"]?.ToString() ?? "—", Money(SaleAmount(p)), RegisterTime(p)]
                });
            }
            ApplyDesktopFilters();
        }
        else if (id is "M26" or "M18")
        {
            var t = activeTables[0];
            t.All.Clear();
            foreach(var b in BranchRows(liveMerchantBatches))
                t.All.Add(new ReferenceRow {Cells=[Cell(b,"supplierName"),Cell(b,"invoiceRef"),Cell(b,"quantity"),
                    Cell(b,"unitCost"),Money(BatchTotal(b)),RegisterTime(b)]});
            ApplyDesktopFilters();
        }
        else if (id == "M24")
        {
            var t = activeTables[0];
            t.All.Clear();
            foreach(var o in BranchRows(liveMerchantOrders))
                t.All.Add(new ReferenceRow {Cells=[Cell(o,"orderId"),Cell(o,"skuName"),"حصة طلب",Cell(o,"payable"),
                    o["delivered"]?.GetValue<bool>()==true?"تم التسليم":"قيد التنفيذ",RegisterTime(o)]});
            foreach(var p in BranchRows(liveMerchantPos))
                t.All.Add(new ReferenceRow {Cells=[Cell(p,"id"),Cell(p,"title"),"بيع حضوري",Money(SaleAmount(p)),"مسجل",RegisterTime(p)],
                    CellOverrides={[0]=Guid.TryParse(Cell(p,"id"),out _)?Cell(p,"id")[..8]+"…":Cell(p,"id")}});
            ApplyDesktopFilters();
        }
#endif
    }

    bool HandleLiveAction(JsonElement node)
    {
        if (!liveMode) return false;
        var label = Text(node, "label");
#if !ADMIN
        if (label == "مركز الإشعارات" && liveGuard?.IsActive == true)
        {
            Navigate(MerchantNoticesScreen);
            return true;
        }
#endif
        if (label == "الحساب")
        {
            var loggedIn = liveGuard?.Current != null;
            if (!loggedIn) { _ = ShowLiveServerDialogAsync(); return true; }
#if !ADMIN
            if (liveGuard?.Capture() is { } stamp) ShowMerchantAccount(stamp);
            return true;
#else
            var confirm = ShowReferencePrompt(this, "الحساب",
                $"الحساب الحالي: {liveGuard!.Current!.LoginName} ({liveGuard.Current.Role})\n\nهل تريد تسجيل الخروج؟",
                "تسجيل الخروج");
            if (confirm) _ = LiveLogoutAsync();
            return true;
#endif
        }
        if (current is "A01" or "M01")
        {
            if (label == "دخول") { PerformLiveLogin(); return true; }
            if (label is "تحقق من الاتصال" or "استعادة الوصول" or "مشكلة في الوصول" or "خيارات")
            {
                _ = ShowLiveServerDialogAsync();
                return true;
            }
            ShowLiveMessage("تسجيل الدخول", "سجّل الدخول أولًا للمتابعة.");
            return true;
        }
        var target = Text(node, "target");
        if (target != "" && !CanLiveNavigate(target))
        {
            ShowLiveMessage("تسجيل الدخول مطلوب", "سجّل الدخول بحسابك المخول.");
            return true;
        }
#if ADMIN
        return HandleLiveAdminAction(node, label);
#else
        return HandleLiveMerchantAction(node, label);
#endif
    }

    internal string LiveScreenId => current;
    internal int LiveTableRows =>
#if ADMIN
        liveMode ? deskCount :
#endif
        activeTables.Count > 0 ? activeTables[0].All.Count : 0;
    internal double LiveScrollOffset => liveScrollViewer.VerticalOffset;
    internal void SetLiveScrollOffset(double offset) => liveScrollViewer.ScrollToVerticalOffset(offset);
    internal string? LiveToken => liveGuard?.Current?.Token;
    internal void LiveNavigate(string screenId) => Navigate(screenId, false);
    internal Task LiveRefreshForTestAsync() => RefreshLocalWorkspaceAsync();

    async Task RefreshLocalWorkspaceAsync()
    {
#if ADMIN
        await RefreshAdminLiveAsync();
#else
        await RefreshMerchantLiveAsync();
#endif
    }
    internal async Task LiveOpenDraftForTestAsync(string draftId)
    {
        if (liveGuard == null || liveApi == null) return;
        var stamp = liveGuard.Capture();
        if (stamp == null) return;
#if ADMIN
        var fresh = await liveApi.GetDraftAsync(stamp.Session.Token, "admin", draftId);
        liveSelectedAdminDraft = fresh;
        liveAdminImages.Clear();
        foreach (var assetId in fresh.MediaIds)
            liveAdminImages.Add(Maqtoop.Desktop.UI.ImageUtil.FromBytes(await liveApi.GetImageAsync(stamp.Session.Token, "admin", assetId)));
        await RefreshAdminLiveAsync();
        liveSelectedAdminDraft = fresh;
        Navigate("A09", true);
#else
        await OpenMerchantDraftLiveAsync(draftId);
#endif
    }
#if ADMIN
    internal Draft? LiveSelectedAdminDraftForTest => liveSelectedAdminDraft;
    internal int LiveAdminImageCount => liveAdminImages.Count;
#else
    internal Draft? LiveEditingMerchantDraftForTest => liveEditingDraft;
    internal int LiveMerchantBranchCount => liveBranches.Count;
    internal int LiveMerchantImageCount => liveDraftImages.Count + (merchantImage != null ? 1 : 0);
#endif
    internal Task<bool> LiveLoginForTestAsync(string login, string password) => SignInAndOpenWorkspaceAsync(login, password);

    async Task<string?> SignInFromFormAsync(string name, string password)
    {
        openingWorkspace = true;
        try
        {
            if (await SignInAndOpenWorkspaceAsync(name, password)) return null;
            return liveGuard?.Error ?? "تعذر تسجيل الدخول. تحقق من الحساب والاتصال بالخادم.";
        }
        finally
        {
            openingWorkspace = false;
            UpdateLivePrivacyCover();
        }
    }

    async Task<bool> SignInAndOpenWorkspaceAsync(string login, string password)
    {
        if (liveGuard == null) return false;
        var ok = await liveGuard.LoginAsync(login, password);
        if (!ok) return false;
#if ADMIN
        await RefreshAdminLiveAsync();
        UpdateLivePrivacyCover();
        Navigate("A02", false);
#else
        await RefreshMerchantLiveAsync();
        UpdateLivePrivacyCover();
        Navigate("M16", false);
#endif
        return true;
    }
}

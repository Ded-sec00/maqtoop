using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfClipboard = System.Windows.Clipboard;
using WpfMessageBox = System.Windows.MessageBox;
using WpfMessageBoxOptions = System.Windows.MessageBoxOptions;

namespace Maqtoop.LocalHost;

public partial class MainWindow : Window
{
    readonly LocalHostCoordinator coordinator;
    readonly Action onRequestExit;
    readonly DispatcherTimer pollTimer;
    TrayController? tray;
    HostSnapshot? currentSnapshot;
    Task? startupTask;
    bool allowClose;
    bool busy;

    static readonly WpfBrush ReadyBrush = FreezeBrush("#08794C");
    static readonly WpfBrush ReadySoftBrush = FreezeBrush("#EBF8F2");
    static readonly WpfBrush WarningBrush = FreezeBrush("#A4520B");
    static readonly WpfBrush WarningSoftBrush = FreezeBrush("#FFF6EC");
    static readonly WpfBrush ErrorBrush = FreezeBrush("#AB142A");
    static readonly WpfBrush ErrorSoftBrush = FreezeBrush("#FFF0F2");
    static readonly WpfBrush BrandBrush = FreezeBrush("#E60022");
    static readonly WpfBrush InkBrush = FreezeBrush("#171A20");
    static readonly WpfBrush MutedBrush = FreezeBrush("#626774");
    static readonly WpfBrush NeutralSoftBrush = FreezeBrush("#F1F2F5");

    internal MainWindow(LocalHostCoordinator coordinator, Action onRequestExit)
    {
        this.coordinator = coordinator;
        this.onRequestExit = onRequestExit;

        InitializeComponent();
        FontFamily = App.ReferenceFont;
        ApplyResponsiveBounds();
        BindIcons();
        WireEvents();

        pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        pollTimer.Tick += async (_, _) =>
        {
            if (!busy) await RefreshNowAsync();
        };

        Loaded += async (_, _) =>
        {
            await EnsureStartedOnceAsync();
            pollTimer.Start();
        };
    }

    internal void AttachTray(TrayController controller) => tray = controller;
    internal void AllowClose() => allowClose = true;

    internal void RestoreFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (!busy) _ = RefreshNowAsync();
    }

    internal async Task InitializeHeadlessAsync()
    {
        await EnsureStartedOnceAsync();
        pollTimer.Start();
    }

    Task EnsureStartedOnceAsync() => startupTask ??= InitializeAndStartIfStoppedAsync();

    internal async Task HandleExternalCommandAsync(string command)
    {
        if (command is "open-admin" or "open-merchant")
        {
            await EnsureStartedOnceAsync();
            var role = command == "open-admin" ? "admin" : "merchant";
            await LaunchRoleAsync(role);
            return;
        }
        RestoreFromTray();
    }

    void ApplyResponsiveBounds()
    {
        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(760, Math.Max(460, workArea.Width - 40));
        Height = Math.Min(540, Math.Max(420, workArea.Height - 40));
        MaxWidth = workArea.Width;
        MaxHeight = workArea.Height;
    }

    void BindIcons()
    {
        MinimizeIcon.Source = RecolorIcon("Ref.i-minus", MutedBrush);
        SettingsIcon.Source = RecolorIcon("Ref.i-settings", MutedBrush);
        ServerIcon.Source = RecolorIcon("Ref.i-signal", MutedBrush);
        ServiceRowIcon.Source = RecolorIcon("Ref.i-signal", MutedBrush);
        DbRowIcon.Source = RecolorIcon("Ref.i-db", MutedBrush);
        ClockRowIcon.Source = RecolorIcon("Ref.i-clock", MutedBrush);
        AdminIcon.Source = RecolorIcon("Ref.i-shield", BrandBrush);
        MerchantIcon.Source = RecolorIcon("Ref.i-store", InkBrush);
        MoreIcon.Source = RecolorIcon("Ref.i-dots", MutedBrush);
        CopyIcon.Source = RecolorIcon("Ref.i-copy", InkBrush);
    }

    void WireEvents()
    {
        MinimizeToTrayButton.Click += (_, _) => HideToTray();
        SettingsButton.Click += (_, _) =>
        {
            var dlg = new SettingsWindow { Owner = this };
            dlg.ShowDialog();
        };

        OpenAdminButton.Click += async (_, _) => await LaunchRoleAsync("admin");
        OpenMerchantButton.Click += async (_, _) => await LaunchRoleAsync("merchant");

        PrimaryActionButton.Click += async (_, _) => await HandlePrimaryActionAsync();
        RefreshButton.Click += async (_, _) => await RefreshNowAsync();

        MoreActionsButton.Click += (_, _) =>
        {
            if (MoreActionsButton.ContextMenu != null)
            {
                MoreActionsButton.ContextMenu.PlacementTarget = MoreActionsButton;
                MoreActionsButton.ContextMenu.IsOpen = true;
            }
        };
        RestartMenuItem.Click += async (_, _) => await RestartWithConfirmAsync();
        SafeStopMenuItem.Click += async (_, _) => await SafeStopWithConfirmAsync();

        CopyDiagnosticButton.Click += (_, _) => CopyDiagnostics();

        Closing += (_, e) =>
        {
            if (allowClose) return;
            e.Cancel = true;
            HideToTray();
        };

        Closed += (_, _) => pollTimer.Stop();
    }

    void HideToTray()
    {
        Hide();
        tray?.ShowMinimizedHintOnce();
    }

    async Task InitializeAndStartIfStoppedAsync()
    {
        var snapshot = await RefreshNowAsync();
        if (snapshot.State == HostState.Stopped && !snapshot.DiskLowWarning)
        {
            await StartServerAsync();
        }
    }

    internal async Task<HostSnapshot> RefreshNowAsync()
    {
        if (busy && currentSnapshot != null) return currentSnapshot;
        var snapshot = await coordinator.ProbeAsync();
        if (!busy) ApplySnapshot(snapshot);
        return snapshot;
    }

    async Task HandlePrimaryActionAsync()
    {
        if (busy) return;
        await StartServerAsync();
    }

    async Task StartServerAsync()
    {
        if (busy) return;
        SetBusy(true);
        HideFeedback();
        try
        {
            var snapshot = await coordinator.StartAndWaitAsync(progress =>
                Dispatcher.Invoke(() => ApplySnapshot(progress)));
            currentSnapshot = snapshot;
        }
        catch
        {
            ShowFeedback("تعذر تشغيل الخادم المحلي. يمكنك المحاولة مرة أخرى.");
        }
        finally
        {
            SetBusy(false);
        }
    }

    internal async Task LaunchRoleAsync(string role)
    {
        HideFeedback();
        var snapshot = currentSnapshot ?? await RefreshNowAsync();

        if (role == "merchant" && !snapshot.CanOpenMerchant)
        {
            RestoreFromTray();
            ShowFeedback(snapshot.MerchantBlockedReason ?? "شغّل الخادم أولًا لفتح التاجر.");
            return;
        }
        if (role == "admin" && !snapshot.CanOpenAdmin)
        {
            RestoreFromTray();
            ShowFeedback("شغّل الخادم المحلي أولًا قبل فتح الإدارة.");
            return;
        }

        if (!coordinator.LaunchRole(role, out var error))
        {
            RestoreFromTray();
            ShowFeedback(error ?? "تعذر فتح التطبيق.");
            return;
        }

        await Task.Delay(700);
        await RefreshNowAsync();
    }

    internal async Task SafeStopFromTrayAsync()
    {
        if (!IsVisible) RestoreFromTray();
        await SafeStopWithConfirmAsync();
    }

    async Task SafeStopWithConfirmAsync()
    {
        if (busy) return;
        var snapshot = await RefreshNowAsync();
        if (!snapshot.CanStop) return;

        if (snapshot.AdminWindowOpen || snapshot.MerchantWindowOpen)
        {
            var confirm = WpfMessageBox.Show(
                this,
                "أحد تطبيقَي مقطوب مفتوح حاليًا. أكمل العمليات الجارية وأغلق النوافذ ثم تابع الإيقاف الآمن. هل تريد المتابعة؟",
                "تأكيد الإيقاف الآمن",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No,
                WpfMessageBoxOptions.RtlReading | WpfMessageBoxOptions.RightAlign);
            if (confirm != MessageBoxResult.Yes) return;
        }

        SetBusy(true);
        HideFeedback();
        try
        {
            var result = await coordinator.StopAsync();
            currentSnapshot = result;
        }
        finally
        {
            SetBusy(false);
        }
    }

    async Task RestartWithConfirmAsync()
    {
        if (busy) return;
        var snapshot = await RefreshNowAsync();
        if (snapshot.AdminWindowOpen || snapshot.MerchantWindowOpen)
        {
            var confirm = WpfMessageBox.Show(
                this,
                "أحد تطبيقَي مقطوب مفتوح حاليًا. قد تنقطع العملية الجارية عند إعادة التشغيل. هل تريد المتابعة؟",
                "تأكيد إعادة التشغيل",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No,
                WpfMessageBoxOptions.RtlReading | WpfMessageBoxOptions.RightAlign);
            if (confirm != MessageBoxResult.Yes) return;
        }

        SetBusy(true);
        HideFeedback();
        try
        {
            var result = await coordinator.RestartAsync(progress =>
                Dispatcher.Invoke(() => ApplySnapshot(progress)));
            currentSnapshot = result;
        }
        finally
        {
            SetBusy(false);
        }
    }

    void CopyDiagnostics()
    {
        if (currentSnapshot == null) return;
        try
        {
            WpfClipboard.SetText(coordinator.BuildDiagnosticReport(currentSnapshot));
            CopyButtonLabel.Text = "تم النسخ";
            var reset = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            reset.Tick += (_, _) =>
            {
                reset.Stop();
                CopyButtonLabel.Text = "نسخ تقرير تشخيصي";
            };
            reset.Start();
        }
        catch
        {
            ShowFeedback("تعذر نسخ التقرير التشخيصي إلى الحافظة.");
        }
    }

    void ApplySnapshot(HostSnapshot s)
    {
        currentSnapshot = s;
        StatusHeadlineText.Text = s.StatusHeadline;
        StatusDetailText.Text = s.StatusDetail;
        tray?.UpdateTooltip(s.StatusHeadline);

        var (accent, soft) = s.State switch
        {
            HostState.Ready => (ReadyBrush, ReadySoftBrush),
            HostState.NeedsAdmin or HostState.DiskSpaceLow or HostState.Starting or HostState.Stopping => (WarningBrush, WarningSoftBrush),
            HostState.Error or HostState.PortOccupied or HostState.MigrationFailed or HostState.MissingRuntime => (ErrorBrush, ErrorSoftBrush),
            _ => (MutedBrush, NeutralSoftBrush)
        };

        StatusDot.Fill = accent;
        ServerIconBadge.Background = soft;
        ServerIcon.Source = RecolorIcon(
            s.State == HostState.Ready ? "Ref.i-check"
            : s.State is HostState.Error or HostState.PortOccupied or HostState.MigrationFailed or HostState.MissingRuntime ? "Ref.i-alert"
            : "Ref.i-signal",
            accent);

        ServiceRowValue.Text = ProbeLabel(s.ApiStatus);
        ServiceRowValue.Foreground = ProbeBrush(s.ApiStatus);
        DbRowValue.Text = ProbeLabel(s.DatabaseStatus);
        DbRowValue.Foreground = ProbeBrush(s.DatabaseStatus);
        LastCheckValue.Text = s.LastCheckedAt.HasValue ? s.LastCheckedAt.Value.ToString("HH:mm:ss") : "غير معروف";

        OpenAdminButton.IsEnabled = s.CanOpenAdmin && !busy;
        OpenMerchantButton.IsEnabled = s.CanOpenMerchant && !busy;

        AdminWindowStateText.Text = s.AdminWindowOpen ? "النافذة مفتوحة" : "النافذة غير مفتوحة";
        AdminWindowStateText.Foreground = s.AdminWindowOpen ? ReadyBrush : MutedBrush;

        if (!s.CanOpenMerchant && !string.IsNullOrEmpty(s.MerchantBlockedReason))
        {
            MerchantWindowStateText.Text = s.MerchantBlockedReason;
            MerchantWindowStateText.Foreground = WarningBrush;
        }
        else
        {
            MerchantWindowStateText.Text = s.MerchantWindowOpen ? "النافذة مفتوحة" : "النافذة غير مفتوحة";
            MerchantWindowStateText.Foreground = s.MerchantWindowOpen ? ReadyBrush : MutedBrush;
        }

        // Contextual primary action button
        if (s.CanStart)
        {
            PrimaryActionButton.Visibility = Visibility.Visible;
            PrimaryActionButton.Content = "تشغيل الخادم";
            AutomationProperties.SetName(PrimaryActionButton, "تشغيل الخادم");
            PrimaryActionButton.IsEnabled = !busy;
        }
        else if (s.CanRetry)
        {
            PrimaryActionButton.Visibility = Visibility.Visible;
            PrimaryActionButton.Content = "إعادة المحاولة";
            AutomationProperties.SetName(PrimaryActionButton, "إعادة المحاولة");
            PrimaryActionButton.IsEnabled = !busy;
        }
        else
        {
            PrimaryActionButton.Visibility = Visibility.Collapsed;
        }

        RestartMenuItem.IsEnabled = !busy && s.State is not HostState.MissingRuntime;
        SafeStopMenuItem.IsEnabled = !busy && s.CanStop;
        MoreActionsButton.IsEnabled = !busy;
        RefreshButton.IsEnabled = !busy;
        BusyBar.Visibility = (busy || s.State is HostState.Starting or HostState.Stopping)
            ? Visibility.Visible
            : Visibility.Collapsed;

        // Details
        DetailVersion.Text = s.Version;
        DetailScope.Text = s.ScopeLabel;
        DetailApiPort.Text = s.ApiPort.ToString();
        DetailControlPort.Text = s.ControlPort.ToString();
        DetailProbe.Text = ProbeLabel(s.ApiStatus);
        DetailError.Text = s.LastErrorRedacted ?? "لا يوجد";
    }

    void SetBusy(bool value)
    {
        busy = value;
        BusyBar.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        RefreshButton.IsEnabled = !value;
        PrimaryActionButton.IsEnabled = !value;
        MoreActionsButton.IsEnabled = !value;
        if (!value && currentSnapshot != null)
        {
            ApplySnapshot(currentSnapshot);
        }
    }

    void ShowFeedback(string message)
    {
        FeedbackText.Text = message;
        FeedbackBanner.Visibility = Visibility.Visible;
    }

    void HideFeedback() => FeedbackBanner.Visibility = Visibility.Collapsed;

    static string ProbeLabel(ProbeStatus status) => status switch
    {
        ProbeStatus.Healthy => "سليمة",
        ProbeStatus.Unavailable => "غير متاحة",
        ProbeStatus.Conflict => "تعارض منفذ",
        _ => "غير معروف"
    };

    static WpfBrush ProbeBrush(ProbeStatus status) => status switch
    {
        ProbeStatus.Healthy => ReadyBrush,
        ProbeStatus.Conflict => ErrorBrush,
        _ => MutedBrush
    };

    DrawingImage? RecolorIcon(string resourceKey, WpfBrush brush)
    {
        if (TryFindResource(resourceKey) is not DrawingImage original) return null;
        var drawing = original.Drawing.CloneCurrentValue();
        RecolorDrawing(drawing, brush);
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }

    static void RecolorDrawing(Drawing drawing, WpfBrush brush)
    {
        if (drawing is DrawingGroup group)
        {
            foreach (var child in group.Children) RecolorDrawing(child, brush);
            return;
        }
        if (drawing is GeometryDrawing geo && geo.Pen != null)
        {
            geo.Pen.Brush = brush;
        }
    }

    static WpfBrush FreezeBrush(string hex)
    {
        var color = (WpfColor)System.Windows.Media.ColorConverter.ConvertFromString(hex)!;
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

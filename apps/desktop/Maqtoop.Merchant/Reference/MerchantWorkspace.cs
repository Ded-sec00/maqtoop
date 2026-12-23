using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Maqtoop.Desktop.Core;
using Microsoft.Win32;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    const int MaxIntegrationDocument = 512 * 1024;

    void MountMerchantWorkspace(StackPanel content)
    {
        var viewport = new ScrollViewer
        {
            Content = content, Width = 900, Height = current == "M33" ? 528 : 510,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Canvas.SetLeft(viewport, 18);
        Canvas.SetTop(viewport, 74);
        canvas.Children.Add(viewport);
    }

    Border MerchantWorkspaceCard(UIElement contents) => new()
    {
        Background = Brushes.White, BorderBrush = ColorBrush("#E2E6EC"),
        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
        Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 10, 0, 0), Child = contents
    };

    ComboBox MerchantWorkspaceBranches(string name)
    {
        var selector = new ComboBox
        {
            ItemsSource = liveBranches.ToArray(), DisplayMemberPath = nameof(OptionItem.Label),
            FlowDirection = FlowDirection.RightToLeft, Height = 30, Margin = new Thickness(0, 4, 0, 6)
        };
        selector.SelectedItem = liveBranches.FirstOrDefault(b => b.Id == liveSelectedBranch?.Id) ?? liveBranches.FirstOrDefault();
        AutomationProperties.SetName(selector, name);
        return selector;
    }

    bool MerchantWorkspaceCurrent(SessionStamp stamp, string page, ComboBox branches, OptionItem branch) =>
        liveGuard?.IsCurrent(stamp) == true && current == page && branches.IsLoaded &&
        branches.SelectedItem is OptionItem selected && selected.Id == branch.Id;

    static string[] WorkspacePath(OptionItem branch, string resource) =>
        ["v1", "merchant", "workspace", branch.Id, resource];

    Button SettingsAction(string label, string? icon = null, bool primary = false)
    {
        var button = ProductAction(label, primary);
        button.MinHeight = 28;
        button.FontSize = 11;
        button.Padding = new Thickness(11, 3, 11, 3);
        button.Margin = new Thickness(0, 0, 8, 0);
        AutomationProperties.SetName(button, label);
        if (icon != null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(DashboardIcon(icon, primary ? "#FFFFFF" : "#394558", 13));
            var text = DashboardText(label, 11, true, primary ? "#FFFFFF" : "#151923");
            text.Margin = new Thickness(6, 0, 0, 0);
            row.Children.Add(text);
            button.Content = row;
        }
        return button;
    }

    StackPanel SettingsHeading(string title, string subtitle, string icon, bool accent = false)
    {
        var heading = new StackPanel { Orientation = Orientation.Horizontal };
        heading.Children.Add(new Border
        {
            Width = 36, Height = 36, CornerRadius = new CornerRadius(8),
            Background = ColorBrush(accent ? "#FDEBEF" : "#F2F4F8"), Margin = new Thickness(0, 0, 10, 0),
            Child = DashboardIcon(icon, accent ? "#D00025" : "#58677D", 18)
        });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(DashboardText(title, 15, true));
        text.Children.Add(DashboardText(subtitle, 10, false, "#58677D"));
        heading.Children.Add(text);
        return heading;
    }

    (Border settings, Border archive) AddMerchantWorkspaceSections(StackPanel page)
    {
        var settings = new StackPanel();
        settings.Children.Add(SettingsHeading("تكامل نظام التاجر", "تهيئة إعدادات المزامنة والربط مع نظام التاجر المحلي", "i-settings"));
        var fields = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        fields.ColumnDefinitions.Add(new ColumnDefinition());
        fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(17) });
        fields.ColumnDefinitions.Add(new ColumnDefinition());
        var right = new StackPanel();
        var left = new StackPanel();
        Grid.SetColumn(left, 2);
        fields.Children.Add(right);
        fields.Children.Add(left);
        settings.Children.Add(fields);

        right.Children.Add(DashboardText("الفرع", 11, true));
        var branches = MerchantWorkspaceBranches("فرع إعدادات التكامل");
        branches.Margin = new Thickness(0, 3, 0, 10);
        right.Children.Add(branches);
        var name = SettingsInput("اسم النظام", left, 120, "i-edit");
        var address = SettingsInput("عنوان خادم التكامل (API URL)", right, 500, "i-link", latin: true);
        AddUnavailableSetting(left, "مفتاح التكامل (API Key)", "يُتاح بعد اعتماد الموصل", "i-lock");
        AddUnavailableSetting(right, "نوع المزامنة", "بانتظار اعتماد الموصل", "i-down");
        AddUnavailableSetting(left, "حالة التكامل", "غير مفعّل", "i-down");

        var save = SettingsAction("حفظ التغييرات", "i-check", true);
        var reload = SettingsAction("إلغاء");
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(reload);
        actions.Children.Add(save);
        var status = DashboardText("", 10, false, "#58677D");
        status.TextWrapping = TextWrapping.Wrap;
        status.VerticalAlignment = VerticalAlignment.Center;
        status.Margin = new Thickness(0, 0, 12, 0);
        var footer = new DockPanel { Margin = new Thickness(0, 5, 0, 0), LastChildFill = true };
        DockPanel.SetDock(actions, Dock.Right);
        footer.Children.Add(actions);
        footer.Children.Add(status);
        settings.Children.Add(new Border
        {
            BorderBrush = ColorBrush("#E2E6EC"), BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 11, 0, 0), Child = footer
        });
        var settingsCard = MerchantWorkspaceCard(settings);
        page.Children.Add(settingsCard);

        var archive = new StackPanel();
        archive.Children.Add(SettingsHeading("أرشيف التاجر", "وثائق الربط والنماذج", "i-file"));
        archive.Children.Add(new TextBlock
        {
            Text = "احتفظ بملف مواصفات الربط أو النموذج بصيغة PDF حتى 512 كيلوبايت. الاتفاقية الرسمية تُراجع مع الإدارة.",
            FontSize = 11, Foreground = ColorBrush("#58677D"), TextWrapping = TextWrapping.Wrap
        });
        var attach = ProductAction("إرفاق ملف الربط أو النموذج", false);
        attach.HorizontalAlignment = HorizontalAlignment.Left;
        attach.Margin = new Thickness(0, 8, 0, 8);
        archive.Children.Add(attach);
        var documents = new StackPanel();
        archive.Children.Add(documents);
        var archiveCard = MerchantWorkspaceCard(archive);
        page.Children.Add(archiveCard);
        var version = 0;
        var loadSequence = 0;

        async Task LoadSettings()
        {
            var sequence = ++loadSequence;
            save.IsEnabled = attach.IsEnabled = name.IsEnabled = address.IsEnabled = false;
            documents.Children.Clear();
            name.Clear(); address.Clear();
            if (branches.SelectedItem is not OptionItem branch || liveGuard?.Capture() is not { } stamp || liveApi is not { } api)
            {
                status.Text = "لا يوجد فرع مخوّل لحفظ الإعدادات.";
                return;
            }
            status.Text = "جارٍ تحميل إعدادات الفرع…";
            try
            {
                var values = await api.GetJsonAsync(stamp.Session.Token, WorkspacePath(branch, "settings"));
                if (!MerchantWorkspaceCurrent(stamp, "M33", branches, branch) || sequence != loadSequence) return;
                version = values["version"]?.GetValue<int>() ?? 0;
                name.Text = values["systemName"]?.ToString() ?? "";
                address.Text = values["apiUrl"]?.ToString() ?? "";
                status.Text = version == 0 ? "لم تُحفظ إعدادات لهذا الفرع بعد." : "إعدادات الفرع محفوظة.";
                save.IsEnabled = name.IsEnabled = address.IsEnabled = true;
            }
            catch (ApiException ex)
            {
                if (!liveGuard.HandleDenied(ex, stamp) && MerchantWorkspaceCurrent(stamp, "M33", branches, branch) && sequence == loadSequence)
                    status.Text = "تعذّر تحميل الإعدادات. اضغط «إلغاء» لإعادة المحاولة.";
            }
            if (MerchantWorkspaceCurrent(stamp, "M33", branches, branch) && sequence == loadSequence)
                await LoadDocuments();
        }

        async Task LoadDocuments()
        {
            if (branches.SelectedItem is not OptionItem branch || liveGuard?.Capture() is not { } stamp || liveApi is not { } api) return;
            var sequence = loadSequence;
            documents.Children.Clear();
            attach.IsEnabled = false;
            try
            {
                var result = await api.GetJsonAsync(stamp.Session.Token, WorkspacePath(branch, "documents"));
                if (!MerchantWorkspaceCurrent(stamp, "M33", branches, branch) || sequence != loadSequence) return;
                var items = (result["items"] as JsonArray)?.OfType<JsonObject>().ToArray() ?? [];
                if (items.Length == 0) documents.Children.Add(DashboardText("لا توجد وثائق لهذا الفرع.", 12));
                foreach (var item in items)
                {
                    var id = item["id"]?.ToString();
                    var filename = item["name"]?.ToString() ?? "مستند.pdf";
                    if (!Guid.TryParse(id, out _)) continue;
                    var download = ProductAction("تنزيل · " + filename, false);
                    download.HorizontalAlignment = HorizontalAlignment.Left;
                    download.Margin = new Thickness(0, 3, 0, 3);
                    download.Click += async (_, _) => await DownloadWorkspaceDocumentAsync(branches, branch, id!, filename);
                    documents.Children.Add(download);
                }
                attach.IsEnabled = true;
            }
            catch (ApiException ex)
            {
                if (!liveGuard.HandleDenied(ex, stamp) && MerchantWorkspaceCurrent(stamp, "M33", branches, branch) && sequence == loadSequence)
                    documents.Children.Add(DashboardText("تعذّر تحميل الوثائق.", 12));
            }
        }

        save.Click += async (_, _) =>
        {
            if (branches.SelectedItem is not OptionItem branch || liveGuard?.Capture() is not { } stamp || liveApi is not { } api) return;
            var systemName = name.Text.Trim();
            var endpoint = address.Text.Trim();
            if (systemName.Length == 0 || !Uri.TryCreate(endpoint, UriKind.Absolute, out var url) ||
                url.Scheme != "https" || url.UserInfo.Length != 0 || url.Query.Length != 0 || url.Fragment.Length != 0)
            {
                status.Text = "أدخل اسم النظام وعنوان HTTPS صالحًا دون بيانات اعتماد أو معاملات.";
                return;
            }
            save.IsEnabled = false;
            var sequence = loadSequence;
            try
            {
                var value = await api.SendJsonAsync(stamp.Session.Token, WriteIntent.New("POST", WorkspacePath(branch, "settings"),
                    new() { ["systemName"] = systemName, ["apiUrl"] = endpoint, ["version"] = version }));
                if (!MerchantWorkspaceCurrent(stamp, "M33", branches, branch) || sequence != loadSequence) return;
                version = value["version"]!.GetValue<int>();
                status.Text = "تم حفظ إعدادات الفرع.";
            }
            catch (ApiException ex)
            {
                if (!liveGuard.HandleDenied(ex, stamp) && MerchantWorkspaceCurrent(stamp, "M33", branches, branch) && sequence == loadSequence)
                    status.Text = ex.Status == 409 ? "تغيّرت الإعدادات. اضغط «إلغاء» لتحميل النسخة الأحدث." : Maqtoop.Desktop.Core.OperatorMessage.For(ex);
            }
            finally { if (MerchantWorkspaceCurrent(stamp, "M33", branches, branch) && sequence == loadSequence) save.IsEnabled = true; }
        };
        attach.Click += async (_, _) =>
        {
            if (branches.SelectedItem is not OptionItem branch || liveGuard?.Capture() is not { } stamp || liveApi is not { } api) return;
            var picker = new OpenFileDialog { Title = "إرفاق وثيقة ربط", Filter = "وثائق PDF|*.pdf" };
            if (picker.ShowDialog(this) != true || !await liveGuard.RevalidateAsync() || !MerchantWorkspaceCurrent(stamp, "M33", branches, branch)) return;
            attach.IsEnabled = false;
            try
            {
                using var stream = new FileStream(picker.FileName, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
                if (stream.Length is < 5 or > MaxIntegrationDocument)
                { ShowLiveMessage("تعذر إرفاق الملف", "اختر ملف PDF حجمه 512 كيلوبايت أو أقل."); return; }
                var bytes = new byte[(int)stream.Length];
                await stream.ReadExactlyAsync(bytes);
                if (!bytes.AsSpan().StartsWith("%PDF-"u8))
                { ShowLiveMessage("تعذر إرفاق الملف", "صيغة الملف يجب أن تكون PDF."); return; }
                if (!MerchantWorkspaceCurrent(stamp, "M33", branches, branch)) return;
                await api.SendJsonAsync(stamp.Session.Token, WriteIntent.New("POST", WorkspacePath(branch, "documents"),
                    new() { ["name"] = Path.GetFileName(picker.FileName), ["content"] = Convert.ToBase64String(bytes) }));
                if (MerchantWorkspaceCurrent(stamp, "M33", branches, branch)) await LoadDocuments();
            }
            catch (ApiException ex)
            {
                if (!liveGuard.HandleDenied(ex, stamp) && MerchantWorkspaceCurrent(stamp, "M33", branches, branch))
                    ShowLiveMessage("تعذر إرفاق الملف", ex.Status == 409 ? "بلغ أرشيف الفرع الحد المسموح." : Maqtoop.Desktop.Core.OperatorMessage.For(ex));
            }
            catch (IOException) { if (MerchantWorkspaceCurrent(stamp, "M33", branches, branch)) ShowLiveMessage("تعذر إرفاق الملف", "تعذّرت قراءة الملف المحدد."); }
            finally { if (MerchantWorkspaceCurrent(stamp, "M33", branches, branch)) attach.IsEnabled = true; }
        };
        branches.SelectionChanged += async (_, _) => await LoadSettings();
        reload.Click += async (_, _) => await LoadSettings();
        settings.Loaded += async (_, _) => await LoadSettings();
        return (settingsCard, archiveCard);
    }

    TextBox SettingsInput(string label, StackPanel panel, int length, string icon, bool latin = false)
    {
        panel.Children.Add(DashboardText(label, 11, true));
        var input = new TextBox
        {
            MaxLength = length, FontSize = 11, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Padding = new Thickness(8, 0, 8, 0),
            FlowDirection = latin ? FlowDirection.LeftToRight : FlowDirection.RightToLeft,
            TextAlignment = latin ? TextAlignment.Left : TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(input, label);
        var symbol = DashboardIcon(icon, "#627187", 13);
        symbol.Margin = new Thickness(8, 0, 8, 0);
        symbol.VerticalAlignment = VerticalAlignment.Center;
        var overlay = new Grid();
        overlay.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        overlay.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(input, 0);
        Grid.SetColumn(symbol, 1);
        overlay.Children.Add(input);
        overlay.Children.Add(symbol);
        panel.Children.Add(SettingsField(overlay, white: true));
        return input;
    }

    void AddUnavailableSetting(StackPanel panel, string label, string value, string icon)
    {
        panel.Children.Add(DashboardText(label, 11, true));
        var row = new DockPanel();
        var symbol = DashboardIcon(icon, "#627187", 13);
        DockPanel.SetDock(symbol, Dock.Right);
        row.Children.Add(symbol);
        var text = DashboardText(value, 11, false, "#58677D");
        text.Margin = new Thickness(8, 0, 8, 0);
        row.Children.Add(text);
        var field = SettingsField(row);
        AutomationProperties.SetName(field, label);
        panel.Children.Add(field);
    }

    Border SettingsField(UIElement content, bool white = false) => new()
    {
        Height = 30, Margin = new Thickness(0, 3, 0, 10), CornerRadius = new CornerRadius(7),
        BorderBrush = ColorBrush("#DDE0E6"), BorderThickness = new Thickness(1),
        Background = ColorBrush(white ? "#FFFFFF" : "#F7F8FA"), Child = content
    };

    async Task DownloadWorkspaceDocumentAsync(ComboBox branches, OptionItem branch, string id, string filename)
    {
        if (liveGuard?.Capture() is not { } stamp || liveApi is not { } api) return;
        var save = new SaveFileDialog { FileName = Path.GetFileName(filename), Filter = "وثائق PDF|*.pdf", DefaultExt = ".pdf" };
        if (save.ShowDialog(this) != true || !await liveGuard.RevalidateAsync() || !MerchantWorkspaceCurrent(stamp, "M33", branches, branch)) return;
        try
        {
            var payload = await api.GetJsonAsync(stamp.Session.Token, [.. WorkspacePath(branch, "documents"), id]);
            if (!MerchantWorkspaceCurrent(stamp, "M33", branches, branch)) return;
            var bytes = Convert.FromBase64String(payload["content"]?.ToString() ?? "");
            if (bytes.Length > MaxIntegrationDocument || !bytes.AsSpan().StartsWith("%PDF-"u8))
            { ShowLiveMessage("تعذر تنزيل الوثيقة", "تعذر التحقق من صيغة الوثيقة."); return; }
            await File.WriteAllBytesAsync(save.FileName, bytes);
        }
        catch (ApiException ex)
        {
            if (!liveGuard.HandleDenied(ex, stamp) && MerchantWorkspaceCurrent(stamp, "M33", branches, branch))
                ShowLiveMessage("تعذر تنزيل الوثيقة", Maqtoop.Desktop.Core.OperatorMessage.For(ex));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        { if (MerchantWorkspaceCurrent(stamp, "M33", branches, branch)) ShowLiveMessage("تعذر تنزيل الوثيقة", "تعذّر حفظ الوثيقة في المسار المحدد."); }
    }

    void RenderMerchantEmployees()
    {
        RenderDashboardHeader();
        var page = new StackPanel { FlowDirection = FlowDirection.RightToLeft };
        var header = new DockPanel { Margin = new Thickness(0, 5, 0, 14) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var refresh = SettingsAction("تحديث الموظفين", "i-sync");
        var add = SettingsAction("إضافة موظف", "i-plus", true);
        actions.Children.Add(refresh);
        actions.Children.Add(add);
        DockPanel.SetDock(actions, Dock.Right);
        header.Children.Add(actions);
        var heading = new StackPanel();
        heading.Children.Add(DashboardText("الفروع وصلاحيات الموظفين", 25, true));
        heading.Children.Add(DashboardText("الحسابات المخوّلة لكل فرع", 13, false, "#58677D"));
        header.Children.Add(heading);
        page.Children.Add(header);

        var overview = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(-5, 0, -5, 8) };
        var branchValue = DashboardText("", 15, true);
        var totalValue = DashboardText("—", 15, true);
        var activeValue = DashboardText("—", 15, true);
        overview.Children.Add(EmployeeMetric("الفرع المحدد", branchValue, "i-store", "#EAF2FF", "#215BA9"));
        overview.Children.Add(EmployeeMetric("الحسابات المخوّلة", totalValue, "i-users", "#F4EAFC", "#7A37AC"));
        overview.Children.Add(EmployeeMetric("الحسابات النشطة", activeValue, "i-shield", "#DDF8EA", "#087140"));
        page.Children.Add(overview);

        var content = new StackPanel();
        content.Children.Add(DashboardText("تصفية حسب الفرع", 11, false, "#58677D"));
        var filters = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        var branches = MerchantWorkspaceBranches("فرع الموظفين");
        branches.Width = 151;
        branches.Margin = new Thickness(0, 3, 12, 10);
        filters.Children.Add(branches);

        const string searchLabel = "ابحث بالاسم أو اسم الحساب";
        var searchBox = new Grid();
        var query = new TextBox
        {
            MaxLength = 120, FontSize = 11, Background = Brushes.Transparent, TextAlignment = TextAlignment.Left,
            Padding = new Thickness(28, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(query, searchLabel);
        searchBox.Children.Add(query);
        var placeholder = DashboardText(searchLabel + "…", 11, false, "#627187");
        placeholder.Margin = new Thickness(28, 0, 8, 0);
        placeholder.IsHitTestVisible = false;
        searchBox.Children.Add(placeholder);
        var searchIcon = DashboardIcon("i-search", "#627187", 13);
        searchIcon.HorizontalAlignment = HorizontalAlignment.Left;
        searchIcon.Margin = new Thickness(8, 0, 0, 0);
        searchBox.Children.Add(searchIcon);
        var search = SettingsField(searchBox, white: true);
        search.Width = 315;
        filters.Children.Add(search);
        content.Children.Add(filters);

        var labels = new string[] { "الموظف", "اسم الحساب", "صلاحية الفرع", "الحالة" };
        content.Children.Add(EmployeeTableRow(labels.Select(label => (FrameworkElement)DashboardText(label, 11, true, "#425166")).ToArray(), header: true));
        var rows = new StackPanel();
        content.Children.Add(rows);
        const string accountPolicy = "إضافة الحسابات وتغيير صلاحيات الفروع يتمان من تطبيق الإدارة وفق الصلاحيات المعتمدة.";
        var note = new StackPanel { Orientation = Orientation.Horizontal };
        note.Children.Add(DashboardIcon("i-info", "#627187", 13));
        var noteText = DashboardText(accountPolicy, 11, false, "#425166");
        noteText.Margin = new Thickness(8, 0, 0, 0);
        note.Children.Add(noteText);
        content.Children.Add(new Border
        {
            Margin = new Thickness(0, 15, 0, 0), Padding = new Thickness(11, 10, 11, 10),
            Background = ColorBrush("#F7F8FA"), BorderBrush = ColorBrush("#E2E6EC"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Child = note
        });
        add.Click += (_, _) =>
        {
            if (liveGuard?.IsActive != true) return;
            var branchName = (branches.SelectedItem as OptionItem)?.Label;
            ShowProductNotice("إضافة موظف", branchName ?? "صلاحيات الفروع",
                "اطلب من مسؤول الإدارة إنشاء حساب الموظف ومنحه صلاحية الفرع المطلوب. بعد ذلك اضغط «تحديث الموظفين» لعرض الحساب.",
                "i-users", "info");
        };
        page.Children.Add(MerchantWorkspaceCard(content));
        MountMerchantWorkspace(page);
        JsonObject[]? employees = null;
        var loadSequence = 0;
        void RenderRows()
        {
            if (employees == null) return;
            rows.Children.Clear();
            var text = query.Text.Trim();
            var found = employees.Where(row => (row["displayName"]?.ToString() ?? "").Contains(text, StringComparison.OrdinalIgnoreCase) ||
                (row["loginName"]?.ToString() ?? "").Contains(text, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (found.Length == 0)
            {
                rows.Children.Add(DashboardText(employees.Length == 0 ? "لا توجد حسابات مخولة لهذا الفرع." : "لا توجد نتائج مطابقة للبحث.", 12));
                return;
            }
            foreach (var employee in found)
            {
                var name = employee["displayName"]?.ToString() ?? "";
                var login = employee["loginName"]?.ToString() ?? "";
                var currentAccount = employee["isCurrent"]?.GetValue<bool>() == true;
                var active = employee["active"]?.GetValue<bool>() == true;
                var access = currentAccount ? "حسابك · مخوّل" : "مخوّل";
                var state = active ? "نشط" : "معطّل";
                var identity = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                identity.Children.Add(new Border
                {
                    Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = ColorBrush("#FFF0E8"),
                    Margin = new Thickness(0, 0, 8, 0), Child = DashboardIcon("i-user", "#9B4E32", 13)
                });
                identity.Children.Add(DashboardText(string.IsNullOrEmpty(name) ? login : name, 11, true));
                var details = new Button
                {
                    Content = identity, HorizontalAlignment = HorizontalAlignment.Left, BorderThickness = new Thickness(0),
                    Padding = new Thickness(0), Background = Brushes.Transparent, ToolTip = "تفاصيل الحساب"
                };
                AutomationProperties.SetName(details, "تفاصيل الحساب · " + login);
                details.Click += (_, _) =>
                {
                    if (liveGuard?.IsActive != true || branches.SelectedItem is not OptionItem branch) return;
                    ShowProductNotice("تفاصيل الحساب", name,
                        $"اسم الحساب: {login}\nالفرع: {branch.Label}\nصلاحية الفرع: {access}\nالحالة: {state}",
                        "i-user", "info", accountPolicy);
                };
                rows.Children.Add(EmployeeTableRow([
                    details, DashboardText(login, 11),
                    EmployeePill(access, currentAccount ? "#A81E35" : "#435166", currentAccount ? "#FDEEF0" : "#F2F4F7"),
                    EmployeePill("● " + state, active ? "#087140" : "#58677D", active ? "#E2F8EB" : "#F0F2F5")
                ]));
            }
        }
        async Task LoadEmployees()
        {
            var sequence = ++loadSequence;
            employees = null;
            branchValue.Text = (branches.SelectedItem as OptionItem)?.Label ?? "لا يوجد فرع مخوّل";
            totalValue.Text = activeValue.Text = "—";
            rows.Children.Clear();
            if (branches.SelectedItem is not OptionItem branch || liveGuard?.Capture() is not { } stamp || liveApi is not { } api)
            { rows.Children.Add(DashboardText("لا يوجد فرع مخوّل.", 12)); return; }
            rows.Children.Add(DashboardText("جارٍ تحميل الموظفين…", 12));
            try
            {
                var data = await api.GetJsonAsync(stamp.Session.Token, WorkspacePath(branch, "employees"));
                if (!MerchantWorkspaceCurrent(stamp, "M29", branches, branch) || sequence != loadSequence) return;
                employees = (data["items"] as JsonArray)?.OfType<JsonObject>().ToArray() ?? [];
                totalValue.Text = $"{employees.Length} حساب";
                activeValue.Text = $"{employees.Count(employee => employee["active"]?.GetValue<bool>() == true)} نشط";
                RenderRows();
            }
            catch (ApiException ex)
            {
                if (liveGuard.HandleDenied(ex, stamp) || !MerchantWorkspaceCurrent(stamp, "M29", branches, branch) || sequence != loadSequence) return;
                rows.Children.Clear();
                rows.Children.Add(DashboardText("تعذّر تحميل الموظفين. استخدم «تحديث الموظفين».", 12));
            }
        }
        query.TextChanged += (_, _) =>
        {
            placeholder.Visibility = query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            RenderRows();
        };
        refresh.Click += async (_, _) => await LoadEmployees();
        branches.SelectionChanged += async (_, _) => await LoadEmployees();
        content.Loaded += async (_, _) => await LoadEmployees();
    }

    Border EmployeeMetric(string label, TextBlock value, string icon, string tint, string ink)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new Border
        {
            Width = 36, Height = 36, CornerRadius = new CornerRadius(8), Background = ColorBrush(tint),
            Margin = new Thickness(0, 0, 12, 0), Child = DashboardIcon(icon, ink, 18)
        });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(DashboardText(label, 11, false, "#58677D"));
        text.Children.Add(value);
        row.Children.Add(text);
        var card = DashboardSurface(row, new Thickness(16, 12, 16, 12));
        card.MinHeight = 74;
        return card;
    }

    Border EmployeePill(string label, string ink, string tint) => new()
    {
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
        Padding = new Thickness(8, 1, 8, 1), CornerRadius = new CornerRadius(10),
        Background = ColorBrush(tint), Child = DashboardText(label, 10, true, ink)
    };

    Border EmployeeTableRow(IReadOnlyList<FrameworkElement> cells, bool header = false)
    {
        var row = new Grid { MinHeight = header ? 34 : 49 };
        for (var i = 0; i < cells.Count; i++)
        {
            row.ColumnDefinitions.Add(new ColumnDefinition());
            cells[i].Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(cells[i], i);
            row.Children.Add(cells[i]);
        }
        return new Border
        {
            Background = header ? ColorBrush("#F7F8FA") : Brushes.White,
            BorderBrush = ColorBrush("#E2E6EC"), BorderThickness = new Thickness(0, 0, 0, 1), Child = row
        };
    }
}

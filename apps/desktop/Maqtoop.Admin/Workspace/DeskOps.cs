using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Maqtoop.Desktop.Core;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    sealed record OpsChoice(string Id, string Label);

    JsonObject? deskPermissionsCache;
    string? deskPermissionsAccountId;
    JsonObject? deskLastReport;
    string deskReportType = "trial_balance";
    string deskReportAccount = "";
    string deskReportCurrency = "";
    string deskReportFrom = "";
    string deskReportTo = "";
    JsonObject? deskSkuMappingsCache;
    string? deskEditingSkuMapKey;
    JsonObject? deskTicketsCache;
    string? deskTicketsStatusFilter;
    string? deskSelectedTicketId;
    JsonObject? deskWithdrawalsCache;
    string? deskWithdrawalsStatusFilter;
    string? deskSelectedWithdrawalId;
    JsonObject? deskRestoreDrillsCache;
    readonly Dictionary<string, JsonObject> deskScreenOpsCache = new();
    readonly HashSet<string> deskScreenOpsPending = new();
    bool deskOpsLoading;

    void ResetDeskOpsCaches()
    {
        deskPermissionsCache = null;
        deskSkuMappingsCache = null;
        deskTicketsCache = null;
        deskWithdrawalsCache = null;
        deskRestoreDrillsCache = null;
        deskScreenOpsCache.Clear();
        deskScreenOpsPending.Clear();
    }

    void ClearDeskOps()
    {
        ResetDeskOpsCaches();
        deskPermissionsAccountId = null;
        deskLastReport = null;
        deskReportType = "trial_balance";
        deskReportAccount = "";
        deskReportCurrency = "";
        deskReportFrom = "";
        deskReportTo = "";
        deskEditingSkuMapKey = null;
        deskTicketsStatusFilter = null;
        deskSelectedTicketId = null;
        deskWithdrawalsStatusFilter = null;
        deskSelectedWithdrawalId = null;
        deskOpsLoading = false;
    }

    static string NormalizeOpsDigits(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        return string.Concat(raw.Trim().Select(c => c switch
        {
            >= '٠' and <= '٩' => (char)('0' + c - '٠'),
            >= '۰' and <= '۹' => (char)('0' + c - '۰'),
            '٫' => '.',
            _ => c
        }));
    }

    static string FormatOpsError(Exception ex)
    {
        if (ex is ApiException apiEx)
        {
            return apiEx.Code switch
            {
                "SELF_LOCKOUT" => "لا يمكن سحب صلاحية إدارة الأدوار من آخر مسؤول فعّال.",
                "TARGET_NOT_ADMIN" => "تعديل صلاحيات الإدارة متاح لحسابات الإدارة فقط.",
                "ACCOUNT_INACTIVE" => "لا يمكن منح صلاحية لحساب معطّل.",
                "FEATURE_LOCKED" => "هذا الإجراء غير متاح حاليًا. راجع مسؤول النظام لمعرفة موعد تفعيله.",
                "DUPLICATE_DOCUMENT" => "توجد عملية مسجلة بالبيانات نفسها. راجع السجل قبل تكرارها.",
                "STALE_DOCUMENT" => "تغيّرت بيانات السجل على الخادم. حدّث العرض ثم أعد المحاولة.",
                "IDEMPOTENCY_KEY_REUSED" => "مفتاح الإرسال مستخدم لبيانات مختلفة. أعد فتح الإجراء.",
                "INVALID_INPUT" => "راجع الحقول المدخلة وتأكد من صحتها.",
                _ => apiEx.Status switch
                {
                    403 => "لا تملك صلاحية الوصول أو التنفيذ لهذه الشاشة.",
                    404 => "لم نعثر على السجل المطلوب. حدّث القائمة وأعد اختياره.",
                    400 => "راجع المدخلات والمراجع قبل الإرسال.",
                    _ => Maqtoop.Desktop.Core.OperatorMessage.For(apiEx)
                }
            };
        }
        return Maqtoop.Desktop.Core.OperatorMessage.For(ex);
    }

    void OpsBanner(Panel body, string title, string message, bool isWarning = true)
    {
        var stack = new StackPanel();
        stack.Children.Add(Caption(title, 15, isWarning ? Red : Ink, true));
        stack.Children.Add(Caption(message, 13, isWarning ? "#8A1023" : Muted));
        body.Children.Add(new Border
        {
            Background = Paint(isWarning ? "#FFF0F2" : "#F4F6FA"),
            BorderBrush = Paint(isWarning ? "#F3C7CE" : Line),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 0, 0, 14),
            Child = stack
        });
    }

    static ComboBox OpsCombo(string automationName, IEnumerable<OpsChoice> choices, string? selectedId = null)
    {
        var list = choices.ToList();
        var combo = new ComboBox
        {
            ItemsSource = list,
            DisplayMemberPath = nameof(OpsChoice.Label),
            SelectedValuePath = nameof(OpsChoice.Id),
            FontSize = 13,
            MinHeight = 36,
            Margin = new Thickness(0, 4, 0, 8),
            FlowDirection = FlowDirection.RightToLeft
        };
        AutomationProperties.SetName(combo, automationName);
        if (list.Count > 0)
        {
            var idx = selectedId != null ? list.FindIndex(c => c.Id == selectedId) : -1;
            combo.SelectedIndex = idx >= 0 ? idx : 0;
        }
        return combo;
    }

    static string? SelectedChoiceId(ComboBox combo) => (combo.SelectedItem as OpsChoice)?.Id;

    static string FriendlyOpsKey(string key) => key switch
    {
        "code" => "الرمز",
        "label" => "الاسم",
        "kind" => "النوع",
        "parent" => "الأب",
        "currency" => "العملة",
        "openingNet" => "رصيد افتتاحي",
        "periodDebit" => "مدين الفترة",
        "periodCredit" => "دائن الفترة",
        "closingNet" => "رصيد ختامي",
        "receiptId" => "رقم القيد",
        "screen" => "الشاشة",
        "postedAt" => "التاريخ",
        "debit" => "مدين",
        "credit" => "دائن",
        "net" => "الصافي",
        "balanceAfter" => "الرصيد بعد القيد",
        "reference" => "المرجع",
        "lotId" => "الدفعة",
        "sku" => "الصنف",
        "supplierRef" => "مرجع المورد",
        "supplierName" => "المورد",
        "invoice" => "الفاتورة",
        "warehouse" => "المخزن",
        "quantity" => "الكمية",
        "unitCost" => "تكلفة الوحدة",
        "totalValue" => "إجمالي القيمة",
        "account" => "الحساب",
        "postings" => "القيود",
        _ => key
    };

    async Task RefreshAdminPreferencesAsync(SessionStamp stamp)
    {
        if (liveApi == null || liveGuard == null) return;
        try
        {
            var res = await liveApi.GetJsonAsync(stamp.Session.Token, ["v1", "admin", "ops", "preferences"]);
            if (!liveGuard.IsCurrent(stamp)) return;
            ApplyPreferencesObject(res);
        }
        catch (ApiException ex) when (ex.Status is 403 or 404 or 405 or 501)
        {
            // Older/sandbox/limited-permission admins keep default 14pt/10 rows.
        }
        catch (Exception ex)
        {
            if (liveGuard.IsCurrent(stamp) && ex is ApiException { Status: 401 }) liveGuard.HandleDenied(ex, stamp);
        }
    }

    void ApplyPreferencesObject(JsonObject res)
    {
        if (res["fontSize"]?.GetValue<int>() is { } fs) deskFontSize = Math.Clamp(fs, 12, 24);
        if (res["pageSize"]?.GetValue<int>() is { } ps) deskPageSize = Math.Clamp(ps, 5, 100);
        if (res["revision"]?.GetValue<int>() is { } rev) deskPrefsRevision = rev;
        deskPrefsUpdatedAt = res["updatedAt"]?.ToString();
    }

    static bool HandleOpsAuthFailure(Exception ex, SessionGuard guard, SessionStamp stamp) =>
        ex is ApiException { Status: 401 } && guard.HandleDenied(ex, stamp);

    async Task LoadOpsSectionAsync(Func<SessionStamp, Task> work, string targetScreen)
    {
        if (liveApi == null || liveGuard?.Capture() is not { } stamp || deskOpsLoading) return;
        var page = deskBody;
        deskOpsLoading = true;
        try
        {
            await work(stamp);
            if (!deskRefreshFailed && liveGuard.IsCurrent(stamp) && page == deskBody && current == targetScreen)
                MountDesk();
        }
        catch (Exception ex)
        {
            if (!liveGuard.IsCurrent(stamp) || HandleOpsAuthFailure(ex, liveGuard, stamp)) return;
            if (!deskRefreshFailed && page == deskBody && current == targetScreen)
            {
                pendingDeskOpsError = FormatOpsError(ex);
                MountDesk();
            }
        }
        finally { deskOpsLoading = false; }
    }

    string? pendingDeskOpsError;
    string? pendingDeskOpsSuccess;

    void FlushOpsFeedback(Panel body)
    {
        if (!string.IsNullOrWhiteSpace(pendingDeskOpsError))
        {
            OpsBanner(body, "تعذر إتمام عملية الإدارة", pendingDeskOpsError, isWarning: true);
            pendingDeskOpsError = null;
        }
        if (!string.IsNullOrWhiteSpace(pendingDeskOpsSuccess))
        {
            OpsBanner(body, "تم التحديث", pendingDeskOpsSuccess, isWarning: false);
            pendingDeskOpsSuccess = null;
        }
    }

    void DeskPreferencesPanel(Panel body)
    {
        FlushOpsFeedback(body);
        var card = new StackPanel();
        card.Children.Add(Caption("تفضيلات العرض", 17, Ink, true));
        card.Children.Add(Caption(
            $"الإعداد الحالي: حجم النص {deskFontSize}pt · صفوف الجداول {deskPageSize} · النسخة {deskPrefsRevision}" +
            (string.IsNullOrWhiteSpace(deskPrefsUpdatedAt) ? "" : $" · آخر تحديث {deskPrefsUpdatedAt}"),
            13, Muted));

        var row = new Grid { Margin = new Thickness(0, 10, 0, 10) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var fontBox = DeskInput("تفضيل حجم النص (12-24)", deskFontSize.ToString(CultureInfo.InvariantCulture));
        fontBox.FlowDirection = FlowDirection.LeftToRight;
        var pageBox = DeskInput("تفضيل عدد الصفوف (5-100)", deskPageSize.ToString(CultureInfo.InvariantCulture));
        pageBox.FlowDirection = FlowDirection.LeftToRight;

        var fontWrap = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        fontWrap.Children.Add(Caption("حجم النص الفعلي (12 إلى 24)", 13, Muted, true));
        fontWrap.Children.Add(fontBox);
        var pageWrap = new StackPanel();
        pageWrap.Children.Add(Caption("عدد الصفوف في الجداول (5 إلى 100)", 13, Muted, true));
        pageWrap.Children.Add(pageBox);
        Grid.SetColumn(fontWrap, 0); Grid.SetColumn(pageWrap, 1);
        row.Children.Add(fontWrap); row.Children.Add(pageWrap);
        card.Children.Add(row);

        var status = Caption("", 13, Red);
        card.Children.Add(status);

        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        actions.Children.Add(DeskButton("حفظ وتطبيق التفضيلات", () => _ = SavePreferencesAsync(), true, "check"));
        actions.Children.Add(DeskButton("استرجاع التفضيلات المحفوظة", () => _ = LoadOpsSectionAsync(async s =>
        {
            var latest = await liveApi!.GetJsonAsync(s.Session.Token, ["v1", "admin", "ops", "preferences"]);
            ApplyPreferencesObject(latest);
            pendingDeskOpsSuccess = "تم تحميل أحدث تفضيلات العرض.";
        }, "A32"), false, "sync"));
        card.Children.Add(actions);
        body.Children.Add(DeskCard(card));

        async Task SavePreferencesAsync()
        {
            if (liveApi == null || liveGuard?.Capture() is not { } stamp) return;
            if (!int.TryParse(NormalizeOpsDigits(fontBox.Text), out var font) || font < 12 || font > 24)
            { status.Text = "حجم النص يجب أن يكون رقمًا صحيحًا بين 12 و24."; return; }
            if (!int.TryParse(NormalizeOpsDigits(pageBox.Text), out var rows) || rows < 5 || rows > 100)
            { status.Text = "عدد الصفوف يجب أن يكون رقمًا صحيحًا بين 5 و100."; return; }
            if (!ShowReferencePrompt(this, "تأكيد حفظ تفضيلات العرض",
                $"حجم النص: {font}\nعدد الصفوف في الجداول: {rows}", "حفظ التفضيلات") || !liveGuard.IsCurrent(stamp)) return;

            var payload = new JsonObject { ["fontSize"] = font, ["pageSize"] = rows };
            if (deskPrefsRevision > 0) payload["expectedRevision"] = deskPrefsRevision;
            try
            {
                var intent = WriteIntent.New("POST", ["v1", "admin", "ops", "preferences"], payload);
                var saved = await liveApi.SendJsonAsync(stamp.Session.Token, intent);
                if (!liveGuard.IsCurrent(stamp)) return;
                ApplyPreferencesObject(saved);
                pendingDeskOpsSuccess = $"تم حفظ التفضيلات (النسخة {deskPrefsRevision}).";
                MountDesk();
            }
            catch (Exception ex)
            {
                if (!liveGuard.IsCurrent(stamp) || HandleOpsAuthFailure(ex, liveGuard, stamp)) return;
                if (ex is ApiException { Code: "STALE_DOCUMENT" })
                    await RefreshAdminPreferencesAsync(stamp);
                status.Text = FormatOpsError(ex);
            }
        }
    }

    void DeskPermissionsPanel(Panel body)
    {
        FlushOpsFeedback(body);
        if (deskPermissionsCache == null && !deskOpsLoading)
        {
            body.Children.Add(DeskCard(Caption("جارٍ تحميل مصفوفة الصلاحيات…", 14, Muted)));
            _ = LoadOpsSectionAsync(async s =>
            {
                deskPermissionsCache = await liveApi!.GetJsonAsync(s.Session.Token, ["v1", "admin", "ops", "permissions"]);
            }, "A82");
            return;
        }
        var data = deskPermissionsCache;
        if (data == null)
        {
            body.Children.Add(DeskButton("تحديث الصلاحيات", () => { deskPermissionsCache = null; MountDesk(); }, false, "sync"));
            return;
        }

        var currentAccountId = data["currentAccountId"]?.ToString();
        var accounts = (data["accounts"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        var catalogScreens = (data["screens"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        var auditRows = (data["audit"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];

        var accountChoices = accounts.Select(a =>
        {
            var id = a["accountId"]?.ToString() ?? "";
            var login = a["loginName"]?.ToString() ?? id;
            var name = a["displayName"]?.ToString();
            var active = a["active"]?.GetValue<bool>() == true ? "نشط" : "معطّل";
            var boot = a["isBootstrapAdmin"]?.GetValue<bool>() == true ? " · مسؤول أساسي" : "";
            return new OpsChoice(id, $"{(string.IsNullOrWhiteSpace(name) ? login : name)} ({login}) · {active}{boot}");
        }).ToList();

        deskPermissionsAccountId ??= accountChoices.FirstOrDefault()?.Id;
        var selectedAccount = accounts.FirstOrDefault(a => a["accountId"]?.ToString() == deskPermissionsAccountId) ?? accounts.FirstOrDefault();
        var grantedScreens = (selectedAccount?["screens"] as JsonArray)?.Select(n => n?.ToString() ?? "").Where(s => s != "").ToHashSet() ?? [];
        var canManage = selectedAccount?["canManagePermissions"]?.GetValue<bool>() ?? true;

        var screenChoices = catalogScreens.Select(sc =>
        {
            var code = sc["screen"]?.ToString() ?? "";
            var title = sc["title"]?.ToString() ?? code;
            var state = grantedScreens.Contains(code) ? "ممنوحة" : "غير ممنوحة";
            var locked = sc["executable"]?.GetValue<bool>() == false ? " · مقفلة" : "";
            return new OpsChoice(code, $"{code} · {title} [{state}{locked}]");
        }).ToList();

        var card = new StackPanel();
        card.Children.Add(Caption("إدارة صلاحيات الشاشات لحسابات الإدارة", 17, Ink, true));
        card.Children.Add(Caption($"حسابك الحالي: {accountChoices.FirstOrDefault(c=>c.Id==currentAccountId)?.Label ?? "حساب الإدارة"} · يُسجّل كل تغيير وسببه. لا يمكن إزالة آخر مسؤول للصلاحيات.", 13, Muted));

        var accCombo = OpsCombo("حساب الإدارة المستهدف", accountChoices, deskPermissionsAccountId);
        accCombo.SelectionChanged += (_, _) =>
        {
            deskPermissionsAccountId = SelectedChoiceId(accCombo);
            MountDesk();
        };
        card.Children.Add(Caption("حساب الإدارة", 13, Muted, true));
        card.Children.Add(accCombo);

        if (selectedAccount != null)
        {
            var summary = grantedScreens.Count == 0
                ? "لا توجد شاشات ممنوحة حاليًا."
                : $"الشاشات الممنوحة ({grantedScreens.Count}): {string.Join("، ", grantedScreens.OrderBy(s => s))}";
            card.Children.Add(Caption(summary, 13, canManage ? Good : Red, true));
        }

        var scrCombo = OpsCombo("شاشة الصلاحية المستهدفة", screenChoices);
        card.Children.Add(Caption("الشاشة المستهدفة", 13, Muted, true));
        card.Children.Add(scrCombo);

        var reasonBox = DeskInput("سبب تعديل الصلاحية (مطلوب)", "");
        card.Children.Add(Caption("سبب التعديل في سجل التدقيق (مطلوب)", 13, Muted, true));
        card.Children.Add(reasonBox);

        var status = Caption("", 13, Red);
        card.Children.Add(status);

        var btns = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        btns.Children.Add(DeskButton("منح الصلاحية", () => _ = ApplyPermissionAsync("grant"), true, "check"));
        btns.Children.Add(DeskButton("سحب الصلاحية", () => _ = ApplyPermissionAsync("revoke"), false, "shield"));
        btns.Children.Add(DeskButton("تحديث مصفوفة الصلاحيات", () =>
        {
            deskPermissionsCache = null;
            MountDesk();
        }, false, "sync"));
        card.Children.Add(btns);
        body.Children.Add(DeskCard(card));

        DeskTable(body, "دليل الشاشات وحالة صلاحية الحساب المحدد",
            "الشاشة|العنوان|النمط|الدفعة|الحالة للحساب|الوضع التشغيلي",
            catalogScreens.Select(sc =>
            {
                var code = sc["screen"]?.ToString() ?? "";
                var lockNote = sc["executable"]?.GetValue<bool>() == false
                    ? "التنفيذ غير متاح"
                    : "متاحة";
                return new[]
                {
                    code,
                    ValueOf(sc, "title"),
                    ValueOf(sc, "kind") switch
                    {
                        "draft_locked"=>"مسودة فقط","workflow"=>"مسار عمل","ops_write"=>"تعديل",
                        "posting_026"=>"ترحيل","read" or "ops_read"=>"عرض",_=>"راجع الصلاحيات"
                    },
                    ValueOf(sc, "batch"),
                    grantedScreens.Contains(code) ? "ممنوحة" : "غير ممنوحة",
                    lockNote
                };
            }),
            i =>
            {
                if (i >= 0 && i < screenChoices.Count) scrCombo.SelectedIndex = i;
            },
            "تحديد");

        DeskTable(body, "سجل تدقيق تعديلات الصلاحيات (آخر 100 حركة)",
            "التاريخ|المنفذ|المستهدف|الشاشة|الإجراء|السبب",
            auditRows.Select(r => new[]
            {
                ValueOf(r, "recordedAt"),
                ValueOf(r, "actorLogin"),
                ValueOf(r, "targetLogin"),
                ValueOf(r, "screen"),
                ValueOf(r, "action") == "grant" ? "منح" : "سحب",
                ValueOf(r, "reason")
            }));

        async Task ApplyPermissionAsync(string action)
        {
            if (liveApi == null || liveGuard?.Capture() is not { } stamp) return;
            var accountId = SelectedChoiceId(accCombo);
            var screen = SelectedChoiceId(scrCombo);
            var reason = reasonBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(accountId) || string.IsNullOrWhiteSpace(screen))
            { status.Text = "اختر حساب الإدارة والشاشة أولًا."; return; }
            if (reason.Length < 1 || reason.Length > 500)
            { status.Text = "أدخل سببًا واضحًا بين 1 و500 حرف."; return; }
            var actionAr = action == "grant" ? "منح" : "سحب";
            if (!ShowReferencePrompt(this, $"تأكيد {actionAr} الصلاحية",
                $"الحساب: {accountChoices.FirstOrDefault(a => a.Id == accountId)?.Label}\nالشاشة: {screen}\nالسبب: {reason}",
                actionAr) || !liveGuard.IsCurrent(stamp)) return;
            try
            {
                btns.IsEnabled=false;
                var bodyObj = new JsonObject
                {
                    ["accountId"] = accountId,
                    ["screen"] = screen,
                    ["action"] = action,
                    ["reason"] = reason
                };
                var intent = WriteIntent.New("POST", ["v1", "admin", "ops", "permissions"], bodyObj);
                var result = await liveApi.SendJsonAsync(stamp.Session.Token, intent);
                if (!liveGuard.IsCurrent(stamp)) return;
                ResetDeskOpsCaches();
                deskPermissionsCache = await liveApi.GetJsonAsync(stamp.Session.Token, ["v1", "admin", "ops", "permissions"]);
                if (!liveGuard.IsCurrent(stamp)) return;
                pendingDeskOpsSuccess = $"تم {actionAr} صلاحية {screen} للحساب المحدد (إجمالي الصلاحيات: {(result["screens"] as JsonArray)?.Count ?? 0}).";
                MountDesk();
            }
            catch (Exception ex)
            {
                if (!liveGuard.IsCurrent(stamp) || HandleOpsAuthFailure(ex, liveGuard, stamp)) return;
                status.Text = FormatOpsError(ex);
            }
            finally { btns.IsEnabled=true; }
        }
    }

    void DeskReportsPanel(Panel body)
    {
        FlushOpsFeedback(body);
        var card = new StackPanel();
        card.Children.Add(Caption("تشغيل الكشوف والتقارير المالية الفعلية", 17, Ink, true));

        var typeChoices = new[]
        {
            new OpsChoice("trial_balance", "ميزان المراجعة (trial_balance)"),
            new OpsChoice("account_statement", "كشف حساب تفصيلي (account_statement)"),
            new OpsChoice("inventory_valuation", "تقييم المخزون (inventory_valuation)"),
            new OpsChoice("commerce_ledger", "دفتر عمليات المتجر (commerce_ledger)")
        };
        var currencyChoices = new[]
        {
            new OpsChoice("", "كل العملات"),
            new OpsChoice("YER", "YER"),
            new OpsChoice("SAR", "SAR"),
            new OpsChoice("USD", "USD")
        };

        var typeCombo = OpsCombo("نوع التقرير المالي", typeChoices, deskReportType);
        var accountBox = DeskInput("رمز الحساب للتقرير", deskReportAccount);
        accountBox.FlowDirection = FlowDirection.LeftToRight;
        var currCombo = OpsCombo("عملة التقرير", currencyChoices, deskReportCurrency);
        var fromBox = DeskInput("من تاريخ التقرير (YYYY-MM-DD)", deskReportFrom);
        fromBox.FlowDirection = FlowDirection.LeftToRight;
        var toBox = DeskInput("إلى تاريخ التقرير (YYYY-MM-DD)", deskReportTo);
        toBox.FlowDirection = FlowDirection.LeftToRight;

        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = ActualWidth < 860 ? 1 : 2, Margin = new Thickness(0, 8, 0, 8) };
        void AddField(string label, UIElement ctrl)
        {
            var wrap = new StackPanel { Margin = new Thickness(0, 0, 8, 4) };
            wrap.Children.Add(Caption(label, 12, Muted, true));
            wrap.Children.Add(ctrl);
            grid.Children.Add(wrap);
        }
        AddField("نوع التقرير", typeCombo);
        AddField("الحساب (مطلوب لكشف الحساب)", accountBox);
        AddField("العملة (اختياري)", currCombo);
        AddField("من تاريخ (YYYY-MM-DD)", fromBox);
        AddField("إلى تاريخ (YYYY-MM-DD)", toBox);
        card.Children.Add(grid);

        var status = Caption("", 13, Red);
        card.Children.Add(status);
        card.Children.Add(DeskButton("تشغيل التقرير الآن", () => _ = RunReportAsync(), true, "chart"));
        body.Children.Add(DeskCard(card));

        if (deskLastReport != null)
        {
            var noteText = deskLastReport["note"]?.ToString();
            if (!string.IsNullOrWhiteSpace(noteText))
                OpsBanner(body, "ملاحظة التقرير", noteText, isWarning: false);

            if (deskLastReport["totals"] is JsonObject totals && totals.Count > 0)
            {
                var summaryItems = totals.Select(p => $"{FriendlyOpsKey(p.Key)}: {p.Value}").ToArray();
                body.Children.Add(DeskCard(Caption("الإجماليات   ·   " + string.Join("   |   ", summaryItems), 14, Ink, true)));
            }

            var rows = (deskLastReport["rows"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
            if (rows.Count == 0)
            {
                body.Children.Add(DeskCard(Caption("لا توجد صفوف مطابقة لمعايير التقرير المحددة.", 14, Muted)));
            }
            else
            {
                var keys = rows.SelectMany(r => r.Select(k => k.Key)).Distinct().ToArray();
                var headers = string.Join('|', keys.Select(FriendlyOpsKey));
                DeskTable(body, $"نتائج التقرير ({deskLastReport["reportType"]})", headers,
                    rows.Select(r => keys.Select(k => ValueOf(r, k)).ToArray()));
            }
        }

        async Task RunReportAsync()
        {
            if (liveApi == null || liveGuard?.Capture() is not { } stamp) return;
            var repType = SelectedChoiceId(typeCombo) ?? "trial_balance";
            var acct = accountBox.Text.Trim();
            var cur = SelectedChoiceId(currCombo) ?? "";
            var from = NormalizeOpsDigits(fromBox.Text);
            var to = NormalizeOpsDigits(toBox.Text);

            if (repType == "account_statement" && acct == "")
            { status.Text = "أدخل رمز الحساب لتشغيل كشف الحساب."; return; }
            if (acct != "" && (!Regex.IsMatch(acct, @"^[A-Za-z0-9_-]{1,32}$") || acct == "-"))
            { status.Text = "رمز الحساب غير صالح."; return; }
            if (from != "" && !DateOnly.TryParseExact(from, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            { status.Text = "صيغة تاريخ البداية يجب أن تكون YYYY-MM-DD."; return; }
            if (to != "" && !DateOnly.TryParseExact(to, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            { status.Text = "صيغة تاريخ النهاية يجب أن تكون YYYY-MM-DD."; return; }

            deskReportType = repType;
            deskReportAccount = acct;
            deskReportCurrency = cur;
            deskReportFrom = from;
            deskReportTo = to;

            var query = new Dictionary<string, string?> { ["reportType"] = repType };
            if (acct != "") query["account"] = acct;
            if (cur != "") query["currency"] = cur;
            if (from != "") query["from"] = from;
            if (to != "") query["to"] = to;

            try
            {
                deskLastReport = await liveApi.GetJsonAsync(stamp.Session.Token, ["v1", "admin", "ops", "reports"], query);
                if (!liveGuard.IsCurrent(stamp)) return;
                MountDesk();
            }
            catch (Exception ex)
            {
                if (!liveGuard.IsCurrent(stamp) || HandleOpsAuthFailure(ex, liveGuard, stamp)) return;
                status.Text = FormatOpsError(ex);
            }
        }
    }

    void DeskSkuMappingsPanel(Panel body)
    {
        FlushOpsFeedback(body);
        if (deskSkuMappingsCache == null && !deskOpsLoading)
        {
            body.Children.Add(DeskCard(Caption("جارٍ تحميل مطابقات الأصناف الخارجية…", 14, Muted)));
            _ = LoadOpsSectionAsync(async s =>
            {
                var q = new Dictionary<string, string?>();
                if (!string.IsNullOrWhiteSpace(deskMerchant)) q["merchantId"] = deskMerchant;
                deskSkuMappingsCache = await liveApi!.GetJsonAsync(s.Session.Token, ["v1", "admin", "ops", "sku-mappings"], q);
            }, "A59");
            return;
        }
        var data = deskSkuMappingsCache;
        if (data == null)
        {
            body.Children.Add(DeskButton("تحديث المطابقات", () => { deskSkuMappingsCache = null; MountDesk(); }, false, "sync"));
            return;
        }

        var items = (data["items"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        var branches = (data["branches"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        var skus = (data["skus"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        var editingItem = items.FirstOrDefault(x => x["id"]?.ToString() == deskEditingSkuMapKey);

        var branchChoices = branches.Select(b => new OpsChoice(
            b["branchId"]?.ToString() ?? "",
            $"{ValueOf(b, "merchantName")} · {ValueOf(b, "branchName")} (#{ValueOf(b, "branchId")})")).ToList();
        var skuChoices = skus.Select(s => new OpsChoice(
            s["skuId"]?.ToString() ?? "",
            $"{ValueOf(s, "name")} (#{ValueOf(s, "skuId")})")).ToList();

        var editor = new StackPanel();
        editor.Children.Add(Caption(editingItem == null ? "ربط صنف خارجي جديد" : $"تعديل مطابقة #{ValueOf(editingItem, "id")} (النسخة {ValueOf(editingItem, "version")})", 17, Ink, true));
        var branchCombo = OpsCombo("الفرع المستهدف للمطابقة", branchChoices, editingItem?["branchId"]?.ToString());
        var sourceBox = DeskInput("اسم نظام المصدر الخارجي", editingItem?["sourceSystem"]?.ToString() ?? "pos");
        var extCodeBox = DeskInput("الرمز الخارجي للصنف", editingItem?["externalCode"]?.ToString() ?? "");
        extCodeBox.FlowDirection = FlowDirection.LeftToRight;
        var skuCombo = OpsCombo("الصنف الداخلي المربوط", skuChoices, editingItem?["skuId"]?.ToString());
        var activeCheck = new CheckBox
        {
            Content = "المطابقة نشطة وفعالة",
            IsChecked = editingItem?["active"]?.GetValue<bool>() ?? true,
            FontFamily = arabic,
            Margin = new Thickness(0, 4, 0, 8)
        };

        editor.Children.Add(Caption("الفرع", 13, Muted, true)); editor.Children.Add(branchCombo);
        editor.Children.Add(Caption("نظام المصدر (مثل pos أو erp)", 13, Muted, true)); editor.Children.Add(sourceBox);
        editor.Children.Add(Caption("الرمز الخارجي لدى التاجر", 13, Muted, true)); editor.Children.Add(extCodeBox);
        editor.Children.Add(Caption("الصنف الداخلي في مقطوب", 13, Muted, true)); editor.Children.Add(skuCombo);
        editor.Children.Add(activeCheck);

        var status = Caption("", 13, Red);
        editor.Children.Add(status);

        var btns = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        btns.Children.Add(DeskButton(editingItem == null ? "إنشاء المطابقة" : "حفظ تعديل المطابقة", () => _ = SaveSkuMappingAsync(), true, "check"));
        if (editingItem != null)
            btns.Children.Add(DeskButton("مطابقة جديدة", () => { deskEditingSkuMapKey = null; MountDesk(); }));
        btns.Children.Add(DeskButton("تحديث المطابقات", () => { deskSkuMappingsCache = null; MountDesk(); }, false, "sync"));
        editor.Children.Add(btns);
        body.Children.Add(DeskCard(editor));

        DeskTable(body, "مطابقات الأصناف الخارجية المسجلة",
            "المعرف|التاجر|الفرع|المصدر|الرمز الخارجي|الصنف الداخلي|الحالة|النسخة",
            items.Select(r => new[]
            {
                ValueOf(r, "id"), ValueOf(r, "merchantName"), ValueOf(r, "branchName"),
                ValueOf(r, "sourceSystem"), ValueOf(r, "externalCode"), ValueOf(r, "skuName"),
                r["active"]?.GetValue<bool>() == true ? "نشط" : "معطّل", ValueOf(r, "version")
            }),
            i =>
            {
                if (i >= 0 && i < items.Count)
                {
                    deskEditingSkuMapKey = items[i]["id"]?.ToString();
                    MountDesk();
                }
            }, "تحرير");

        async Task SaveSkuMappingAsync()
        {
            if (liveApi == null || liveGuard?.Capture() is not { } stamp) return;
            var branchId = SelectedChoiceId(branchCombo);
            var skuId = SelectedChoiceId(skuCombo);
            var source = sourceBox.Text.Trim();
            var extCode = extCodeBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(branchId) || string.IsNullOrWhiteSpace(skuId) || source == "" || extCode == "")
            { status.Text = "اختر الفرع والصنف الداخلي وأدخل المصدر والرمز الخارجي."; return; }
            var expectedVersion = editingItem?["version"]?.GetValue<int>() ?? 0;
            if (!ShowReferencePrompt(this, "معاينة مطابقة الصنف",
                $"الفرع: {branchId}\nالمصدر: {source}\nالرمز الخارجي: {extCode}\nالصنف الداخلي: {skuId}\nالحالة: {(activeCheck.IsChecked == true ? "نشط" : "معطّل")}\nالنسخة المتوقعة: {expectedVersion}",
                "تأكيد الحفظ") || !liveGuard.IsCurrent(stamp)) return;
            try
            {
                var bodyObj = new JsonObject
                {
                    ["branchId"] = branchId,
                    ["sourceSystem"] = source,
                    ["externalCode"] = extCode,
                    ["skuId"] = skuId,
                    ["active"] = activeCheck.IsChecked == true,
                    ["expectedVersion"] = expectedVersion
                };
                var intent = WriteIntent.New("POST", ["v1", "admin", "ops", "sku-mappings"], bodyObj);
                var saved = await liveApi.SendJsonAsync(stamp.Session.Token, intent);
                if (!liveGuard.IsCurrent(stamp)) return;
                deskEditingSkuMapKey = saved["id"]?.ToString();
                deskSkuMappingsCache = await liveApi.GetJsonAsync(stamp.Session.Token, ["v1", "admin", "ops", "sku-mappings"]);
                if (!liveGuard.IsCurrent(stamp)) return;
                pendingDeskOpsSuccess = $"تم حفظ مطابقة الرمز الخارجي «{extCode}».";
                MountDesk();
            }
            catch (Exception ex)
            {
                if (!liveGuard.IsCurrent(stamp) || HandleOpsAuthFailure(ex, liveGuard, stamp)) return;
                status.Text = FormatOpsError(ex);
            }
        }
    }

    void DeskTicketsPanel(Panel body, bool focusFollowup)
    {
        FlushOpsFeedback(body);
        if (deskTicketsCache == null && !deskOpsLoading)
        {
            body.Children.Add(DeskCard(Caption("جارٍ تحميل تذاكر الدعم وبلاغات الضمان…", 14, Muted)));
            _ = LoadOpsSectionAsync(async s =>
            {
                var q = new Dictionary<string, string?>();
                if (!string.IsNullOrWhiteSpace(deskTicketsStatusFilter)) q["status"] = deskTicketsStatusFilter;
                deskTicketsCache = await liveApi!.GetJsonAsync(s.Session.Token, ["v1", "admin", "ops", "tickets"], q);
            }, focusFollowup ? "A65" : "A18");
            return;
        }
        var data = deskTicketsCache;
        if (data == null)
        {
            body.Children.Add(DeskButton("تحديث التذاكر", () => { deskTicketsCache = null; MountDesk(); }, false, "sync"));
            return;
        }

        if (data["externalMessagingEnabled"]?.GetValue<bool>() == false &&
            data["lockedReason"]?.ToString() is { Length: > 0 } lockReason)
            OpsBanner(body, "متابعة داخلية", "تُحفظ المتابعة في التذكرة دون إرسال رسالة للعميل.", isWarning: true);

        var items = (data["items"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        var claims = (data["warrantyClaims"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        var agents = (data["agents"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        deskSelectedTicketId ??= items.FirstOrDefault()?["id"]?.ToString();
        var selected = items.FirstOrDefault(x => x["id"]?.ToString() == deskSelectedTicketId) ?? items.FirstOrDefault();

        var filterChoices = new[]
        {
            new OpsChoice("", "كل الحالات"),
            new OpsChoice("open", "مفتوحة (open)"),
            new OpsChoice("in_progress", "قيد المعالجة (in_progress)"),
            new OpsChoice("waiting_customer", "بانتظار العميل (waiting_customer)"),
            new OpsChoice("resolved", "تم الحل (resolved)"),
            new OpsChoice("closed", "مغلقة (closed)")
        };
        var filterCombo = OpsCombo("تصفية حالة التذاكر", filterChoices, deskTicketsStatusFilter ?? "");
        filterCombo.SelectionChanged += (_, _) =>
        {
            var next = SelectedChoiceId(filterCombo);
            deskTicketsStatusFilter = string.IsNullOrWhiteSpace(next) ? null : next;
            deskTicketsCache = null;
            MountDesk();
        };
        var topRow = new StackPanel();
        topRow.Children.Add(Caption("تصفية التذاكر حسب الحالة", 13, Muted, true));
        topRow.Children.Add(filterCombo);
        topRow.Children.Add(DeskButton("تحديث القائمة", () => { deskTicketsCache = null; MountDesk(); }, false, "sync"));
        body.Children.Add(DeskCard(topRow));

        if (!focusFollowup)
        {
            var createCard = new StackPanel();
            createCard.Children.Add(Caption("فتح تذكرة دعم جديدة", 17, Ink, true));
            var issueBox = DeskInput("نوع المشكلة في التذكرة", "");
            var channelCombo = OpsCombo("قناة التواصل للتذكرة",
            [
                new("internal", "داخلي (internal)"),
                new("in_app", "داخل التطبيق (in_app)"),
                new("phone", "هاتف (phone)"),
                new("whatsapp_manual", "واتساب يدوي (whatsapp_manual)"),
                new("sms_manual", "رسالة نصية يدوية (sms_manual)")
            ]);
            var priorityCombo = OpsCombo("أولوية التذكرة",
            [
                new("normal", "عادية (normal)"),
                new("low", "منخفضة (low)"),
                new("high", "عالية (high)"),
                new("urgent", "عاجلة (urgent)")
            ]);
            var orderChoices = new List<OpsChoice> { new("", "بدون ربط بطلب") };
            orderChoices.AddRange(liveAdminOrders.Select(o => new OpsChoice(
                ValueOf(o, "orderId"), $"طلب #{ValueOf(o, "orderId")} · {ValueOf(o, "merchantName")}")).DistinctBy(c => c.Id));
            var orderCombo = OpsCombo("رقم الطلب المرتبط بالتذكرة", orderChoices);
            var claimChoices = new List<OpsChoice> { new("", "بدون ربط ببلاغ ضمان") };
            claimChoices.AddRange(claims.Select(c => new OpsChoice(
                ValueOf(c, "claimId"), $"بلاغ طلب #{ValueOf(c, "orderId")} · {ValueOf(c, "status")} · {ValueOf(c, "description")}")));
            var claimCombo = OpsCombo("بلاغ الضمان المرتبط", claimChoices);
            var summaryBox = DeskInput("وصف الشكوى والتفاصيل", "");
            summaryBox.AcceptsReturn = true; summaryBox.TextWrapping = TextWrapping.Wrap; summaryBox.MinHeight = 68;

            createCard.Children.Add(Caption("نوع المشكلة", 13, Muted, true)); createCard.Children.Add(issueBox);
            createCard.Children.Add(Caption("القناة", 13, Muted, true)); createCard.Children.Add(channelCombo);
            createCard.Children.Add(Caption("الأولوية", 13, Muted, true)); createCard.Children.Add(priorityCombo);
            createCard.Children.Add(Caption("الطلب المرتبط (اختياري)", 13, Muted, true)); createCard.Children.Add(orderCombo);
            createCard.Children.Add(Caption("بلاغ الضمان المرتبط (اختياري)", 13, Muted, true)); createCard.Children.Add(claimCombo);
            createCard.Children.Add(Caption("ملخص الشكوى", 13, Muted, true)); createCard.Children.Add(summaryBox);
            var createErr = Caption("", 13, Red);
            createCard.Children.Add(createErr);
            createCard.Children.Add(DeskButton("إنشاء التذكرة", () => _ = CreateTicketAsync(), true, "plus"));
            body.Children.Add(DeskCard(createCard));

            async Task CreateTicketAsync()
            {
                if (liveApi == null || liveGuard?.Capture() is not { } stamp) return;
                var kind = issueBox.Text.Trim();
                var summary = summaryBox.Text.Trim();
                if (kind == "" || summary == "")
                { createErr.Text = "أدخل نوع المشكلة وملخص الشكوى."; return; }
                var bodyObj = new JsonObject
                {
                    ["issueKind"] = kind,
                    ["channel"] = SelectedChoiceId(channelCombo) ?? "internal",
                    ["priority"] = SelectedChoiceId(priorityCombo) ?? "normal",
                    ["summary"] = summary
                };
                var ord = SelectedChoiceId(orderCombo);
                if (!string.IsNullOrWhiteSpace(ord)) bodyObj["orderId"] = ord;
                var clm = SelectedChoiceId(claimCombo);
                if (!string.IsNullOrWhiteSpace(clm)) bodyObj["claimId"] = clm;
                if (!ShowReferencePrompt(this, "تأكيد فتح التذكرة", $"النوع: {kind}\nالملخص: {summary}", "فتح التذكرة") || !liveGuard.IsCurrent(stamp)) return;
                try
                {
                    var created = await liveApi.SendJsonAsync(stamp.Session.Token, WriteIntent.New("POST", ["v1", "admin", "ops", "tickets"], bodyObj));
                    if (!liveGuard.IsCurrent(stamp)) return;
                    deskSelectedTicketId = created["id"]?.ToString();
                    deskTicketsCache = await liveApi.GetJsonAsync(stamp.Session.Token, ["v1", "admin", "ops", "tickets"]);
                    if (!liveGuard.IsCurrent(stamp)) return;
                    pendingDeskOpsSuccess = $"تم فتح التذكرة {ValueOf(created, "ticketRef")}.";
                    MountDesk();
                }
                catch (Exception ex)
                {
                    if (!liveGuard.IsCurrent(stamp) || HandleOpsAuthFailure(ex, liveGuard, stamp)) return;
                    createErr.Text = FormatOpsError(ex);
                }
            }
        }

        DeskTable(body, "تذاكر الدعم والشكاوى",
            "المرجع|الحالة|الأولوية|النوع|القناة|المسؤول|النسخة|آخر تحديث",
            items.Select(t => new[]
            {
                ValueOf(t, "ticketRef"), ValueOf(t, "status"), ValueOf(t, "priority"),
                ValueOf(t, "issueKind"), ValueOf(t, "channel"), ValueOf(t, "assignedLogin"),
                ValueOf(t, "version"), ValueOf(t, "updatedAt")
            }),
            i =>
            {
                if (i >= 0 && i < items.Count)
                {
                    deskSelectedTicketId = items[i]["id"]?.ToString();
                    Navigate("A65");
                }
            }, "متابعة");

        if (selected != null)
        {
            var ticketId = selected["id"]?.ToString() ?? "";
            var ticketVer = selected["version"]?.GetValue<int>() ?? 1;
            var detail = new StackPanel();
            detail.Children.Add(Caption($"متابعة التذكرة {ValueOf(selected, "ticketRef")} (النسخة {ticketVer})", 17, Ink, true));
            detail.Children.Add(Caption($"النوع: {ValueOf(selected, "issueKind")} · الحالة: {ValueOf(selected, "status")} · المسؤول: {ValueOf(selected, "assignedLogin")}", 13, Muted));
            detail.Children.Add(Caption($"الملخص: {ValueOf(selected, "summary")}", 14, Ink));

            var notes = (selected["notes"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
            if (notes.Count > 0)
            {
                detail.Children.Add(Caption("سجل الملاحظات ومسودات العملاء:", 14, Ink, true));
                foreach (var n in notes)
                {
                    var vis = ValueOf(n, "visibility") == "customer_draft" ? "مسودة للعميل" : "ملاحظة داخلية";
                    detail.Children.Add(DeskCard(Caption($"[{vis}] {ValueOf(n, "authorLogin")} · {ValueOf(n, "createdAt")}\n{ValueOf(n, "body")}", 13), 10));
                }
            }

            var statusCombo = OpsCombo("تحديث حالة التذكرة",
            [
                new("open", "مفتوحة (open)"),
                new("in_progress", "قيد المعالجة (in_progress)"),
                new("waiting_customer", "بانتظار العميل (waiting_customer)"),
                new("resolved", "تم الحل (resolved)"),
                new("closed", "مغلقة (closed)")
            ], selected["status"]?.ToString());
            var agentChoices = new List<OpsChoice> { new("", "غير مسندة") };
            agentChoices.AddRange(agents.Select(a => new OpsChoice(
                a["accountId"]?.ToString() ?? "",
                $"{ValueOf(a, "displayName")} ({ValueOf(a, "loginName")})")));
            var agentCombo = OpsCombo("الموظف المسؤول عن التذكرة", agentChoices, selected["assignedAccountId"]?.ToString() ?? "");
            var noteBox = DeskInput("ملاحظة المتابعة الداخلية", "");
            noteBox.AcceptsReturn = true; noteBox.TextWrapping = TextWrapping.Wrap;
            var draftBox = DeskInput("مسودة رسالة العميل الداخلية", "");
            draftBox.AcceptsReturn = true; draftBox.TextWrapping = TextWrapping.Wrap;

            detail.Children.Add(Caption("الحالة الجديدة", 13, Muted, true)); detail.Children.Add(statusCombo);
            detail.Children.Add(Caption("إسناد إلى موظف", 13, Muted, true)); detail.Children.Add(agentCombo);
            detail.Children.Add(Caption("ملاحظة داخلية (اختياري)", 13, Muted, true)); detail.Children.Add(noteBox);
            detail.Children.Add(Caption("مسودة رسالة العميل (تُحفظ داخليًا فقط)", 13, Muted, true)); detail.Children.Add(draftBox);

            var followErr = Caption("", 13, Red);
            detail.Children.Add(followErr);
            detail.Children.Add(DeskButton("حفظ المتابعة على التذكرة", () => _ = SaveFollowupAsync(), true, "check"));
            body.Children.Add(DeskCard(detail));

            async Task SaveFollowupAsync()
            {
                if (liveApi == null || liveGuard?.Capture() is not { } stamp) return;
                var nextStatus = SelectedChoiceId(statusCombo);
                var nextAgent = SelectedChoiceId(agentCombo);
                var internalNote = noteBox.Text.Trim();
                var customerDraft = draftBox.Text.Trim();
                var bodyObj = new JsonObject
                {
                    ["expectedVersion"] = ticketVer,
                    ["status"] = nextStatus,
                    ["assignedAccountId"] = string.IsNullOrWhiteSpace(nextAgent) ? null : nextAgent
                };
                if (internalNote != "") bodyObj["internalNote"] = internalNote;
                if (customerDraft != "") bodyObj["customerMessageDraft"] = customerDraft;
                if (!ShowReferencePrompt(this, "تأكيد متابعة التذكرة",
                    $"التذكرة: {ValueOf(selected, "ticketRef")}\nالحالة الجديدة: {nextStatus}\nالنسخة: {ticketVer}", "تأكيد الحفظ") || !liveGuard.IsCurrent(stamp)) return;
                try
                {
                    await liveApi.SendJsonAsync(stamp.Session.Token, WriteIntent.New("POST", ["v1", "admin", "ops", "tickets", ticketId, "followup"], bodyObj));
                    if (!liveGuard.IsCurrent(stamp)) return;
                    deskTicketsCache = await liveApi.GetJsonAsync(stamp.Session.Token, ["v1", "admin", "ops", "tickets"]);
                    if (!liveGuard.IsCurrent(stamp)) return;
                    pendingDeskOpsSuccess = $"تم حفظ المتابعة على التذكرة {ValueOf(selected, "ticketRef")}.";
                    MountDesk();
                }
                catch (Exception ex)
                {
                    if (!liveGuard.IsCurrent(stamp) || HandleOpsAuthFailure(ex, liveGuard, stamp)) return;
                    followErr.Text = FormatOpsError(ex);
                }
            }
        }
    }

    void DeskWithdrawalsPanel(Panel body)
    {
        FlushOpsFeedback(body);
        if (deskWithdrawalsCache == null && !deskOpsLoading)
        {
            body.Children.Add(DeskCard(Caption("جارٍ تحميل طلبات سحب التجار…", 14, Muted)));
            _ = LoadOpsSectionAsync(async s =>
            {
                var q = new Dictionary<string, string?>();
                if (!string.IsNullOrWhiteSpace(deskWithdrawalsStatusFilter)) q["status"] = deskWithdrawalsStatusFilter;
                deskWithdrawalsCache = await liveApi!.GetJsonAsync(s.Session.Token, ["v1", "admin", "ops", "withdrawals"], q);
            }, "A74");
            return;
        }
        var data = deskWithdrawalsCache;
        if (data == null)
        {
            body.Children.Add(DeskButton("تحديث طلبات السحب", () => { deskWithdrawalsCache = null; MountDesk(); }, false, "sync"));
            return;
        }

        if (data["externalPayoutEnabled"]?.GetValue<bool>() == false &&
            data["lockedReason"]?.ToString() is { Length: > 0 } lockReason)
            OpsBanner(body, "مراجعة طلب السحب", "لا يرسل قرار المراجعة حوالة مصرفية.", isWarning: true);

        var items = (data["items"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        deskSelectedWithdrawalId ??= items.FirstOrDefault()?["requestId"]?.ToString();
        var selected = items.FirstOrDefault(x => x["requestId"]?.ToString() == deskSelectedWithdrawalId) ?? items.FirstOrDefault();

        var filterCombo = OpsCombo("تصفية حالة طلبات السحب",
        [
            new("", "كل الطلبات"),
            new("pending", "قيد المراجعة (pending)"),
            new("rejected", "مرفوضة (rejected)"),
            new("cancelled", "ملغاة (cancelled)")
        ], deskWithdrawalsStatusFilter ?? "");
        filterCombo.SelectionChanged += (_, _) =>
        {
            var next = SelectedChoiceId(filterCombo);
            deskWithdrawalsStatusFilter = string.IsNullOrWhiteSpace(next) ? null : next;
            deskWithdrawalsCache = null;
            MountDesk();
        };
        var topCard = new StackPanel();
        topCard.Children.Add(Caption("تصفية طلبات السحب", 13, Muted, true));
        topCard.Children.Add(filterCombo);
        topCard.Children.Add(DeskButton("تحديث طلبات السحب", () => { deskWithdrawalsCache = null; MountDesk(); }, false, "sync"));
        body.Children.Add(DeskCard(topCard));

        DeskTable(body, "طلبات سحب مستحقات التجار",
            "المرجع|التاجر|الفرع|المستفيد|المبلغ|الحالة|قرار المراجعة",
            items.Select(w => new[]
            {
                ValueOf(w, "requestId"), ValueOf(w, "merchantName"), ValueOf(w, "branchName"),
                ValueOf(w, "beneficiary"), ValueOf(w, "amount"), ValueOf(w, "status"),
                w["review"]?["decision"]?.ToString() ?? "—"
            }),
            i =>
            {
                if (i >= 0 && i < items.Count)
                {
                    deskSelectedWithdrawalId = items[i]["requestId"]?.ToString();
                    MountDesk();
                }
            }, "مراجعة");

        if (selected != null)
        {
            var reqId = selected["requestId"]?.ToString() ?? "";
            var reqStatus = selected["status"]?.ToString() ?? "";
            var panel = new StackPanel();
            panel.Children.Add(Caption($"مراجعة طلب السحب · {ValueOf(selected, "merchantName")} / {ValueOf(selected, "branchName")}", 17, Ink, true));
            panel.Children.Add(Caption($"المبلغ: {ValueOf(selected, "amount")} · المستفيد: {ValueOf(selected, "beneficiary")} · الحالة: {reqStatus}", 14, Ink));
            if (selected["funds"] is JsonObject funds)
                panel.Children.Add(Caption($"أرصدة الفرع: {string.Join(" · ", funds.Select(p => $"{p.Key}: {p.Value}"))}", 13, Muted));
            if (selected["review"] is JsonObject rev)
                panel.Children.Add(Caption($"قرار سابق: {ValueOf(rev, "decision")} بواسطة {ValueOf(rev, "reviewedBy")} — {ValueOf(rev, "note")}", 13, Good, true));

            var noteBox = DeskInput("ملاحظة قرار مراجعة السحب", "");
            panel.Children.Add(Caption("ملاحظة المراجعة (مطلوبة للاعتماد اليدوي أو الرفض)", 13, Muted, true));
            panel.Children.Add(noteBox);
            var err = Caption("", 13, Red);
            panel.Children.Add(err);

            var btns = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            btns.Children.Add(DeskButton("اعتماد المراجعة اليدوية", () => _ = ReviewWithdrawalAsync("approve_manual", "اعتماد يدوي"), true, "check"));
            btns.Children.Add(DeskButton("رفض وفك حجز الرصيد", () => _ = ReviewWithdrawalAsync("reject", "رفض السحب"), false, "shield"));
            btns.Children.Add(DeskButton("التحويل البنكي التلقائي (مقفل)", () => _ = ReviewWithdrawalAsync("execute_payout", "التحويل الآلي"), false, "lock"));
            panel.Children.Add(btns);
            body.Children.Add(DeskCard(panel));

            async Task ReviewWithdrawalAsync(string action, string label)
            {
                if (liveApi == null || liveGuard?.Capture() is not { } stamp) return;
                var noteText = noteBox.Text.Trim();
                if (action != "execute_payout" && noteText == "")
                { err.Text = "أدخل ملاحظة المراجعة أولًا."; return; }
                if (!ShowReferencePrompt(this, $"تأكيد {label}",
                    $"الطلب: {reqId}\nالتاجر: {ValueOf(selected, "merchantName")}\nالمبلغ: {ValueOf(selected, "amount")}", label) || !liveGuard.IsCurrent(stamp)) return;
                try
                {
                    var bodyObj = new JsonObject { ["action"] = action };
                    if (noteText != "") bodyObj["note"] = noteText;
                    await liveApi.SendJsonAsync(stamp.Session.Token, WriteIntent.New("POST", ["v1", "admin", "ops", "withdrawals", reqId, "review"], bodyObj));
                    if (!liveGuard.IsCurrent(stamp)) return;
                    deskWithdrawalsCache = await liveApi.GetJsonAsync(stamp.Session.Token, ["v1", "admin", "ops", "withdrawals"]);
                    if (!liveGuard.IsCurrent(stamp)) return;
                    pendingDeskOpsSuccess = $"تم تسجيل قرار «{label}» لطلب السحب.";
                    MountDesk();
                }
                catch (Exception ex)
                {
                    if (!liveGuard.IsCurrent(stamp) || HandleOpsAuthFailure(ex, liveGuard, stamp)) return;
                    err.Text = FormatOpsError(ex);
                }
            }
        }
    }

    void DeskRestoreDrillsPanel(Panel body, bool focusRecordForm)
    {
        FlushOpsFeedback(body);
        if (deskRestoreDrillsCache == null && !deskOpsLoading)
        {
            body.Children.Add(DeskCard(Caption("جارٍ تحميل حالة النسخ الاحتياطي وتمارين الاستعادة…", 14, Muted)));
            _ = LoadOpsSectionAsync(async s =>
            {
                deskRestoreDrillsCache = await liveApi!.GetJsonAsync(s.Session.Token, ["v1", "admin", "ops", "restore-drills"]);
            }, focusRecordForm ? "A86" : "A50");
            return;
        }
        var data = deskRestoreDrillsCache;
        if (data == null)
        {
            body.Children.Add(DeskButton("تحديث سجل الاستعادة", () => { deskRestoreDrillsCache = null; MountDesk(); }, false, "sync"));
            return;
        }

        if (data["lockedReason"]?.ToString() is { Length: > 0 } lockReason)
            OpsBanner(body, "اختبار الاستعادة", "تسجيل نتيجة الاختبار لا يستبدل بيانات العمل الحالية.", isWarning: true);

        if (data["backupHealth"] is JsonObject bh)
        {
            var configured = bh["configured"]?.GetValue<bool>() == true;
            var healthy = bh["healthy"]?.GetValue<bool>();
            var alerts = (bh["alerts"] as JsonArray)?.Select(a => a?.ToString()).Where(s => !string.IsNullOrWhiteSpace(s)).ToArray() ?? [];
            var statusLabel = !configured ? "غير مهيأ في هذه البيئة" : healthy == true ? "سليم ومطابق" : "توجد تنبيهات";
            var summary = $"حالة النسخ الاحتياطي: {statusLabel}" +
                          (bh["manifestCreatedAt"] != null ? $" · آخر manifest: {bh["manifestCreatedAt"]}" : "") +
                          (bh["walCount"] != null ? $" · ملفات WAL: {bh["walCount"]}" : "") +
                          (alerts.Length > 0 ? $"\nتنبيهات: {string.Join(" | ", alerts)}" : "");
            body.Children.Add(DeskCard(Caption(summary, 14, configured && healthy == false ? Red : Ink, true)));
        }

        var drills = (data["drills"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        DeskTable(body, "تمارين الاستعادة الموثقة",
            "التاريخ|مرجع النسخة|البيئة|فحص الملفات|المصالحة|RPO|RTO|المنفذ",
            drills.Select(d => new[]
            {
                ValueOf(d, "recordedAt"), ValueOf(d, "backupRef"), ValueOf(d, "environment"),
                ValueOf(d, "filesStatus"), ValueOf(d, "reconciliationStatus"),
                ValueOf(d, "rpoMinutes"), ValueOf(d, "rtoSeconds"), ValueOf(d, "recordedBy")
            }));

        var form = new StackPanel();
        form.Children.Add(Caption("توثيق تمرين استعادة معزول", 17, Ink, true));
        var refBox = DeskInput("مرجع النسخة الاحتياطية", "");
        var envBox = DeskInput("بيئة الاختبار المعزولة", "staging-isolated");
        var filesCombo = OpsCombo("نتيجة فحص ملفات النسخة", [new("passed", "ناجح (passed)"), new("failed", "فاشل (failed)")]);
        var recCombo = OpsCombo("نتيجة المصالحة المحاسبية", [new("passed", "ناجح (passed)"), new("failed", "فاشل (failed)")]);
        var rpoBox = DeskInput("RPO بالدقائق (اختياري)", ""); rpoBox.FlowDirection = FlowDirection.LeftToRight;
        var rtoBox = DeskInput("RTO بالثواني (اختياري)", ""); rtoBox.FlowDirection = FlowDirection.LeftToRight;
        var shaBox = DeskInput("بصمة Manifest SHA-256 (64 خانة - اختياري)", ""); shaBox.FlowDirection = FlowDirection.LeftToRight;
        var notesBox = DeskInput("ملاحظات تمرين الاستعادة", "");
        notesBox.AcceptsReturn = true; notesBox.TextWrapping = TextWrapping.Wrap;

        form.Children.Add(Caption("مرجع النسخة الاحتياطية", 13, Muted, true)); form.Children.Add(refBox);
        form.Children.Add(Caption("البيئة المعزولة", 13, Muted, true)); form.Children.Add(envBox);
        form.Children.Add(Caption("فحص الملفات", 13, Muted, true)); form.Children.Add(filesCombo);
        form.Children.Add(Caption("المصالحة", 13, Muted, true)); form.Children.Add(recCombo);
        form.Children.Add(Caption("RPO (دقائق) / RTO (ثوانٍ) / SHA-256", 13, Muted, true));
        form.Children.Add(rpoBox); form.Children.Add(rtoBox); form.Children.Add(shaBox);
        form.Children.Add(Caption("الملاحظات التفصيلية", 13, Muted, true)); form.Children.Add(notesBox);

        var err = Caption("", 13, Red);
        form.Children.Add(err);
        var btns = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        btns.Children.Add(DeskButton("توثيق تمرين الاستعادة", () => _ = RecordDrillAsync(), true, "check"));
        btns.Children.Add(DeskButton("تشغيل استعادة حية (مقفل)", () => _ = TriggerLiveRestoreAsync(), false, "lock"));
        btns.Children.Add(DeskButton("تحديث السجل", () => { deskRestoreDrillsCache = null; MountDesk(); }, false, "sync"));
        form.Children.Add(btns);
        body.Children.Add(DeskCard(form));

        async Task RecordDrillAsync()
        {
            if (liveApi == null || liveGuard?.Capture() is not { } stamp) return;
            var backupRef = refBox.Text.Trim();
            var env = envBox.Text.Trim();
            var notes = notesBox.Text.Trim();
            if (backupRef == "" || env == "" || notes == "")
            { err.Text = "أدخل مرجع النسخة وبيئة الاختبار والملاحظات."; return; }
            var bodyObj = new JsonObject
            {
                ["action"] = "record_drill",
                ["backupRef"] = backupRef,
                ["environment"] = env,
                ["filesStatus"] = SelectedChoiceId(filesCombo) ?? "passed",
                ["reconciliationStatus"] = SelectedChoiceId(recCombo) ?? "passed",
                ["notes"] = notes
            };
            var rpoRaw = NormalizeOpsDigits(rpoBox.Text);
            if (rpoRaw != "")
            {
                if (!int.TryParse(rpoRaw, out var rpo) || rpo < 0) { err.Text = "قيمة RPO يجب أن تكون عددًا صحيحًا >= 0."; return; }
                bodyObj["rpoMinutes"] = rpo;
            }
            var rtoRaw = NormalizeOpsDigits(rtoBox.Text);
            if (rtoRaw != "")
            {
                if (!int.TryParse(rtoRaw, out var rto) || rto < 0) { err.Text = "قيمة RTO يجب أن تكون عددًا صحيحًا >= 0."; return; }
                bodyObj["rtoSeconds"] = rto;
            }
            var sha = shaBox.Text.Trim().ToLowerInvariant();
            if (sha != "")
            {
                if (!Regex.IsMatch(sha, @"^[a-f0-9]{64}$")) { err.Text = "بصمة SHA-256 يجب أن تكون 64 محرفًا ست عشريًا."; return; }
                bodyObj["manifestSha256"] = sha;
            }
            if (!ShowReferencePrompt(this, "توثيق تمرين الاستعادة", $"المرجع: {backupRef}\nالبيئة: {env}", "توثيق") || !liveGuard.IsCurrent(stamp)) return;
            try
            {
                await liveApi.SendJsonAsync(stamp.Session.Token, WriteIntent.New("POST", ["v1", "admin", "ops", "restore-drills"], bodyObj));
                if (!liveGuard.IsCurrent(stamp)) return;
                deskRestoreDrillsCache = await liveApi.GetJsonAsync(stamp.Session.Token, ["v1", "admin", "ops", "restore-drills"]);
                if (!liveGuard.IsCurrent(stamp)) return;
                pendingDeskOpsSuccess = $"تم توثيق تمرين الاستعادة «{backupRef}».";
                MountDesk();
            }
            catch (Exception ex)
            {
                if (!liveGuard.IsCurrent(stamp) || HandleOpsAuthFailure(ex, liveGuard, stamp)) return;
                err.Text = FormatOpsError(ex);
            }
        }

        async Task TriggerLiveRestoreAsync()
        {
            if (liveApi == null || liveGuard?.Capture() is not { } stamp) return;
            try
            {
                await liveApi.SendJsonAsync(stamp.Session.Token, WriteIntent.New("POST", ["v1", "admin", "ops", "restore-drills"], new JsonObject { ["action"] = "trigger_live_restore" }));
            }
            catch (Exception ex)
            {
                if (!liveGuard.IsCurrent(stamp) || HandleOpsAuthFailure(ex, liveGuard, stamp)) return;
                err.Text = FormatOpsError(ex);
            }
        }
    }

    void DeskScreenOpsPanel(Panel body, string screenId)
    {
        if (!deskScreenOpsCache.TryGetValue(screenId, out var meta))
        {
            if (deskScreenOpsPending.Add(screenId))
            {
                _ = LoadScreenOpsAsync(screenId);
            }
            return;
        }
        if (meta["unsupported"]?.GetValue<bool>() == true) return;
        if (meta["denied"]?.GetValue<bool>() == true)
        {
            OpsBanner(body, "صلاحية مقيّدة", meta["lockedReason"]?.ToString() ?? "لا تملك صلاحية الوصول إلى هذه الشاشة.", isWarning: true);
            return;
        }

        async Task LoadScreenOpsAsync(string screen)
        {
            if (liveApi == null || liveGuard?.Capture() is not { } stamp)
            {
                deskScreenOpsPending.Remove(screen);
                return;
            }
            var page = deskBody;
            try
            {
                var res = await liveApi.GetJsonAsync(stamp.Session.Token, ["v1", "admin", "ops", "screens", screen]);
                if (!liveGuard.IsCurrent(stamp)) return;
                deskScreenOpsCache[screen] = res;
                if (!deskRefreshFailed && page == deskBody && current == screen) MountDesk();
            }
            catch (ApiException ex) when (ex.Status is 403 or 404 or 405 or 501)
            {
                deskScreenOpsCache[screen] = ex.Status == 403
                    ? new JsonObject { ["denied"] = true, ["lockedReason"] = FormatOpsError(ex) }
                    : new JsonObject { ["unsupported"] = true };
                if (ex.Status == 403 && !deskRefreshFailed && page == deskBody && current == screen) MountDesk();
            }
            catch (Exception ex)
            {
                if (liveGuard.IsCurrent(stamp)) HandleOpsAuthFailure(ex, liveGuard, stamp);
            }
            finally { deskScreenOpsPending.Remove(screen); }
        }

        var lockReason = meta["lockedReason"]?.ToString();
        if (!string.IsNullOrWhiteSpace(lockReason))
        {
            var locked=meta["executable"]?.GetValue<bool>()==false;
            var title=locked ? "التنفيذ غير متاح" : "ملاحظة";
            var explanation=screenId switch
            {
                "A05" => "حفظ بيانات الطلب لا يحجز الصنف ولا يخصم مبلغًا من العميل.",
                "A07" => "لا يُضاف الطرد إلى رصيد المخزن حتى اعتماد الاستلام.",
                "A13" => "لا يُصدر حفظ البيانات اتفاقية موقّعة.",
                "A16" => "يمكنك مراجعة إثبات التسليم. لا يمكن تجاوز رمز التسليم هنا.",
                "A17" => "لا تتغير رسوم التوصيل أو المناطق المتاحة للطلب.",
                "A19" => "لا يُعتمد الاستبدال ولا تُحمّل أي جهة تكلفة.",
                "A25" => "لا يتم تحصيل الأموال أو تحويلها.",
                "A26" => "لا تُنشر الحملة ولا تُطبّق الخصومات على السلة.",
                "A27" => "لا تُرسل رسائل للعملاء عند حفظ القالب.",
                "A30" => "لا يصدر عقد توظيف معتمد.",
                "A33" => "لا تتغيّر شروط التسليم أو الضمان.",
                "A35" => "لا تُعتمد الحركة المالية ولا يتغيّر الرصيد.",
                "A38" => "لا يظهر الترتيب الجديد في المتجر عند حفظه.",
                "A45" => "لا تُسوّى الفروقات ولا تُرحّل للحسابات.",
                "A47" => "لا يصدر رمز هدية ولا يتغيّر أي رصيد.",
                "A49" => "لا ينفّذ المساعد تغييرات على البيانات.",
                "A51" => "لا تتغيّر حصة التاجر أو الفرع المكلّف بالطلب.",
                "A52" => "لا يُستبدل الصنف ولا يُلغى جزء من الطلب.",
                "A56" => "لا تُنشأ شحنة ولا يُرسل طلب للناقل.",
                "A58" => "راجع تفاصيل الجهاز. اعتماد نتيجة الفحص غير متاح.",
                "A64" => "راجع سياسة التوصيل لكل فرع. لا يمكن تغيير المسافات هنا.",
                "A66" => "لا تعاد القطعة للمخزون ولا يُصرف بديل.",
                "A67" => "لا تُضاف مكافآت إلى أرصدة العملاء.",
                "A68" => "لا يتم تفعيل القسيمة أو خصم قيمتها.",
                "A71" => "تظل الفترة المحاسبية مفتوحة حتى اعتماد الإقفال.",
                "A72" => "لا يُنفذ تحويل العملة ولا تُرحّل فروق الصرف.",
                "A73" => "لا يُضاف المبلغ إلى محفظة العميل.",
                "A76" => "يمكنك مراجعة الفاتورة. رد المبلغ غير متاح هنا.",
                "A80" => "لا تُصرف سلفة ولا تُخصم أقساط من الراتب.",
                "A81" => "لا تُعتمد الرواتب ولا تُصرف.",
                "A83" => "يتطلب البيع اتصالًا بمركز مقطوب. لا تتوفر مزامنة مبيعات دون اتصال.",
                "A84" => "لا يتم تفعيل اتصال بخدمة خارجية.",
                "A85" => "لا يتغير رصيد بطاقة الهدية.",
                _ => "راجع الخيارات المتاحة لحسابك في هذه الشاشة."
            };
            OpsBanner(body,title,explanation,isWarning:locked);
        }

        if (screenId == "A64")
        {
            if (meta["branches"] is JsonArray brArr && brArr.Count > 0)
            {
                var branches = brArr.OfType<JsonObject>().ToList();
                DeskTable(body, "سياسة التوصيل وحدود المسافة حسب الفرع",
                    "الفرع|التاجر|المطعم|التوصيل|COD|الحد الأقصى كم|موافقة العمليات",
                    branches.Select(b => new[]
                    {
                        ValueOf(b, "branchName"), ValueOf(b, "merchantName"),
                        b["isRestaurant"]?.GetValue<bool>() == true ? "نعم" : "لا",
                        ValueOf(b, "deliveryMode"), b["codEnabled"]?.GetValue<bool>() == true ? "مفعّل" : "موقوف",
                        ValueOf(b, "codMaxRoadKm"), b["operationsApproved"]?.GetValue<bool>() == true ? "نعم" : "لا"
                    }));
            }
            if (meta["verifiedDistances"] is JsonArray distArr && distArr.Count > 0)
            {
                var dists = distArr.OfType<JsonObject>().ToList();
                DeskTable(body, "المسافات المعتمدة بالمرجع",
                    "العنوان|الفرع|كم|مرجع الإثبات|وقت التحقق",
                    dists.Select(d => new[] { ValueOf(d, "addressId"), ValueOf(d, "branchId"), ValueOf(d, "roadKm"), ValueOf(d, "evidenceRef"), ValueOf(d, "verifiedAt") }));
            }
        }
        else if (screenId == "A58" && meta["items"] is JsonArray a58Arr)
        {
            var items = a58Arr.OfType<JsonObject>().ToList();
            DeskTable(body, "سجل فحص الأجهزة وخيارات الضمان",
                "المسودة|المنتج|العلامة|الموديل|الحالة|منشور|موافقات الضمان|التزامات الضمان",
                items.Select(x => new[]
                {
                    ValueOf(x, "submissionId"), ValueOf(x, "title"), ValueOf(x, "brand"), ValueOf(x, "model"),
                    ValueOf(x, "state"), x["published"]?.GetValue<bool>() == true ? "نعم" : "لا",
                    ValueOf(x, "warrantyApprovalsCount"), ValueOf(x, "warrantyCommitmentsCount")
                }));
        }
        else if (screenId == "A16" && meta["items"] is JsonArray a16Arr)
        {
            var items = a16Arr.OfType<JsonObject>().ToList();
            DeskTable(body, "سجل التسليمات وتحصيل الدفع عند الاستلام (للقراءة)",
                "الطلب|التاجر|الصنف|الدفع|المندوب|الاستلام|التسليم|COD مستحق|مُحصّل",
                items.Select(x => new[]
                {
                    ValueOf(x, "orderId"), ValueOf(x, "merchantName"), ValueOf(x, "skuName"), ValueOf(x, "paymentMethod"),
                    ValueOf(x, "courierLogin"), ValueOf(x, "pickedUpAt"), ValueOf(x, "deliveredAt"),
                    ValueOf(x, "codDueYer"), x["codCollected"]?.GetValue<bool>() == true ? "نعم" : "لا"
                }));
        }
        else if (screenId == "A76")
        {
            if (meta["onlineOrders"] is JsonArray onlineArr)
            {
                var orders = onlineArr.OfType<JsonObject>().ToList();
                DeskTable(body, "فواتير طلبات المنصة والردود المعلقة",
                    "الطلب|الصنف|السعر|المستحق|الدفع|ردود غير مخصصة",
                    orders.Select(o => new[] { ValueOf(o, "orderId"), ValueOf(o, "skuName"), ValueOf(o, "price"), ValueOf(o, "payable"), ValueOf(o, "paymentMethod"), ValueOf(o, "unallocatedRefunds") }));
            }
            if (meta["posSales"] is JsonArray posArr)
            {
                var sales = posArr.OfType<JsonObject>().ToList();
                DeskTable(body, "فواتير البيع الحضوري (POS)",
                    "المعرف|الفرع|الصنف|الكمية|سعر الوحدة|الإجمالي|الكاشير|الوردية|التاريخ",
                    sales.Select(s => new[] { ValueOf(s, "id"), ValueOf(s, "branchName"), ValueOf(s, "title"), ValueOf(s, "quantity"), ValueOf(s, "unitAmount"), ValueOf(s, "total"), ValueOf(s, "cashier"), ValueOf(s, "cashShift"), ValueOf(s, "createdAt") }));
            }
        }
    }
}

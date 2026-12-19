using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    readonly Dictionary<string, string> desktopTabs = new();
    readonly Dictionary<string, string> desktopQueries = new();
    readonly Dictionary<string, (int Column, string Value)> desktopFilters = new();
    readonly Dictionary<string, int> desktopPages = new();
    const int DesktopPageSize = 8;

    bool HandleDesktopAction(JsonElement node)
    {
        var label = Text(node, "label");
        if (Text(node, "behavior") == "route") return false;
        if (label.Contains("طباعة") || label.Contains("PDF"))
        {
            try {PrintDesktopPage();}
            catch(System.Printing.PrintSystemException) {DesktopDetails("الطباعة","تعذر الوصول إلى الطابعة المحددة.");}
            return true;
        }
        if (label.Contains("تصدير"))
        {
            ExportDesktopPage(label);
            return true;
        }
        if (label is "السابق" or "التالي")
        {
            var page = desktopPages.GetValueOrDefault(current);
            desktopPages[current] = label == "التالي" ? page + 1 : Math.Max(0, page - 1);
            ApplyDesktopFilters();
            return true;
        }
        if (Text(node, "kind") == "tab")
        {
            desktopTabs[current] = label;
            desktopPages[current] = 0;
            ApplyDesktopFilters();
            if (!referenceTabSelections.ContainsKey(current)) Navigate(current, false);
            return true;
        }
        if (label is "اليوم" or "الفترة" or "الوقت")
        {
            DesktopPick(label, new[] { "اليوم", "آخر سبعة أيام", "هذا الشهر", "كل الفترات" }, choice =>
            {
                edits[$"{current}:{Number(node, "id")}"] = choice;
                Navigate(current, false);
                activity.Text = $"تم تطبيق الفترة: {choice}";
            });
            return true;
        }
        if (activeTables.Count > 0 && (Text(node, "behavior") == "choice" || Text(node, "behavior") == "inspect") &&
            ReferenceChoiceOptions(label) is { } options)
        {
            var table = activeTables[0];
            var index = ResolveFilterColumn(table, label);
            DesktopPick(label, options, choice =>
            {
                if (choice == "الكل") desktopFilters.Remove(current);
                else desktopFilters[current] = (index, choice);
                desktopPages[current] = 0;
                ApplyDesktopFilters();
                activity.Text = choice == "الكل" ? "تم مسح التصفية." : $"تصفية حسب {label}: {choice}";
            });
            return true;
        }
        return false;
    }

    void ApplyDesktopFilters()
    {
        var query = desktopQueries.GetValueOrDefault(current, "");
        foreach (var table in activeTables)
        {
            IEnumerable<ReferenceRow> rows = table.All;
            if (!string.IsNullOrWhiteSpace(query))
                rows = rows.Where(r => r.Cells.Any(v => v.Contains(query, StringComparison.OrdinalIgnoreCase)));
            if (desktopFilters.TryGetValue(current, out var filter))
                rows = rows.Where(r => (r.Cells.ElementAtOrDefault(filter.Column) ?? "")
                    .Contains(filter.Value, StringComparison.OrdinalIgnoreCase));
            if (desktopTabs.TryGetValue(current, out var tab))
            {
                rows = FilterRowsByTab(table, tab, rows);
            }
#if !ADMIN
            if(merchantFilters.TryGetValue(current,out var merchantFilter))
                rows=rows.Where(r=>r.Cells.ElementAtOrDefault(merchantFilter.Column)?.Contains(merchantFilter.Value,StringComparison.OrdinalIgnoreCase)==true);
            if(current=="M17" && labelAvailableOnly)
                rows=rows.Where(r=>{var item=SaleRow(r);return item.Available>sold.GetValueOrDefault(item);});
#endif
            var result = rows.ToList();
            var last = Math.Max(0, (result.Count - 1) / DesktopPageSize);
            var page = Math.Clamp(desktopPages.GetValueOrDefault(current), 0, last);
            desktopPages[current] = page;
            table.Visible.Clear();
            foreach (var row in result.Skip(page * DesktopPageSize).Take(DesktopPageSize))
                table.Visible.Add(row);
            var start = page * DesktopPageSize;
            table.PageSummary = result.Count == 0 ? "0 سجل" :
                $"{start + 1}–{start + table.Visible.Count} من {result.Count} سجلًا";
            if (table.PageLabel != null) table.PageLabel.Text = table.PageSummary;
            table.FilteredCount=result.Count;
            table.AfterFilter?.Invoke();
        }
        UpdateEmptyBanners();
    }

    static IEnumerable<ReferenceRow> FilterRowsByTab(TableState table, string tab, IEnumerable<ReferenceRow> rows)
    {
        switch (tab)
        {
            case "كل الطلبات" or "الكل" or "التجميع" when table.Columns.Contains("رقم الطلب"):
            case "كل الطلبات" or "الكل" or "كل الشحنات" or "دفتر اليومية" or "دليل الحسابات" or
                 "الموظفون" or "الحضور" or "الإجازات" or "الرواتب" or "السلف" or
                 "الأرصدة" or "كشف الحركة" or "الحصص المدفوعة" or "الحركات" or "الجرد" or
                 "مطابقة التحصيل" or "التذاكر المفتوحة" or "طلبات المتجر":
                return tab == "التجميع"
                    ? rows.Where(r => r.Cells.Any(c => c.Contains("تجميع")))
                    : rows;
            case "قيد التجهيز":
                return rows.Where(r => r.Cells.Any(c => c.Contains("تجهيز") || c.Contains("مخزن")));
            case "مع المندوب":
                return rows.Where(r => r.Cells.Any(c => c.Contains("مندوب")));
            case "تم الشحن":
                return rows.Where(r => r.Cells.Any(c => c.Contains("تم الشحن")));
            case "مكتملة" or "جاهزة":
                return rows.Where(r => r.Cells.Any(c => c.Contains("تم التسليم") || c.Contains("مكتمل") || c.Contains("جاهز")));
            case "استثناءات":
                return rows.Where(r => r.Cells.Any(c => c.Contains("بانتظار") || c.Contains("تعذر") || c.Contains("انتظار") || c.Contains("استثناء") || c.Contains("LOCAL-")));
            case "مخزون مقطوب":
                return rows.Where(r => r.Cells.Any(c => c.Contains("مخزون مقطوب")));
            case "العملاء":
                return rows.Where(r => r.Cells.Any(c => c == "عميل"));
            case "الموردون":
                return rows.Where(r => r.Cells.Any(c => c == "مورد"));
            case "الحسابات الموقوفة":
                return rows.Where(r => r.Cells.Any(c => c.Contains("موقوف")));
            case "توصيل صنعاء":
                return rows.Where(r => r.Cells.Any(c => c.Contains("العميل")));
            case "شحن المحافظات":
                return rows.Where(r => r.Cells.Any(c => c.Contains("الشركة")));
            case "أعطال الدفع":
                return rows.Where(r => r.Cells.Any(c => c.Contains("دفع")));
            case "طلبات الاستبدال":
                return rows.Where(r => r.Cells.Any(c => c.Contains("عيب") || c.Contains("استبدال")));
            case "المغلقة":
                return rows.Where(r => r.Cells.Any(c => c.Contains("مغلق")));
            case "الأرصدة المعلقة" or "المعلّق":
                return rows.Where(r => r.Cells.Any(c => c.Contains("معلق") || c.Contains("مراجعة") || c.Contains("معالجة")));
            case "الأرصدة المتاحة" or "المتاح":
                return rows.Where(r => r.Cells.Any(c => c.Contains("متاح") || c.Contains("محول")));
            case "طلبات السحب":
                return rows.Where(r => r.Cells.Any(c => c.Contains("WD-") || c.Contains("سحب") || c == "YER"));
            case "المصارفة":
                return rows.Where(r => r.Cells.Any(c => c.Contains("FX-") || c == "USD" || c.Contains("مصارفة")));
            case "قبض":
                return rows.Where(r => r.Cells.Any(c => c.Contains("تحصيل") || c.Contains("قبض")));
            case "صرف":
                return rows.Where(r => r.Cells.Any(c => c.Contains("سحب") || c.Contains("صرف")));
            case "تحويل":
                return rows.Where(r => r.Cells.Any(c => c.Contains("إتاحة") || c.Contains("تحويل")));
            case "العروض":
                return rows.Where(r => r.Cells.Any(c => c.Contains("عرض")));
            case "الكوبونات":
                return rows.Where(r => r.Cells.Any(c => c.Contains("كوبون")));
            case "السلة المشتركة":
                return rows.Where(r => r.Cells.Any(c => c.Contains("إحالة") || c.Contains("سلتك")));
            case "البنرات":
                return rows.Where(r => r.Cells.Any(c => c.Contains("بنر")));
            case "فواتير البيع":
                return rows.Where(r => r.Cells.Any(c => c.Contains("مرحّلة")));
            case "المشتريات":
                return rows.Where(r => r.Cells.Any(c => c.Contains("PU-")));
            case "الأوامر":
                return rows.Where(r => r.Cells.Any(c => c.Contains("مسودة") || c.Contains("استلام")));
            case "فروقات":
                return rows.Where(r => r.Cells.Any(c => c.Contains("تحصيل") || c.Contains("نتيجة")));
            case "مشكلات جهة الدفع":
                return rows.Where(r => r.Cells.Any(c => c.Contains("انتظار")));
            case "قرارات التسوية":
                return rows.Where(r => r.Cells.Any(c => c.Contains("مراجعة")));
            default:
                return rows;
        }
    }

    void DesktopPick(string title, IEnumerable<string> options, Action<string> selected)
    {
        var items = new ListBox { ItemsSource = options.Distinct().ToArray(), Margin = new Thickness(14) };
        var dialog = new Window
        {
            Owner = this, Title = title, Content = items, Width = 390, Height = 340,
            FontFamily = arabic, FlowDirection = FlowDirection.RightToLeft,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        items.SelectionChanged += (_, _) =>
        {
            if (items.SelectedItem is not string value) return;
            dialog.Close();
            selected(value);
        };
        ShowReferenceDialog(dialog);
    }

    void DesktopDetails(string title, string text)
    {
        var content = new TextBox
        {
            Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            BorderThickness = new Thickness(0), Padding = new Thickness(20),
            FlowDirection = FlowDirection.RightToLeft, FontFamily = arabic
        };
        ShowReferenceDialog(new Window
        {
            Owner = this, Title = title, Content = content, Width = 640, Height = 500,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        });
    }

    Dictionary<string, string> DesktopValues()
    {
        var page = screens.Single(s => Text(s, "id") == current);
        return page.GetProperty("layers").EnumerateArray()
            .Where(n => Text(n, "kind") == "field" && n.GetProperty("box")[1].GetDouble() >= 80)
            .Where(n => !IsSensitiveLabel(Text(n, "fieldLabel")) && !Text(n, "label").Contains("ابحث"))
            .GroupBy(n => Text(n, "fieldLabel"))
            .Where(g => g.Key != "")
            .ToDictionary(g => g.Key, g => edits.GetValueOrDefault(
                $"{current}:{Number(g.First(), "id")}", Text(g.First(), "label")));
    }

    static bool IsSensitiveLabel(string label) =>
        new[] { "مرور", "مفتاح", "API", "بيانات الاعتماد", "رمز التحقق" }.Any(label.Contains);

    static bool TryDesktopAmount(string value, out decimal amount)
    {
        var normalized = string.Concat(value.Trim().Select(c =>
            c >= '٠' && c <= '٩' ? (char)('0' + c - '٠') : c))
            .Replace("٬", "").Replace(",", "").Replace("٫", ".");
        normalized = Regex.Replace(normalized, @"\s*(ر\.ي|ريال يمني|YER|USD|SAR|دولار|ريال سعودي)\s*$", "");
        return decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount)
            && amount > 0;
    }

    void DesktopEdit(string title, IReadOnlyDictionary<string, string> fields,
        Action<Dictionary<string, string>> save, Func<Dictionary<string, string>, string?>? validate = null)
    {
        var body = new StackPanel { Margin = new Thickness(20), FlowDirection = FlowDirection.RightToLeft };
        var editors = new Dictionary<string, TextBox>();
        body.Children.Add(new TextBlock { Text = "تغييرات تجربة محلية", Foreground = ColorBrush("#626774") });
        foreach (var pair in fields)
        {
            if (IsSensitiveLabel(pair.Key)) continue;
            body.Children.Add(new TextBlock { Text = pair.Key, Margin = new Thickness(0, 10, 0, 3) });
            var editor = new TextBox
            {
                Text = pair.Value, Padding = new Thickness(8), MaxLength = 4000,
                AcceptsReturn = pair.Key.Contains("وصف") || pair.Key.Contains("سبب"),
                TextWrapping = TextWrapping.Wrap
            };
            body.Children.Add(editor);
            editors[pair.Key] = editor;
        }
        var error = new TextBlock { Foreground = ColorBrush("#ab142a"), TextWrapping = TextWrapping.Wrap };
        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 12) };
        var confirm = new Button { Content = "معاينة", Padding = new Thickness(14), Background = ColorBrush("#e60022"), Foreground = Brushes.White };
        var cancel = new Button { Content = "إلغاء", Padding = new Thickness(14), Margin = new Thickness(8, 0, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(confirm); buttons.Children.Add(cancel);
        body.Children.Add(error); body.Children.Add(summary); body.Children.Add(buttons);
        var dialog = new Window
        {
            Owner = this, Title = title, Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            Width = 550, Height = 620, FontFamily = arabic,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        cancel.Click += (_, _) => dialog.Close();
        var preview = false;
        foreach (var editor in editors.Values)
            editor.TextChanged += (_, _) => { preview = false; summary.Text = ""; confirm.Content = "معاينة"; };
        confirm.Click += (_, _) =>
        {
            var values = editors.ToDictionary(p => p.Key, p => p.Value.Text.Trim());
            var failure = validate?.Invoke(values);
            if (failure != null) { error.Text = failure; return; }
            if (!values.Values.Any(v => v != "")) { error.Text = "أدخل البيانات المطلوبة."; return; }
            error.Text = "";
            if (!preview)
            {
                summary.Text = string.Join("\n", values.Select(p => p.Key + " · " + p.Value));
                confirm.Content = "تأكيد الحفظ المحلي"; preview = true; return;
            }
            save(values); dialog.Close();
        };
        ShowReferenceDialog(dialog);
    }

    Rect DesktopUploadBounds(JsonElement node)
    {
        var textBounds=Bounds(node.GetProperty("box"));
        var center=new Point(textBounds.X+textBounds.Width/2,textBounds.Y+textBounds.Height/2);
        return screens.Single(s=>Text(s,"id")==current).GetProperty("layers").EnumerateArray()
            .Where(n=>Text(n,"type")=="rect")
            .Select(n=>Bounds(n.GetProperty("box")))
            .Where(b=>b.Contains(center) && b.Width>100 && b.Height>=35)
            .OrderBy(b=>b.Width*b.Height).FirstOrDefault(new Rect(textBounds.X,textBounds.Y-6,Math.Max(100,textBounds.Width),36));
    }

    void OpenReferenceRow(TableState table, ReferenceRow row)
    {
        selectedReferenceRow = row;
        selectedReferenceColumns = table.Columns;
        selectedReferenceOrigin = current;
        DesktopDetails("تفاصيل السجل", string.Join("\n", table.Columns.Zip(row.Cells, (key, value) => key + " · " + value)));
    }
}

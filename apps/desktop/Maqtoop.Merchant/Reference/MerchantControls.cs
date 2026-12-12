using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    sealed record SaleItem(string Name, string Batch, int Available, decimal Price);
    readonly Dictionary<SaleItem, int> cart = new();
    readonly Dictionary<SaleItem, int> sold = new();
    readonly Dictionary<string, (int Column, string Value)> merchantFilters = new();
    bool cartInitialized;
    bool labelAvailableOnly;

    JsonElement MerchantScreen(string id) => screens.Single(s => Text(s,"id") == id);
    static bool Disabled(JsonElement node) => node.TryGetProperty("disabled",out var flag) && flag.GetBoolean();
    IEnumerable<JsonElement> MerchantFields(string page) =>
        MerchantScreen(page).GetProperty("layers").EnumerateArray()
            .Where(n => Text(n,"kind") == "field" && n.GetProperty("box")[1].GetDouble() >= 80);

    string FieldValue(JsonElement node, string page) =>
        edits.GetValueOrDefault($"{page}:{Number(node,"id")}", liveMode && !IsSearchField(node) ? "" : Text(node,"label"));

    Dictionary<string,string> MerchantValues() => MerchantFields(current)
        .Where(n => !Disabled(n) && Text(n,"fieldLabel") != "بيانات الاعتماد")
        .GroupBy(n => Text(n,"fieldLabel")).ToDictionary(g => g.Key,g => FieldValue(g.First(),current));

    FrameworkElement? CreateMerchantInput(JsonElement node)
    {
        var controls = MerchantScreen(current).GetProperty("merchantControls");
        var field = controls.GetProperty("fields").EnumerateArray()
            .FirstOrDefault(f => Number(f,"id") == Number(node,"id"));
        if(field.ValueKind == JsonValueKind.Undefined) return null;
        var label = Text(field,"label");
        var key = $"{current}:{Number(node,"id")}";
        var value = FieldValue(node,current);
        Control input;
        if (liveMode && current == "M37" && label is "القسم" or "لون المتغير")
        {
            var options = label == "القسم" ? new[] { "جوال جديد" } : ProductColors;
            var combo = new ComboBox { ItemsSource = options, IsEditable = label == "لون المتغير",
                IsTextSearchEnabled = false, Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0) };
            if (combo.IsEditable)
            {
                combo.Text = value;
                combo.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((_, args) =>
                {
                    if (args.OriginalSource is TextBox entry) edits[key] = entry.Text;
                }));
            }
            else combo.SelectedItem = value;
            combo.SelectionChanged += (_, _) => edits[key] = combo.SelectedItem?.ToString() ?? combo.Text;
            input = combo;
        }
        else if (liveMode && current == "M37" && label is "عملة البيع" or "الفرع")
        {
            input = new TextBox { Text = value, IsReadOnly = true, BorderThickness = new Thickness(0),
                Padding = new Thickness(7, 0, 22, 0), Background = System.Windows.Media.Brushes.Transparent,
                VerticalContentAlignment = VerticalAlignment.Center };
        }
        else if(label == "بيانات الاعتماد" || label.Contains("مرور"))
        {
            input = new PasswordBox {MaxLength=256, PasswordChar='●', Padding=new Thickness(6,2,6,2), BorderThickness=new Thickness(0), Background=System.Windows.Media.Brushes.White, VerticalContentAlignment=VerticalAlignment.Center, ToolTip=liveMode?"أدخل كلمة المرور":"بيانات الاعتماد تُضبط عند ربط الخادم"};
            input.IsEnabled = liveMode && current == "M01";
        }
        else if(Text(field,"kind")=="select" && MerchantOptions(label) is { } options)
        {
            var items = string.IsNullOrWhiteSpace(value) ? options : new[]{value}.Concat(options).Distinct().ToArray();
            var combo = new ComboBox {ItemsSource=items,SelectedItem=string.IsNullOrWhiteSpace(value)?null:value};
            combo.SelectionChanged += (_,_) => edits[key] = combo.SelectedItem?.ToString() ?? "";
            input = combo;
        }
        else
        {
            var multiline = Text(field,"kind") == "multiline" || label == "الوصف";
            var text = new TextBox {Text=value,MaxLength=4000,AcceptsReturn=multiline,
                TextWrapping=multiline?TextWrapping.Wrap:TextWrapping.NoWrap,Padding=new Thickness(6,1,6,1),
                VerticalContentAlignment=multiline?VerticalAlignment.Top:VerticalAlignment.Center,
                BorderThickness=new Thickness(0),Background=System.Windows.Media.Brushes.Transparent};
            text.TextChanged += (_,_) => {
                edits[key] = text.Text;
                if(current=="M39" && label=="المبلغ")
                {
                    var totalText = TryDesktopAmount(text.Text,out var amt) ? ArabicQuantity(amt+300)+" ر.ي" : "—";
                    var totalBox = canvas.Children.OfType<TextBox>().FirstOrDefault(t=>AutomationProperties.GetName(t)=="إجمالي الخصم");
                    if(totalBox!=null)totalBox.Text=totalText;
                }
            };
            input = text;
        }
        input.FontFamily=arabic;input.FontSize=10;input.FlowDirection=FlowDirection.RightToLeft;
        if((!liveMode || current!="M01") && (Disabled(node) || label is "الرسوم" or "إجمالي الخصم")) input.IsEnabled=false;
        AutomationProperties.SetName(input,label);
        if (liveMode && current == "M37" && input is TextBox editable && !editable.IsReadOnly)
        {
            var hint = label switch
            {
                "الاسم" => "أدخل اسم المنتج",
                "سعر التاجر" => "سعر التاجر",
                "لون المتغير" => "لون المتغير",
                "الوصف" => "أدخل وصف المنتج هنا بالتفصيل...",
                _ => ""
            };
            if (hint.Length > 0)
            {
                editable.Padding = new Thickness(7, 0, 23, 0);
                editable.VerticalScrollBarVisibility = label == "الوصف" ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden;
                var watermark = new TextBlock
                {
                    Text = hint, FontFamily = arabic, FontSize = 10, Foreground = ColorBrush("#68778B"),
                    IsHitTestVisible = false, TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(23, 0, 7, 0), FlowDirection = FlowDirection.RightToLeft,
                    VerticalAlignment = label == "الوصف" ? VerticalAlignment.Top : VerticalAlignment.Center
                };
                void UpdateHint() => watermark.Visibility = !editable.IsKeyboardFocusWithin && editable.Text.Length == 0
                    ? Visibility.Visible : Visibility.Collapsed;
                editable.TextChanged += (_, _) => UpdateHint();
                editable.IsKeyboardFocusWithinChanged += (_, _) => UpdateHint();
                UpdateHint();
                var fieldWithHint = new Grid();
                fieldWithHint.Children.Add(editable);
                fieldWithHint.Children.Add(watermark);
                return fieldWithHint;
            }
        }
        return input;
    }

    static string[]? MerchantOptions(string label) => label switch
    {
        "عملة البيع" => ["ريال يمني","دولار","ريال سعودي"],
        "الفرع" or "من مخزن" or "إلى مخزن" => ["حدة","السبعين"],
        "الفرع والمخزن" => ["حدة / المخزن الرئيسي","السبعين / مخزن الفرع"],
        "الجهة" => ["الكريمي"],
        _ => null
    };

    void RestoreMerchantFilters()
    {
        // Only search boxes qualify. Form values never filter the table.
        var search = MerchantScreen(current).GetProperty("layers").EnumerateArray()
            .Where(n => Text(n,"kind")=="field" && (NumberFromBox(n,1)<80 || Text(n,"label").Contains("ابحث") || Text(n,"label")=="رقم الحركة أو الفاتورة"))
            .Select(n => edits.GetValueOrDefault($"{current}:{Number(n,"id")}",""))
            .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
        var query=search?.Trim();
        desktopQueries[current]=query??"";
        refreshDashboardSearch?.Invoke();
        foreach(var table in activeTables)
        {
            if(current!="M17")continue;
            foreach(var row in table.All)
            {
                var item=SaleRow(row);
                var remaining=item.Available-sold.GetValueOrDefault(item);
                if(remaining<item.Available)row.CellOverrides[2]=ArabicQuantity(remaining);
            }
        }
        ApplyDesktopFilters();
    }

    static double NumberFromBox(JsonElement node,int index) => node.GetProperty("box")[index].GetDouble();

    void OpenMerchantRow(TableState table, ReferenceRow row)
    {
        if(current=="M20")
        {
            OpenProduct(row);
            return;
        }
        if (localDemoMode && current == "M17" && table.All.IndexOf(row) is var saleIndex &&
            saleIndex >= 0 && saleIndex < liveMerchantPos.Count)
        {
            ShowLocalInvoice(liveMerchantPos[saleIndex]);
            return;
        }
        var details = string.Join("\n", table.Columns.Zip(row.Cells,(column,value) => column+" · "+value));
        MerchantNotice("تفاصيل السجل",details);
    }

    ReferenceRow? editingProduct;
    string? merchantProductAsset;
    void OpenProduct(ReferenceRow? row)
    {
        editingProduct=row;
        merchantImage=null;
        merchantProductAsset=null;
        foreach(var field in MerchantFields("M37")) edits.Remove($"M37:{Number(field,"id")}");
        if(row!=null)
        {
            SetMerchantField("M37","الاسم",row.Cells[0]);
            SetMerchantField("M37","سعر التاجر",row.Cells[2]);
            SetMerchantField("M37","عملة البيع",row.Cells[2].Contains("USD")?"دولار":"ريال يمني");
            var name=row.Cells[0];
            if(name.Contains("حقيبة"))
            {
                SetMerchantField("M37","القسم","حقائب وإكسسوارات");
                SetMerchantField("M37","لون المتغير","أسود");
                SetMerchantField("M37","الفرع","حدة");
                SetMerchantField("M37","الوصف",$"{name} ({row.Cells[1]}) · المتاح {row.Cells[4]} قطعة.");
                merchantProductAsset="media/dabae48c53484ad56e14.png";
            }
            else if(name.Contains("حذاء"))
            {
                SetMerchantField("M37","القسم","أحذية");
                SetMerchantField("M37","لون المتغير","رمادي");
                SetMerchantField("M37","الفرع","السبعين");
                SetMerchantField("M37","الوصف",$"{name} ({row.Cells[1]}) · المتاح {row.Cells[4]} قطعة.");
                merchantProductAsset="media/de32f439d4517ad7ee5a.png";
            }
            else if(name != "مصباح قابل للحمل")
            {
                SetMerchantField("M37","القسم","عروض التاجر");
                SetMerchantField("M37","لون المتغير","قياسي");
                SetMerchantField("M37","الفرع","حدة");
                SetMerchantField("M37","الوصف",$"{name} ({row.Cells[1]}) · السعر {row.Cells[2]}.");
            }
        }
        else foreach(var field in MerchantFields("M37")) SetMerchantField("M37",Text(field,"fieldLabel"),"");
        Navigate("M37");
    }

    void SetMerchantField(string page,string label,string value)
    {
        var field=MerchantFields(page).FirstOrDefault(n => Text(n,"fieldLabel")==label);
        if(field.ValueKind!=JsonValueKind.Undefined)edits[$"{page}:{Number(field,"id")}"]=value;
    }

    void InsertMerchantRow(string page, params string[] cells)
    {
        BeginReferenceScreen(MerchantScreen(page));
        var table=activeTables.First();
        if(cells.Length!=table.Columns.Length) throw new InvalidOperationException("Merchant row shape mismatch");
        table.All.Insert(0,new ReferenceRow {Cells=cells.ToList()});
        Navigate(page);
    }

    bool HandleMerchantAction(JsonElement node)
    {
        var label=Text(node,"label");
        var target=Text(node,"target");
        switch((current,label))
        {
            case ("M17","أضف إلى الفاتورة"):
                if(selectedReferenceOrigin==current && selectedReferenceRow is { } selection) AddSaleItem(selection);
                return true;
            case ("M17","زيادة الكمية"): ChangeSaleQuantity(1); return true;
            case ("M17","إنقاص الكمية"): ChangeSaleQuantity(-1); return true;
            case ("M17","إتمام البيع النقدي"): FinishMerchantSale(); return true;
            case ("M17","كشف الفواتير"): Navigate("M24"); return true;
            case ("M17","تعليق الفاتورة"): SuspendSale(); return true;
            case ("M20","منتج جديد"): OpenProduct(null); return true;
            case ("M37","حفظ مسودة"): SaveMerchantProduct(false); return true;
            case ("M37","إرسال للمراجعة"): SaveMerchantProduct(true); return true;
            case ("M19","حفظ الدفعة"): SaveMerchantBatch(); return true;
            case ("M39","تأكيد طلب السحب"): PreviewWithdrawal(); return true;
            case ("M38","إرسال فرق الجرد"): PreviewInventory(false); return true;
            case ("M38","معاينة التحويل"): PreviewInventory(true); return true;
            case ("M38","عرض سجل الجرد"): ShowJournal(); return true;
            case ("M31","جاهز للاستلام"):
                var order=activeTables.First().Grid?.SelectedItem as ReferenceRow ?? activeTables.First().All.First();
                if(ConfirmMerchant("جاهز للاستلام",order.Cells[0]+" · تحديث حالة التجهيز في هذه الجلسة"))
                {order.Cells[5]="جاهز للاستلام";Navigate(current,false);}
                return true;
            case ("M31","سجل التسليم"): Navigate("M32"); return true;
            case ("M33","حفظ الإعدادات"): PreviewSettings(); return true;
            case ("M37","أرفق الأصل"): PickProductImage(); return true;
            case ("M37","الصور والوصف"): FocusMerchantControl("الوصف"); return true;
            case ("M37","البيانات الأساسية"): FocusMerchantControl("الاسم"); return true;
            case ("M37","المتغيرات والدفعات"): FocusMerchantControl("لون المتغير"); return true;
            case ("M37","المراجعة"): SaveMerchantProduct(true); return true;
            case ("M33","اختبار الربط"):
            case ("M32","أعد فحص الاتصال"):
                MerchantNotice(label,"فحص الاتصال متاح بعد ربط التطبيق بخادم مقطوب.");return true;
            case ("M37","اقتراح وصف"):
            case ("M37","ولّد خيارًا"):
                MerchantNotice(label,"مساعد المحتوى متاح عند تفعيل خدمة المحتوى من خادم مقطوب.");return true;
            case ("M21","اعتماد الصفوف السليمة"): PreviewImport();return true;
            case ("M29","إضافة فرع"): AddMerchantBranch();return true;
            case ("M29","إضافة موظف"): AddMerchantEmployee();return true;
        }
        if(target!="" && target!=current)return false;
        if(label is "السابق" or "التالي")
        {
            MerchantNotice("الصفحات","هذه الصفحة تعرض كل السجلات المتاحة في بيانات التجربة.");return true;
        }
        if(label is "الفترة" or "من / إلى")
        {
            PromptMerchantChoice(label,["اليوم","آخر سبعة أيام","هذا الشهر","كل الفترات"],value=>
            {
                edits[$"{current}:{Number(node,"id")}"]=value;Navigate(current,false);
            });
            return true;
        }
        if(label is "كل الفئات" or "قناة البيع")
        {
            var opts=label=="كل الفئات"
                ?new[]{"الكل","حقيبة","بن","مصباح","حذاء","إكسسوار"}
                :new[]{"الكل","نقطة البيع","طلبات مقطوب"};
            PromptMerchantChoice(label,opts,value=>
            {
                if(value=="الكل")merchantFilters.Remove(current);
                else merchantFilters[current]=(0,value=="طلبات مقطوب"?"MQ":value=="نقطة البيع"?"PS":value);
                RestoreMerchantFilters();
            });
            return true;
        }
        if(TryMerchantFilter(label))return true;
        if(selectedReferenceOrigin==current && selectedReferenceRow is { } row && activeTables.FirstOrDefault(t=>t.All.Contains(row)) is { } state &&
            Text(node,"behavior")=="inspect" && row.Actions.Any(a=>a.Id==Number(node,"id")))
        {OpenMerchantRow(state,row);return true;}
        if(Text(node,"behavior")=="export")return false;
        if(label is "تغيير الفرع" or "الفرع")
        {
            PromptMerchantChoice(label,["حدة","السبعين"],choice =>
            {
                edits[$"{current}:{Number(node,"id")}"]=choice;Navigate(current,false);
            });
            return true;
        }
        if(Text(node,"behavior") is "inspect" or "choice" && target=="")
        {
            var values=DesktopValues();
            var details=SelectedDesktopRecord();
            if(values.Count>0)details=string.Join("\n",values.Select(p=>p.Key+" · "+p.Value));
            DesktopDetails(label,details);
            return true;
        }
        return false;
    }

    bool TryMerchantFilter(string label)
    {
        if(activeTables.FirstOrDefault() is not { } table)return false;
        var column = label switch
        {
            "كل الفروع" => Array.FindIndex(table.Columns,c=>c.Contains("الفرع")),
            "كل الحالات" or "حالة النشر" => Array.IndexOf(table.Columns,"الحالة"),
            "العملة" => Array.IndexOf(table.Columns,"العملة"),
            "نوع السند" or "سندات القبض والصرف" => Array.IndexOf(table.Columns,"النوع"),
            "كشف الحركة" or "الحصص المدفوعة" or "الأصناف المتاحة" => -2,
            "قيد التجهيز" or "جاهزة" or "المعلّق" or "المتاح" => -3,
            _ => -1
        };
        if(column==-1)return false;
        if(column==-2)merchantFilters.Remove(current);
        if(label=="الأصناف المتاحة"){labelAvailableOnly=!labelAvailableOnly;RestoreMerchantFilters();return true;}
        else if(column==-3)
        {
            var state=Array.FindIndex(table.Columns,c=>c is "الحالة" or "النوع");
            if(state<0)return false;
            merchantFilters[current]=(state,label switch {"جاهزة"=>"جاهز","المتاح"=>"إتاحة","المعلّق"=>"معلق",_=>label});
        }
        else if(column>=0)
        {
            PromptMerchantChoice(label,new[]{"الكل"}.Concat(table.All.Select(r=>r.Cells[column])).Distinct(),value=>
            {
                if(value=="الكل")merchantFilters.Remove(current);
                else merchantFilters[current]=(column,value);
                RestoreMerchantFilters();
            });
        }

        RestoreMerchantFilters();
        return true;
    }

    void PromptMerchantChoice(string title,IEnumerable<string> options,Action<string> apply)
    {
        var list=new ListBox {ItemsSource=options.ToArray(),Margin=new Thickness(12)};
        var dialog=new Window {Owner=this,Title=title,Content=list,Width=340,Height=260,
            FontFamily=arabic,FlowDirection=FlowDirection.RightToLeft,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        list.SelectionChanged+=(_,_)=>{if(list.SelectedItem is string value){dialog.Close();apply(value);}};
        ShowReferenceDialog(dialog);
    }

    void MerchantNotice(string title,string details) => ShowReferencePrompt(this,title,details);
    bool ConfirmMerchant(string title,string details) =>
        ShowReferencePrompt(this,title+" · معاينة محلية",details,"تأكيد");
    static string ArabicQuantity(decimal value) => string.Concat(value.ToString("#,0.##",CultureInfo.InvariantCulture)
        .Select(c=>c is >= '0' and <= '9'?(char)('٠'+c-'0'):c==','?'٬':c=='.'?'٫':c));

    static string Amount(decimal amount) => amount.ToString("0.##",CultureInfo.InvariantCulture);
}

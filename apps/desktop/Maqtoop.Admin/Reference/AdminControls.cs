using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    readonly ObservableCollection<string> internalTrialMessages = new();
    readonly string[][] sectionGroups = {
        new[]{"A03","A04","A05","A34"},new[]{"A06","A07"},new[]{"A08","A09","A10"},
        new[]{"A11","A12","A13"},new[]{"A15","A16","A17"},new[]{"A18","A19","A33"},
        new[]{"A20","A21","A22","A23","A24","A25","A35","A45"},new[]{"A26","A27","A38"},
        new[]{"A29","A30","A31","A46"},new[]{"A32","A36","A37","A47","A48","A49","A50"}
    };

    string AdminDisplayText(string text)
    {
        if(current=="A38")
            text=text.Replace("المتجر على الهاتف والويب","تطبيق الهاتف (لا توجد قناة ويب)");
        if(current=="A09")
        {
            if(liveMode)
            {
                if(liveSelectedAdminDraft!=null)
                {
                    text=text.Replace("مصباح محمول يشحن عبر USB",liveSelectedAdminDraft.Title)
                        .Replace("مصباح منزلي",liveSelectedAdminDraft.Title);
                    return text;
                }
                if(text.Contains("مصباح") || text.Contains("٨٬٥٠٠")) return "—";
            }
            else if(selectedReferenceOrigin=="A08" && selectedReferenceRow!=null && selectedReferenceRow.Cells.Count>=6)
            {
                var c=selectedReferenceRow.Cells;
                text=text.Replace("مصباح محمول يشحن عبر USB",c[0])
                    .Replace("مصباح منزلي",c[0])
                    .Replace("٨٬٥٠٠ ر.ي",c[2]+" ر.ي")
                    .Replace("٨٬٥٠٠",c[2]);
                return text;
            }
        }
        if((current=="A12" || current=="A13") && selectedReferenceOrigin=="A11" && selectedReferenceRow!=null && selectedReferenceRow.Cells.Count>=6)
        {
            var c=selectedReferenceRow.Cells;
            text=text.Replace("أحمد علي",c[0]).Replace("متجر حدة",c[1]).Replace("صنعاء، حدة",c[2]).Replace("٥٪",c[4]);
            return text;
        }
        if(current=="A19" && (selectedReferenceOrigin is "A18" or "A33") && selectedReferenceRow!=null && selectedReferenceRow.Cells.Count>=5)
        {
            var c=selectedReferenceRow.Cells;
            text=text.Replace("MQ-2037",c[1]).Replace("عيب مثبت في المنتج",c[2]).Replace("عيب منتج",c[2]);
            return text;
        }
        if(current=="A30" && selectedReferenceOrigin=="A29" && selectedReferenceRow!=null && selectedReferenceRow.Cells.Count>=5)
        {
            var c=selectedReferenceRow.Cells;
            text=text.Replace("عبدالله أحمد",c[0]).Replace("التوصيل",c[1]).Replace("بالمشوار",c[2]);
            return text;
        }
        if(current!="A04" || selectedReferenceOrigin!="A03" || selectedReferenceRow==null)return text;
        var cells=selectedReferenceRow.Cells;if(cells.Count<6)return text;
        text=text.Replace("MQ-2041",cells[0]).Replace("هشام أحمد",cells[1]).Replace("صنعاء، حدة",cells[2]).Replace("٣٦٬٨٠٠",cells[5]);
        if(cells[0]!="MQ-2041")text=text.Replace("PAY-8407","—").Replace("مندوب عبدالله","غير محدد").Replace("استلم من التاجر ١١:١٥ ص","سجل تجريبي").Replace("دفع مؤكد",cells[3]).Replace("مع مندوب التوصيل",cells[4]).Replace("طلب رئيسي مدفوع · توصيل داخل صنعاء",$"طلب محلي · {cells[2]} · {cells[3]}").Replace("حصتان","—");
        return text;
    }

    void OnAdminRowSelected(ReferenceRow row)
    {
        if(current=="A45" && row.Cells.Count>=5)
        {
            void SetField(string fieldLabel,string val)
            {
                var box=canvas.Children.OfType<TextBox>().FirstOrDefault(t=>System.Windows.Automation.AutomationProperties.GetName(t)==fieldLabel);
                if(box!=null)box.Text=val;
                var combo=canvas.Children.OfType<ComboBox>().FirstOrDefault(c=>System.Windows.Automation.AutomationProperties.GetName(c)==fieldLabel);
                if(combo!=null){combo.ItemsSource=new[]{val}.Concat(combo.Items.Cast<string>()).Distinct().ToArray();combo.SelectedItem=val;}
            }
            SetField("الدليل",$"مرجع الجهة · {row.Cells[0]}");
            SetField("سبب التسوية",$"{row.Cells[1]} · {row.Cells[2]}");
            SetField("القرار",row.Cells[3]);
        }
    }

    FrameworkElement? CreateAdminSpecialInput(JsonElement node)
    {
        var screen=screens.First(s=>Text(s,"id")==current);
        if(!screen.TryGetProperty("adminControls",out var controls)||!controls.TryGetProperty("fields",out var fields))return null;
        var field=fields.EnumerateArray().FirstOrDefault(f=>f.TryGetProperty("id",out var id)&&id.GetInt32()==Number(node,"id"));
        if(field.ValueKind==JsonValueKind.Undefined)return null;
        var key=$"{current}:{Number(node,"id")}";var label=Text(field,"label");FrameworkElement? input=null;
        var isDisabled=node.TryGetProperty("disabled",out var disabled)&&disabled.GetBoolean();
        if(label.Contains("مرور"))
        {
            var pw=new PasswordBox {PasswordChar='●',MaxLength=256,Padding=new Thickness(6,2,6,2),BorderThickness=new Thickness(0),Background=Brushes.White,FontSize=11,VerticalContentAlignment=VerticalAlignment.Center,FlowDirection=FlowDirection.LeftToRight,HorizontalContentAlignment=HorizontalAlignment.Right,IsEnabled=liveMode && current=="A01" ? true : !isDisabled,ToolTip=liveMode?"أدخل كلمة المرور":"كلمة مرور التجربة لا تُحفظ في السجل"};
            System.Windows.Automation.AutomationProperties.SetName(pw,label);
            return pw;
        }
        if(Text(field,"kind")=="date")
        {
            var picker=new DatePicker {FontSize=10,FontFamily=arabic,SelectedDateFormat=DatePickerFormat.Short,FlowDirection=FlowDirection.RightToLeft};
            if(edits.TryGetValue(key,out var saved)&&DateTime.TryParse(saved,out var date))picker.SelectedDate=date;
            picker.SelectedDateChanged+=(_,_)=>edits[key]=picker.SelectedDate?.ToString("yyyy-MM-dd")??"";input=picker;
        }
        if(Text(field,"kind")=="select")
        {
            var rawDefault=AdminDisplayText(Text(node,"label"));
            var defaultVal=liveMode && rawDefault==Text(node,"label")?"":rawDefault;
            var options=label.Contains("عملة")?new[]{"ريال يمني","دولار","ريال سعودي","YER","USD","SAR"}:
                label.Contains("فرع")?new[]{"فرع حدة","فرع التحرير","صنعاء، حدة"}:
                label.Contains("مدينة")?new[]{"صنعاء","عدن","إب"}:
                label.Contains("مخزن")?new[]{"المخزن الرئيسي","مخزن الفرع"}:
                label.Contains("نوع السند")?new[]{"صرف","قبض","تحويل داخلي"}:
                label.Contains("المتغير")?new[]{"لون بني","لون أسود","إصدار قياسي"}:
                label.Contains("سبب الرفض")?new[]{"الصورة لا تطابق لون العرض","وصف المنتج غير مكتمل","بيانات السعر تحتاج مراجعة"}:
                label.Contains("نوع المجموعة")?new[]{"أقسام مختارة","عروض مميزة","بنر رئيسي","أقسام المطاعم"}:
                label.Contains("القناة")?new[]{"داخل التطبيق + إشعار الجهاز","إشعار فوري","تنبيه داخل التطبيق"}:
                label.Contains("الجمهور")?new[]{"العميل صاحب الطلب","التاجر","المندوب"}:
                label.Contains("حالة")?new[]{"الكل","مسودة","قيد المراجعة","مكتمل","مرفوض"}:
                ReferenceChoiceOptions(label)??(string.IsNullOrEmpty(defaultVal)?Array.Empty<string>():new[]{defaultVal});
            var selected=edits.GetValueOrDefault(key,defaultVal);
            var items=string.IsNullOrWhiteSpace(selected)?options.ToList():new[]{selected}.Concat(options).Distinct().ToList();
            var combo=new ComboBox {IsEditable=false,ItemsSource=items,SelectedItem=string.IsNullOrWhiteSpace(selected)?(items.FirstOrDefault()):selected,FontFamily=arabic,FontSize=10,FlowDirection=FlowDirection.RightToLeft,Background=Brushes.White,BorderThickness=new Thickness(0)};
            combo.SelectionChanged+=(_,_)=>edits[key]=combo.SelectedItem?.ToString()??"";
            input=combo;
        }
        if(Text(field,"kind")=="multiline")
        {
            var rawInit=AdminDisplayText(Text(node,"label"));
            var initial=edits.GetValueOrDefault(key,liveMode && rawInit==Text(node,"label")?"":rawInit);
            var text=new TextBox {Text=initial,MaxLength=4000,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,
                Background=Brushes.Transparent,FlowDirection=FlowDirection.RightToLeft,Padding=new Thickness(7,4,7,4),
                FontFamily=arabic,FontSize=10,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            text.TextChanged+=(_,_)=>edits[key]=text.Text;input=text;
        }
        if(input!=null){input.IsEnabled=!isDisabled;System.Windows.Automation.AutomationProperties.SetName(input,label);}
        return input;
    }

    int VerifyAdminDataFlow()
    {
        Navigate("A03",false);var state=activeTables.First();var total=state.All.Count;
        if(NumericDisplayValue("٨٬٠٠٠")>=NumericDisplayValue("١٨٬٦٠٠"))throw new InvalidOperationException("Numeric Arabic sorting failed");
        var tableSearch=canvas.Children.OfType<TextBox>().FirstOrDefault(t=>System.Windows.Automation.AutomationProperties.GetName(t)=="رقم الطلب أو اسم العميل")
            ?? throw new InvalidOperationException("Missing A03 search box; found: "+string.Join(" | ",canvas.Children.OfType<TextBox>().Select(t=>$"{System.Windows.Automation.AutomationProperties.GetName(t)}={t.Text}")));
        tableSearch.Text="سارة";
        if(state.Visible.Count!=1||state.Visible[0].Cells[0]!="MQ-2039")throw new InvalidOperationException("A03 table search box did not filter");
        tableSearch.Text="NO-MATCH-LOCAL-TEST";
        if(state.Grid!.Items.Count!=0||state.EmptyBanner?.Visibility!=Visibility.Visible)throw new InvalidOperationException("No-results empty banner failed");
        tableSearch.Text="";if(state.Visible.Count!=total)throw new InvalidOperationException("Table search did not reset");
        if(ReferenceChoiceOptions("المحافظة") is not { } govs || !govs.Contains("إب"))throw new InvalidOperationException("Governorate filter options missing");
        desktopTabs["A03"]="استثناءات";ApplyDesktopFilters();
        if(state.Visible.Count==0||state.Visible.Count>=total)throw new InvalidOperationException("Exceptions tab did not filter");
        desktopTabs.Remove("A03");ApplyDesktopFilters();
        var second=state.All.First(r=>r.Cells[0]=="MQ-2039");
        FindReferenceTableButton(second.Actions.First().Id)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(current!="A04"||!AdminDisplayText("طلب MQ-2041").Contains("MQ-2039")||AdminDisplayText("هشام أحمد")!=second.Cells[1])throw new InvalidOperationException("Selected order details are not bound to the chosen row");
        SaveTrial("A05","إضافة طلب محلي",new(){{"العميل","عميل اختبار"}});
        if(current!="A03"||activeTables.First().Grid!.Items.Count!=total+1||!activeTables.First().All[0].Cells[0].StartsWith("LOCAL-"))throw new InvalidOperationException("Saved row not visible in the list");
        Navigate("A09",false);
        if(canvas.Children.OfType<ComboBox>().Any(c=>c.SelectedItem==null||string.IsNullOrWhiteSpace(c.SelectedItem.ToString())))throw new InvalidOperationException("Admin ComboBox rendered empty selection");
        Navigate("A11",false);
        var merchantRow=activeTables.First().All.First(r=>r.Cells[0]=="محمد يحيى");
        selectedReferenceRow=merchantRow;selectedReferenceOrigin="A11";selectedReferenceColumns=activeTables.First().Columns;
        Navigate("A12",false);
        if(AdminDisplayText("أحمد علي")!="محمد يحيى")throw new InvalidOperationException("Merchant profile did not bind to selected merchant row");
        Navigate("A48",false);
        var compose=canvas.Children.OfType<DockPanel>().Single();var input=Descendants<TextBox>(compose).Single();input.Text="رسالة اختبار محلية";
        Descendants<Button>(compose).Single(b=>Equals(b.Content,"إرسال محلي")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(internalTrialMessages.Count!=1||input.Text!="")throw new InvalidOperationException("Local chat did not append and clear input");
        return 12;
    }

    void AppendAdminRecordContext(StackPanel body)
    {
        if(selectedReferenceRow==null)return;
        body.Children.Add(new TextBlock {Text=string.Join("\n",selectedReferenceColumns.Zip(selectedReferenceRow.Cells,(name,value)=>$"{name}: {value}")),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,12)});
    }

    void OnAdminSaved(string page,string title,Dictionary<string,string> values)
    {
        if((page=="A10" && title!="وحدة جديدة") || (page=="A29" && title=="مسير جديد"))
        {
            Navigate(page,false);
            return;
        }
        var owner=page switch {"A05"=>"A03","A12"=>"A11","A30"=>"A29","A23"=>"A22","A09"=>"A08",_=>page};
        var target=screens.First(s=>Text(s,"id")==owner);BeginReferenceScreen(target);
        if(activeTables.FirstOrDefault() is { } state)
        {
            var cells=state.Columns.Select((name,index)=>index==0&&(name.Contains("رقم")||name.Contains("مرجع")||name.Contains("كود"))?$"LOCAL-{records.Count:0000}":values.FirstOrDefault(p=>p.Key.Contains(name)||name.Contains(p.Key)).Value??(name.Contains("حالة")?"مسودة محلية":"—")).ToList();
            var row=new ReferenceRow {Cells=cells};state.All.Insert(0,row);state.Visible.Insert(0,row);Navigate(owner);
        }
    }

    readonly Dictionary<string,ObservableCollection<string>> internalThreads = new()
    {
        ["سلمى يحيى · التشغيل"] = new(),
        ["عبدالله أحمد · التوصيل"] = new(){"تم استلام الطرد من فرع حدة وجارٍ التوجه للعميل."},
        ["فريق المطابقة المالية"] = new(){"PAY-8409 بانتظار تأكيد جهة الدفع."},
        ["دعم الاستبدال EX-128"] = new(){"تم إرفاق صورتين للمعاينة من العميل."}
    };
    string activeChatThread = "سلمى يحيى · التشغيل";

    void MountInternalChat()
    {
        // Remove overlapping placeholder cards from A48 below the page title so chat renders cleanly.
        foreach(var child in canvas.Children.OfType<FrameworkElement>().Where(c=>Canvas.GetTop(c)>=135 && Canvas.GetLeft(c)<925).ToList())
            canvas.Children.Remove(child);
        internalThreads["سلمى يحيى · التشغيل"]=internalTrialMessages;

        var threadNames=internalThreads.Keys.ToList();
        var filtered=new ObservableCollection<string>(threadNames);
        var threadSearch=new TextBox {Text="ابحث باسم الموظف أو مرجع الطلب",Padding=new Thickness(8,6,8,6),Margin=new Thickness(0,0,0,8),FontFamily=arabic,FontSize=11,FlowDirection=FlowDirection.RightToLeft,BorderThickness=new Thickness(1),BorderBrush=ColorBrush("#e7e8ec")};
        threadSearch.GotKeyboardFocus+=(_,_)=>{if(threadSearch.Text=="ابحث باسم الموظف أو مرجع الطلب")threadSearch.Clear();};
        var threadList=new ListBox {ItemsSource=filtered,SelectedItem=activeChatThread,FontFamily=arabic,FontSize=11,BorderThickness=new Thickness(0),FlowDirection=FlowDirection.RightToLeft};
        threadSearch.TextChanged+=(_,_)=>{
            var q=threadSearch.Text=="ابحث باسم الموظف أو مرجع الطلب"?"":threadSearch.Text.Trim();
            filtered.Clear();
            foreach(var name in threadNames.Where(n=>q==""||n.Contains(q,StringComparison.OrdinalIgnoreCase)))filtered.Add(name);
        };
        var sidebarPanel=new DockPanel {FlowDirection=FlowDirection.RightToLeft};
        var sideTitle=new TextBlock {Text="محادثات الفريق",FontWeight=FontWeights.Bold,FontSize=13,Margin=new Thickness(0,0,0,8),FontFamily=arabic};
        DockPanel.SetDock(sideTitle,Dock.Top);DockPanel.SetDock(threadSearch,Dock.Top);
        sidebarPanel.Children.Add(sideTitle);sidebarPanel.Children.Add(threadSearch);sidebarPanel.Children.Add(threadList);
        var sidebar=new Border {Width=256,Height=450,Background=Brushes.White,BorderBrush=ColorBrush("#e7e8ec"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(14),Padding=new Thickness(12),Child=sidebarPanel};
        Canvas.SetLeft(sidebar,654);Canvas.SetTop(sidebar,140);canvas.Children.Add(sidebar);

        var root=new DockPanel {Width=618,Height=450,Background=Brushes.White,FlowDirection=FlowDirection.RightToLeft};
        var compose=new DockPanel {Margin=new Thickness(12)};var input=new TextBox {MinHeight=40,MaxLength=4000,Padding=new Thickness(8),FontFamily=arabic,BorderThickness=new Thickness(1),BorderBrush=ColorBrush("#dedfe6")};
        var send=new Button {Content="إرسال محلي",Padding=new Thickness(16,8,16,8),Background=ColorBrush("#e60022"),Foreground=Brushes.White};DockPanel.SetDock(send,Dock.Left);compose.Children.Add(send);compose.Children.Add(input);DockPanel.SetDock(compose,Dock.Bottom);root.Children.Add(compose);
        var header=new TextBlock {Text=$"{activeChatThread} — محادثة تجربة داخل هذه الجلسة؛ لا تُرسل رسائل إلى موظفين فعليين.",Margin=new Thickness(12,12,12,6),TextWrapping=TextWrapping.Wrap,Foreground=ColorBrush("#626774"),FontSize=11};DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        var messagesList=new ListBox {ItemsSource=internalThreads[activeChatThread],Margin=new Thickness(12,4,12,4),FontFamily=arabic,BorderBrush=ColorBrush("#edf0f4"),BorderThickness=new Thickness(1)};
        root.Children.Add(messagesList);
        threadList.SelectionChanged+=(_,_)=>{
            if(threadList.SelectedItem is string chosen && internalThreads.TryGetValue(chosen,out var msgs))
            {
                activeChatThread=chosen;
                header.Text=$"{chosen} — محادثة تجربة داخل هذه الجلسة؛ لا تُرسل رسائل إلى موظفين فعليين.";
                messagesList.ItemsSource=msgs;
            }
        };
        send.Click+=(_,_)=>{
            if(!string.IsNullOrWhiteSpace(input.Text))
            {
                internalThreads[activeChatThread].Add(input.Text.Trim());
                input.Clear();
            }
        };
        var chatFrame=new Border {Width=618,Height=450,Background=Brushes.White,BorderBrush=ColorBrush("#e7e8ec"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(14)};
        Canvas.SetLeft(chatFrame,24);Canvas.SetTop(chatFrame,140);canvas.Children.Add(chatFrame);
        Canvas.SetLeft(root,24);Canvas.SetTop(root,140);canvas.Children.Add(root);
    }
}

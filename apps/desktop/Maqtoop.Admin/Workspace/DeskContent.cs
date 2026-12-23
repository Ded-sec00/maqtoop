using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Automation;
using Maqtoop.Desktop.Core;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    int deskCount;
    DesktopSheet? deskSheet;
    const string Good="#047653";
    static string ValueOf(JsonObject o,string key)=>o[key]?.ToString() is {Length:>0} value?value:"—";
    static string OrderStatus(JsonObject o)=>o["delivered"]?.GetValue<bool>()==true?"مكتملة":
        o["pickedUp"]?.GetValue<bool>()==true?"مع المندوب":
        o["merchantReady"]?.GetValue<bool>()==true?"جاهز للاستلام":"قيد التجهيز";
    string Sku(AdminOfferItem o)=>liveSkus.FirstOrDefault(s=>s.SkuId==o.SkuId)?.Name??o.SkuId;
    static string Person(AdminAccountItem a)=>string.IsNullOrWhiteSpace(a.DisplayName)?a.LoginName:a.DisplayName;
    static string RoleName(string role)=>role switch{"admin"=>"الإدارة","customer"=>"العملاء","merchant"=>"التجار","courier"=>"التوصيل",_=>role};
    void DeskTiles(Panel body,params (string name,string value,string icon,string target)[] entries)
    {
        var grid=new UniformGrid {Columns=entries.Length};
        foreach(var e in entries)
        {
            var col=new StackPanel();
            col.Children.Add(Caption(e.name,14,Muted));
            col.Children.Add(Caption(e.value,23,Ink,true));
            var strip=new DockPanel();
            DockTo(strip,new Border{Child=DeskIcon(e.icon,Red,20),Padding=new Thickness(9),Background=Paint("#FFF0F2"),CornerRadius=new CornerRadius(9),VerticalAlignment=VerticalAlignment.Center},Dock.Left);
            strip.Children.Add(col);
            var btn=DeskButton(e.name,()=>Navigate(e.target));
            btn.Content=strip;btn.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            btn.Margin=new Thickness(0,0,9,16);btn.Padding=new Thickness(14);
            grid.Children.Add(btn);
        }
        body.Children.Add(grid);
    }
    void DeskTable(Panel body,string title,string headers,IEnumerable<string[]> source,Action<int>? open=null,string action="فتح",string[]? filters=null)
    {
        var key=current+":"+title;
        var all=source.ToList();deskCount=all.Count;
        var fields=headers.Split('|');
        var block=new StackPanel();
        var top=new DockPanel {Margin=new Thickness(0,0,0,12)};
        var query=DeskInput("بحث في "+title,deskQueries.GetValueOrDefault(key,""));
        query.Width=210;query.MaxLength=100;query.Margin=new Thickness(9,0,9,0);query.MinHeight=37;
        var export=DeskButton("Excel",()=>ExportDesktopPage("Excel"),false,"export");
        DockTo(top,export,Dock.Left);
        DockTo(top,query,Dock.Left);
        var search=DeskIcon("search",Muted);search.Margin=new Thickness(7);
        DockTo(top,search,Dock.Left);
        top.Children.Add(Caption(title,17,Ink,true));block.Children.Add(top);
        var tabs=new WrapPanel();
        var table=new StackPanel();var foot=new DockPanel{Margin=new Thickness(0,12,0,0)};
        block.Children.Add(tabs);block.Children.Add(table);block.Children.Add(foot);
        int page=deskFilters.GetValueOrDefault(key+"/page"), selected=deskFilters.GetValueOrDefault(key), sort=-1;
        bool reverse=false;
        int size=Math.Clamp(deskPageSize,5,100);
        void Row(string[] cells,int index)
        {
            var grid=new Grid();
            for(int i=0;i<fields.Length;i++)
            {
                int col=i;
                grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(i==0?1.35:1,GridUnitType.Star)});
                UIElement cell;
                if(index<0)
                {
                    var button=DeskButton(cells[i]+(sort==i?(reverse?" ↓":" ↑"):""),()=>{
                        reverse=sort==col&&!reverse;sort=col;page=0;Draw();
                    });
                    button.Background=button.BorderBrush=Brushes.Transparent;
                    button.Padding=new Thickness(2);button.Margin=new Thickness(0);button.HorizontalContentAlignment=HorizontalAlignment.Left;
                    cell=button;
                }
                else
                {
                    var v=cells[i];
                    var txt=Caption(v,13,v is "مكتملة" or "نشط" or "مؤهل" or "محصل"?Good:Ink,i==0);
                    txt.TextTrimming=TextTrimming.CharacterEllipsis;txt.MaxHeight=54;txt.ToolTip=v;
                    cell=new Border{Padding=new Thickness(4,5,4,5),Child=txt};
                }
                Grid.SetColumn(cell,i);grid.Children.Add(cell);
            }
            if(open!=null)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto,MinWidth=98});
                FrameworkElement go=index<0 ? Caption("الإجراء",13,Muted,true):DeskButton(action,()=>open(index));
                Grid.SetColumn(go,fields.Length);grid.Children.Add(go);
            }
            table.Children.Add(new Border{Background=index<0?Paint(Surface):Brushes.White,MinHeight=43,
                BorderBrush=Paint(Line),BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(5,3,5,3),Child=grid});
        }
        void Draw()
        {
            tabs.Children.Clear();table.Children.Clear();foot.Children.Clear();
            if(filters!=null) for(int k=0;k<filters.Length;k++)
            {
                int ix=k;
                tabs.Children.Add(DeskButton(filters[k],()=>{selected=ix;page=0;Draw();},k==selected));
            }
            var q=query.Text.Trim();
            var found=Enumerable.Range(0,all.Count).Where(i=>all[i].Any(v=>v.Contains(q,StringComparison.OrdinalIgnoreCase)) &&
                (filters==null || selected==0 || all[i].Contains(filters[selected]))).ToList();
            if(sort>=0)
            {
                found.Sort((x,y)=>decimal.TryParse(all[x][sort],out var a)&&decimal.TryParse(all[y][sort],out var b)?
                    a.CompareTo(b):string.Compare(all[x][sort],all[y][sort],StringComparison.CurrentCultureIgnoreCase));
                if(reverse)found.Reverse();
            }
            page=Math.Clamp(page,0,Math.Max(0,(found.Count-1)/size));
            deskFilters[key]=selected;deskFilters[key+"/page"]=page;
            deskSheet=new DesktopSheet(fields,found.Select(i=>all[i]).ToList());
            export.IsEnabled=found.Count!=0;
            Row(fields,-1);
            foreach(int i in found.Skip(page*size).Take(size))Row(all[i],i);
            if(found.Count==0)
            {
                var note=Caption(all.Count==0?"لا توجد بيانات مسجلة بعد":"لا توجد نتائج مطابقة",15,Muted);
                note.Margin=new Thickness(12,24,12,24);note.HorizontalAlignment=HorizontalAlignment.Center;
                table.Children.Add(note);
                if(all.Count!=0)table.Children.Add(DeskButton("مسح البحث والتصفية",()=>{selected=0;query.Clear();Draw();}));
            }
            var next=DeskButton("التالي",()=>{page++;Draw();});next.IsEnabled=(page+1)*size<found.Count;
            var prev=DeskButton("السابق",()=>{page--;Draw();});prev.IsEnabled=page>0;
            DockTo(foot,next,Dock.Left);DockTo(foot,prev,Dock.Left);
            var range=Caption(found.Count==0?"لا توجد نتائج":$"{page*size+1}–{Math.Min((page+1)*size,found.Count)} من {found.Count} سجلًا",12,Muted);
            AutomationProperties.SetName(range,"عدد نتائج القائمة");foot.Children.Add(range);
        }
        query.TextChanged+=(_,_)=>{deskQueries[key]=query.Text;page=0;Draw();};
        Draw();body.Children.Add(DeskCard(block));
    }
    void DeskOrders(Panel body, bool delivery=false)
    {
        if(deskCommerceFailed)return;
        DeskTable(body,delivery?"الشحنات والإسناد":"الطلبات","رقم الطلب|الصنف|التاجر|السعر|المندوب|الحالة",
            liveAdminOrders.Select(o=>new[]{ValueOf(o,"orderId"),ValueOf(o,"skuName"),ValueOf(o,"merchantName"),ValueOf(o,"price"),ValueOf(o,"courierLogin"),OrderStatus(o)}),
            i=>{deskOrder=ValueOf(liveAdminOrders[i],"orderId");Navigate(delivery?"A63":"A04");},"فتح",
            ["الكل","قيد التجهيز","جاهز للاستلام","مع المندوب","مكتملة"]);
    }
    void DeskOverview(Panel body)
    {
        DeskTiles(body,("التجار المسجلون",liveMerchants.Count.ToString(),"store","A11"),
            ("بانتظار المراجعة",liveAdminDrafts.Count(d=>d.State=="pending_review").ToString(),"clipboard","A08"),
            ("أصناف الكتالوج",deskStockFailed?"—":liveSkus.Count.ToString(),"box","A06"),
            ("طلبات غير مكتملة",deskCommerceFailed?"—":liveAdminOrders.Where(o=>OrderStatus(o)!="مكتملة").Select(o=>ValueOf(o,"orderId")).Distinct().Count().ToString(),"cart","A03"));
        if(localDemoMode)
        {
            var cash=DeskButton($"فواتير الكاشير: {liveAdminCashSaleCount}",()=>_ = ShowLocalAdminInvoicesAsync(),false,"receipt");
            cash.HorizontalAlignment=HorizontalAlignment.Left;
            body.Children.Add(cash);
        }
        var panels=new UniformGrid{Columns=2};
        var left=new StackPanel();left.Children.Add(Caption("تحتاج متابعة",16,Ink,true));
        foreach(var d in liveAdminDrafts.Where(d=>d.State=="pending_review").Take(3))
            left.Children.Add(DeskButton(d.Title,()=>_ = OpenAdminDraftLiveAsync(d.Id),false,"box"));
        if(left.Children.Count==1)left.Children.Add(Caption("لا توجد مسودات معلقة ضمن القائمة الحالية",13,Muted));
        var right=new StackPanel();right.Children.Add(Caption("توزيع الطلبات حسب حالة التنفيذ",16,Ink,true));
        if(!deskCommerceFailed)
        {
            foreach(var status in new[]{"قيد التجهيز","جاهز للاستلام","مع المندوب","مكتملة"})
            {
                var n=liveAdminOrders.Where(o=>OrderStatus(o)==status).Select(o=>ValueOf(o,"orderId")).Distinct().Count();
                right.Children.Add(Caption(status+"   "+n,13,Muted));
                right.Children.Add(new ProgressBar {Maximum=Math.Max(1,liveAdminOrders.Select(o=>ValueOf(o,"orderId")).Distinct().Count()),Value=n,Height=8,
                    Background=Paint(Surface),Foreground=Paint(Red),BorderThickness=new Thickness(0),Margin=new Thickness(0,3,0,5)});
            }
        }
        var chart=DeskCard(right);chart.Margin=new Thickness(0,0,12,14);
        panels.Children.Add(chart);panels.Children.Add(DeskCard(left));body.Children.Add(panels);
    }
    void DeskDetail(Panel body,string title,params (string key,string value)[] fields)
    {
        var block=new StackPanel();block.Children.Add(Caption(title,17,Ink,true));
        var cells=new UniformGrid{Columns=2};
        foreach(var (key,value) in fields)
        {
            var field=new StackPanel{Margin=new Thickness(4,10,5,4)};
            field.Children.Add(Caption(key,12,Muted));field.Children.Add(Caption(value,15,Ink,true));
            cells.Children.Add(field);
        }
        block.Children.Add(cells);body.Children.Add(DeskCard(block));
    }

    void DeskContent(Panel body)
    {
        deskCount=0;
        void Act(string text,Action cb,string symbol="plus")=>body.Children.Add(DeskButton(text,cb,true,symbol));
        var order=liveAdminOrders.FirstOrDefault(o=>ValueOf(o,"orderId")==deskOrder);
        var acc=liveAccounts.FirstOrDefault(a=>a.Id==deskAccount);
        switch(current)
        {
            case "A08":DeskCatalog(body);break;
            case "A09":DeskReview(body);break;
            case "A02":case "A36":
                DeskOverview(body);DeskOrders(body);break;
            case "A28":
                DeskOverview(body);DeskOrders(body);
                Act("الكشوف والتقارير المالية",()=>Navigate("A77"),"chart");
                break;
            case "A03":
                if(localDemoMode)
                {
                    Act("إنشاء طلب تجريبي",ShowLocalDemoOrders);
                    Act("فواتير البيع الحضوري",()=>_ = RunLiveActionAsync(ShowLocalAdminInvoicesAsync));
                }
                DeskOrders(body);break;
            case "A15":DeskOrders(body,true);break;
            case "A04":case "A63":case "A51":case "A52":case "A16":case "A76":
                if(order==null){DeskOrders(body,current is "A63" or "A16");break;}
                DeskDetail(body,"طلب "+deskOrder,("حالة التنفيذ",OrderStatus(order)),("المندوب",ValueOf(order,"courierLogin")),
                    ("الصنف",ValueOf(order,"skuName")),("التاجر",ValueOf(order,"merchantName")),("السعر",ValueOf(order,"price")),
                    ("طريقة الدفع",ValueOf(order,"paymentMethod")),("رسوم التوصيل",ValueOf(order,"fee")),("رقم الفرع",ValueOf(order,"branchId")));
                if(current is "A04" or "A63")
                {
                    if(OrderStatus(order) is "قيد التجهيز" or "جاهز للاستلام")Act("إسناد مندوب",()=>AssignDeskCourier(ValueOf(order,"orderId")),"truck");
                    Act("اختيار طلب آخر",()=>Navigate("A03"),"search");
                }
                break;
            case "A06":case "A07":case "A53":case "A54":case "A57":case "A59":
                if(current=="A59")DeskSkuMappingsPanel(body);
                if(deskStockFailed)break;
                var offers=liveOffers.Where(o=>current!="A59"||deskMerchant==null||o.MerchantId==deskMerchant).ToList();
                DeskTable(body,"عروض الفروع ومخزونها المتاح للمراجعة","الصنف|التاجر|الفرع|التوريد|المخزون|الحالة",
                    offers.Select(o=>new[]{Sku(o),o.MerchantName,o.BranchId,o.SupplyAmount,o.OnHand.ToString(),o.Eligible?"مؤهل":"موقوف"}),
                    i=>{
                        var offer=offers[i];
                        deskInputs["A54رمز الصنف"]=offer.SkuId;
                        deskInputs["A54الكمية الدفترية"]=offer.OnHand.ToString();
                        deskInputs.Remove("A54الكمية الفعلية");deskInputs.Remove("A54سبب الفرق");
                        Navigate("A54");
                    },"مقارنة العدّ",["الكل","مؤهل","موقوف"]);
                break;
            case "A11":case "A12":
                Act("إضافة تاجر وتفويض فرع",()=>ShowAdminOnboardingDialog(preselectedMerchantId: deskMerchant));
                var m=liveMerchants.FirstOrDefault(x=>x.Id==deskMerchant);
                static string Agreement(OptionItem item)=>item.AgreementStatus switch {"pending"=>"قيد المراجعة","signed"=>"موقعة",_=>"غير محددة"};
                if(current=="A12"&&m!=null)DeskDetail(body,m.Label,("الهاتف",m.Phone??"غير مسجل"),("المدينة",m.City??"غير مسجلة"),("الاتفاقية",Agreement(m)),("العروض",deskStockFailed?"—":liveOffers.Count(o=>o.MerchantId==m.Id).ToString()));
                DeskTable(body,"التجار","اسم التاجر|الهاتف|المدينة|الاتفاقية|العروض",liveMerchants.Select(x=>new[]{x.Label,x.Phone??"غير مسجل",x.City??"غير مسجلة",Agreement(x),deskStockFailed?"—":liveOffers.Count(o=>o.MerchantId==x.Id).ToString()}),
                    i=>{deskMerchant=liveMerchants[i].Id;Navigate("A12");},"ملف التاجر",["الكل","غير محددة","قيد المراجعة","موقعة"]);break;
            case "A14":case "A29":case "A46":case "A60":case "A78":
                if(deskAccountsFailed)break;
                var people=liveAccounts.Where(x=>current=="A46" || (current is "A14" or "A60"? x.Role=="customer":x.Role=="admin")).ToList();
                if(current=="A14")Act("إضافة حساب عميل / مستخدم",()=>ShowAdminOnboardingDialog("customer"));
                if(current=="A29")Act("إضافة حساب موظف إدارة",()=>ShowAdminOnboardingDialog("admin"));
                if(current=="A46")
                {
                    Act("إضافة حساب / تفويض فرع",()=>ShowAdminOnboardingDialog());
                    Act("مراجعة سجل التدقيق",()=>_ = ShowAuditDialogAsync(),"clipboard");
                }
                if(current is "A60" or "A78" && acc!=null && people.Contains(acc))
                    DeskDetail(body,Person(acc),("اسم الحساب",acc.LoginName),("الحالة",acc.Active?"نشط":"معطل"));
                DeskTable(body,"حسابات المستخدمين","الاسم|الدور|الحساب|الحالة",
                    people.Select(x=>new[]{Person(x),RoleName(x.Role),x.LoginName,x.Active?"نشط":"معطل"}),
                    i=>{
                        var target=people[i];
                        if(current=="A46"){ToggleDeskAccount(target);return;}
                        deskAccount=target.Id;Navigate(current is "A14" or "A60"?"A60":"A78");
                    },current=="A46"?"تغيير الحالة":"عرض",["الكل","نشط","معطل"]);
                break;
            case "A20":case "A21":case "A74":
                if(current=="A74")DeskWithdrawalsPanel(body);
                if(!deskCommerceFailed)DeskTable(body,"بيانات الطلبات حسب التاجر","الطلب|التاجر|الدفع|السعر|مستحق الطلب|التحصيل عند التسليم",
                    liveAdminOrders.Select(o=>new[]{ValueOf(o,"orderId"),ValueOf(o,"merchantName"),ValueOf(o,"paymentMethod"),ValueOf(o,"price"),ValueOf(o,"payable"),ValueOf(o,"codDueYer")}),
                    i=>{deskOrder=ValueOf(liveAdminOrders[i],"orderId");Navigate("A04");});
                break;
            case "A62":
                Act("إضافة حساب مندوب",()=>ShowAdminOnboardingDialog("courier"));
                if(!deskCommerceFailed)DeskTable(body,"مندوبو التوصيل","المندوب|الحساب|الحالة|الطلبات المسندة",
                    liveAdminCouriers.Select(o=>new[]{ValueOf(o,"displayName"),ValueOf(o,"login"),o["active"]?.GetValue<bool>()==true?"نشط":"معطّل",
                        liveAdminOrders.Count(r=>ValueOf(r,"courierLogin")==ValueOf(o,"login")).ToString()}));
                break;
            case "A31":
                Act("فتح سجل التدقيق",()=>_ = ShowAuditDialogAsync(),"clipboard");
                Act("محرر الأدوار والصلاحيات",()=>Navigate("A82"),"shield");
                break;
            case "A32":DeskPreferencesPanel(body);break;
            case "A34":
                if(localDemoMode)Act("فواتير البيع الحضوري",()=>_ = ShowLocalAdminInvoicesAsync(),"receipt");
                DeskOrders(body);break;
            case "A37":case "A64":Act("سياسة التوصيل",ShowDeliveryPolicyDialog,"route");break;
            case "A48":DeskChat(body);break;
            case "A50":case "A86":DeskRestoreDrillsPanel(body,current=="A86");break;
            case "A58":
                if(liveSelectedAdminDraft!=null)Act("مراجعة المنتج والضمان",()=>ShowAdminWarrantyAndReviewDialog(liveSelectedAdminDraft),"shield");
                else Act("اختيار منتج من الكتالوج",()=>Navigate("A08"),"box");
                break;
            case "A18":case "A65":DeskTicketsPanel(body,current=="A65");break;
            case "A77":DeskReportsPanel(body);break;
            case "A82":DeskPermissionsPanel(body);break;
        }
        if(current is "A16" or "A58" or "A64" or "A76" or "A05" or "A07" or "A13" or "A17" or "A19" or "A25" or "A26" or "A27" or "A30" or "A33" or "A35" or "A38" or "A45" or "A47" or "A49" or "A51" or "A52" or "A56" or "A66" or "A67" or "A68" or "A71" or "A72" or "A73" or "A80" or "A81" or "A83" or "A84" or "A85")
            DeskScreenOpsPanel(body,current);
        if(DeskForms.TryGetValue(current,out var form))DeskEditor(body,form);
    }
}

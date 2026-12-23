using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    static bool IsMerchantRegister(string id)=>id is "M17" or "M18" or "M19" or "M20" or "M21" or "M24" or "M26" or "M31" or "M32" or "M38" or "M39";
    static string RegisterTime(JsonObject row)=>MovementTime(row)?.LocalDateTime.ToString("dd/MM/yyyy HH:mm") ?? "—";

    void PrintMerchantRegister()
    {
        try { PrintDesktopPage(); }
        catch(Exception ex) when(ex is System.Printing.PrintSystemException or InvalidOperationException or System.ComponentModel.Win32Exception)
        { ShowLiveMessage("الطباعة","تعذر الوصول للطابعة. تحقق من الاتصال واختر طابعة متاحة."); }
    }

    void OpenOrderShare(string id)
    {
        trade.OrderId=id;
        Navigate("M43");
    }

    void SelectTradeSale(string id)
    {
        if(trade.InvoiceId!=id)
        {
            trade.Issue="";trade.ReturnUnits="1";
            trade.ReturnReason=trade.ReturnRoute=trade.ReturnCondition=0;
            trade.ReturnSerial="";
        }
        trade.InvoiceId=id;
    }

    void OpenRegisterRow(TableState table,ReferenceRow row)
    {
        int index=table.All.IndexOf(row);
        if(index<0 || liveGuard?.IsActive!=true) return;
        if(current=="M20")
        {
            if(liveMerchantDrafts.Where(d=>d.BranchId==liveSelectedBranch?.Id).ElementAtOrDefault(index) is { } draft)
            {
                var id=draft.Id;
                _=RunLiveActionAsync(()=>OpenMerchantDraftLiveAsync(id));
            }
        }
        else if(current=="M31" || (current=="M24" && row.Cells[2]=="حصة طلب")) OpenOrderShare(row.Cells[0]);
        else if(current is "M17" or "M24")
        {
            if(current=="M24") SelectTradeSale(row.Cells[0]);
            else if(BranchRows(liveMerchantPos).ElementAtOrDefault(index) is { } sale) SelectTradeSale(Cell(sale,"id"));
            else return;
            Navigate("M45");
        }
        else if(current=="M26")
        {
            trade.Supplier=row.Cells[0];
            if(BranchRows(liveMerchantBatches).ElementAtOrDefault(index) is { } batch) trade.Batch=Cell(batch,"id");
            Navigate("M50");
        }
    }

    void RenderMerchantRegister(string id)
    {
        if(liveGuard?.IsActive!=true) return;
        RenderDashboardHeader();
        var title=id switch {
            "M17"=>"الكاشير ونقطة البيع","M18"=>"المخزون حسب الفرع والدفعة","M19"=>"تحويلات المخزون",
            "M20"=>"المنتجات ومسودات الفرع","M21"=>"استيراد المنتجات","M24"=>"الحسابات والسندات",
            "M26"=>"المشتريات والدفعات","M31"=>"طلبات مقطوب","M32"=>"مزامنة نقطة البيع",
            "M38"=>"الجرد والتحويل والتسوية","M39"=>"الأرصدة والسحب",_=>throw new ArgumentException(nameof(id))
        };
        var actions=TradeActions();
        actions.HorizontalAlignment=HorizontalAlignment.Right;
        var root=TradeStack(TradeColumns(TradeText(title,18,true,Ink),actions,1));
        MountMerchantWorkspace(root);
        void Add(params UIElement[] controls){foreach(var item in controls)actions.Children.Add(item);}
        void Back(string fallback)=>Add(TradeButton("رجوع",()=>Navigate(history.TryPop(out var prev)?prev:fallback,false)));
        if(liveSelectedBranch==null || !liveBranches.Any(b=>b.Id==liveSelectedBranch.Id))
        {
            root.Children.Add(TradeCard("لا يوجد فرع مخوّل",TradeButton("اختيار الفرع",()=>OpenMerchantBranchPicker())));
            return;
        }
        switch(id)
        {
            case "M18": case "M19": case "M38":
                if(id!="M18")Back("M18");
                if(id!="M19")Add(TradeLink("التحويلات","M19"));
                if(id!="M38")Add(TradeLink("الجرد والتسوية","M38"));
                Add(TradeRefresh());
                if(id=="M18")Add(TradeLink("شراء جديد","M51",true));
                InventoryPage(root,id);
                return;
            case "M21":
                Back("M20");
                root.Children.Add(ImportPage());
                return;
            case "M32":
                Back("M17");
                root.Children.Add(SyncPage());
                root.Children.Add(TradeActions(TradeLink("تفاصيل المزامنة","M59"),TradeLink("كشف الفواتير","M44")));
                return;
            case "M39":
                Back("M16");
                root.Children.Add(FundsPage());
                return;
        }

        var screen=MerchantScreen(id);
        var table=activeTables[0];
        var available=id switch {
            "M17"=>dashboardPosLoaded,"M26"=>dashboardBatchesLoaded,
            "M31"=>dashboardOrdersLoaded,"M24"=>dashboardOrdersLoaded && dashboardPosLoaded,
            _=>true
        };
        table.All.Clear(); table.Visible.Clear();
        if(!available || trade.LoadFailed || trade.Loading)
        {
            root.Children.Add(TradeCard(trade.Loading?"جارٍ التحميل…":"تعذر تحميل بيانات الفرع",TradeRefresh("إعادة المحاولة")));
            return;
        }
        table.AfterFilter=null;
        table.PageLabel=null;
        MountReferenceTables(screen);
        ApplyLiveTableOverride(screen);
        var grid=table.Grid!;
        var empty=table.EmptyBanner!;
        canvas.Children.Remove(grid);
        canvas.Children.Remove(empty);
        grid.Width=double.NaN;
        grid.Height=213;
        grid.RowHeight=32;
        grid.ColumnHeaderHeight=30;
        foreach(var column in grid.Columns) column.Width=new DataGridLength(1,DataGridLengthUnitType.Star);
        grid.Columns[0].Width=new DataGridLength(1.45,DataGridLengthUnitType.Star);
        empty.Height=178;empty.Width=double.NaN;
        empty.VerticalAlignment=VerticalAlignment.Bottom;
        var body=new Grid {Children={grid,empty}};
        var status=TradeText("",10,false,Muted);
        System.Windows.Automation.AutomationProperties.SetName(status,"عدد نتائج القائمة");
        var controls=TradeActions();
        var query=TradeInput("بحث في سجلات الفرع",desktopQueries.GetValueOrDefault(id,""));
        query.TextChanged+=(_,_)=>{desktopQueries[id]=query.Text.Trim();desktopPages[id]=0;ApplyDesktopFilters();};
        var filters=TradeActions(TradeButton("مسح الفلاتر",()=>{
            desktopFilters.Remove(id);desktopQueries.Remove(id);desktopPages[id]=0;
            foreach(var field in screen.GetProperty("layers").EnumerateArray().Where(n=>Text(n,"kind")=="field"))
                edits.Remove($"{id}:{Number(field,"id")}");
            Navigate(id,false);
        }),TradeRefresh());
        int filterIndex=id switch {"M20"=>4,"M31"=>5,"M24"=>2,"M26"=>0,_=>-1};
        if(filterIndex>=0)
        {
            var name=id=="M20"?"حالة النشر":table.Columns[filterIndex];
            var selected=desktopFilters.TryGetValue(id,out var filter)?filter.Value:"الكل";
            filters.Children.Insert(0,TradeButton(name+" · "+selected,()=>{
                DesktopPick(name,table.All.Select(r=>r.Cells[filterIndex]).Prepend("الكل"),choice=>{
                    if(choice=="الكل") desktopFilters.Remove(id);else desktopFilters[id]=(filterIndex,choice);
                    desktopPages[id]=0;Navigate(id,false);
                });
            }));
        }
        string message;
        switch(id)
        {
            case "M17":
                Add(TradeLink("كشف الفواتير","M44"),TradeButton("إتمام البيع النقدي",()=>{
                    if(localDemoMode) _=RunLiveActionAsync(ShowLocalCashSaleAsync);
                    else ShowQuickPosOrBatchDialog(false);
                },true));
                message="العمليات المسجلة في الفرع · اختر عملية لعرض فاتورتها";
                if(!localDemoMode)controls.Children.Add(TradeLink("بيع من المخزون","M18"));
                controls.Children.Add(TradeLink("وردية الكاشير","M47"));
                controls.Children.Add(TradeLink("المزامنة","M32"));
                controls.Children.Add(TradeLink("عملاء المتجر","M56"));
                break;
            case "M20":
                Add(TradeLink("استيراد Excel","M21"),TradeButton("منتج جديد",StartNewMerchantDraft,true));
                message="مسودات الفرع المحمّلة · افتح السجل لمراجعة المنتج والضمان";
                controls.Children.Add(TradeLink("ربط نظامي","M33"));
                break;
            case "M24":
                Add(TradeLink("المشتريات","M26"),TradeLink("الأرصدة والسحب","M39"));
                message="حركة المبيعات وحصص الطلبات · قيود دفتر الحسابات وسندات القبض والصرف غير متاحة";
                break;
            case "M26":
                Add(TradeLink("تقرير الأرباح","M57"),TradeLink("فاتورة شراء","M51",true));
                message="مشتريات الفرع · اختر دفعة لفتح كشف المورد أو معاينة مرتجع";
                controls.Children.Add(TradeLink("الموردون","M49"));
                var returnButton=TradeButton("مرتجع شراء",()=>{
                    if(grid.SelectedItem is ReferenceRow row && BranchRows(liveMerchantBatches).ElementAtOrDefault(table.All.IndexOf(row)) is { } b)
                    { trade.Batch=Cell(b,"id");Navigate("M52"); }
                });
                returnButton.IsEnabled=false;
                grid.SelectionChanged+=(_,_)=>returnButton.IsEnabled=grid.SelectedItem!=null;
                controls.Children.Add(returnButton);
                var openLot=TradeButton("دفعة المخزون",()=>{
                    if(grid.SelectedItem is not ReferenceRow row || BranchRows(liveMerchantBatches).ElementAtOrDefault(table.All.IndexOf(row)) is not { } b)return;
                    if(StockRows("lots").FirstOrDefault(l=>Cell(l,"batch")==Cell(b,"id")) is { } linked) ShowLot(linked);
                    else AssignLot(b);
                });
                openLot.IsEnabled=false;
                grid.SelectionChanged+=(_,_)=>openLot.IsEnabled=grid.SelectedItem!=null && inventory?["branchId"]?.ToString()==liveSelectedBranch?.Id;
                controls.Children.Add(openLot);
                break;
            default:
                Add(TradeLink("الحسابات والسندات","M24"));
                message="حصص الفرع · اختر الطلب لعرض بيانات التجهيز والتسليم والمستحق";
                break;
        }
        var open=TradeButton(id switch {"M17"=>"عرض الفاتورة","M20"=>"تحرير المنتج","M31"=>"تفاصيل الحصة","M24"=>"فتح المرجع",_=>"كشف المورد"},()=>{
            if(grid.SelectedItem is ReferenceRow row)OpenRegisterRow(table,row);
        },true);
        open.IsEnabled=false;
        grid.SelectionChanged+=(_,_)=>open.IsEnabled=grid.SelectedItem!=null;
        controls.Children.Insert(0,open);
        var previous=TradeButton("السابق",()=>{desktopPages[id]=Math.Max(0,desktopPages.GetValueOrDefault(id)-1);ApplyDesktopFilters();});
        var next=TradeButton("التالي",()=>{desktopPages[id]=desktopPages.GetValueOrDefault(id)+1;ApplyDesktopFilters();});
        var export=TradeButton("تصدير الصفحة",()=>ExportDesktopPage("تصدير الصفحة"));
        var print=TradeButton("طباعة الصفحة",PrintMerchantRegister);
        table.PageLabel=status;
        void UpdatePager()
        {
            var n=desktopPages.GetValueOrDefault(id);
            previous.IsEnabled=n>0;
            next.IsEnabled=(n+1)*DesktopPageSize<table.FilteredCount;
            print.IsEnabled=export.IsEnabled=table.Visible.Count>0;
        }
        table.AfterFilter=UpdatePager;
        ApplyDesktopFilters();
        root.Children.Add(TradeColumns(TradeStack(TradeText("بحث في سجلات الفرع",10),query),filters,1));
        root.Children.Add(TradeCard(message,body,TradeColumns(status,TradeActions(previous,next),3)));
        root.Children.Add(TradeColumns(controls,TradeActions(export,print)));
    }
}

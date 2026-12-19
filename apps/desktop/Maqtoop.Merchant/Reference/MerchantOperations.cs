using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    FrameworkElement MovementPage()
    {
        var sales=BranchRows(liveMerchantPos).ToArray();
        var query=TradeInput("الصنف أو رقم الفاتورة");
        var list=TradeStack();
        var total=TradeText("",17,true);
        void Filter()
        {
            list.Children.Clear();
            list.Children.Add(TradeRow(true,"التاريخ","الصنف","نوع الحركة","صادر","المرجع"));
            var rows=sales.Where(s=>(Cell(s,"title")+" "+Cell(s,"id")).Contains(query.Text.Trim(),StringComparison.OrdinalIgnoreCase)).ToArray();
            foreach(var row in rows.OrderByDescending(MovementTime))
                list.Children.Add(TradeRow(false,MovementTime(row)?.LocalDateTime.ToString("g") ?? "—",
                    Cell(row,"title"),"بيع حضوري",Cell(row,"quantity"),Cell(row,"id")));
            total.Text=dashboardPosLoaded ? rows.Sum(s=>TradeAmount(Cell(s,"quantity")))+" قطعة" : "غير متاح";
            if(rows.Length==0) list.Children.Add(TradeText("لا توجد حركات متاحة"));
        }
        query.TextChanged+=(_,_)=>Filter();
        Filter();
        return TradeStack(StockHistory(),TradeColumns(TradeStack(TradeText("بحث بالصنف أو الفاتورة"),query),TradeRefresh()),
            TradeColumns(TradeCard("حركة المبيعات",list),TradeCard("إجمالي الصادر المعروض",total,
                TradeText("يشمل سجل المبيعات الفواتير غير المرتبطة بدفعات. لا تضف إجماليه إلى جدول الحركات."),
                TradeLink("تتبّع القطع","M54"),TradeLink("المخزون","M18"))));
    }

    internal static string SerialLabel(string? serial) =>
        string.IsNullOrWhiteSpace(serial) ? "—" : "•••• " + (serial.Length <= 4 ? serial : serial[^4..]);
    FrameworkElement SerialPage()
    {
        var entry=TradeInput("IMEI أو الرقم التسلسلي");
        var info=TradeText("أدخل معرّفًا من 6 إلى 32 حرفًا أو رقمًا");
        var list=TradeStack();
        foreach(var code in trade.Serials)
            list.Children.Add(TradeColumns(TradeText(SerialLabel(code)),TradeButton("حذف",()=>{
                trade.Serials.Remove(code); Navigate("M54",false);
            })));
        void Add()
        {
            var code=entry.Text.Trim().ToUpperInvariant();
            if(code.Length is <6 or >32 || !code.All(char.IsAsciiLetterOrDigit) || trade.Serials.Contains(code))
            { info.Text="المعرّف مكرر أو غير صالح";return; }
            if(int.TryParse(NormalizeDecimalInput(trade.Quantity),out var count) && count<=trade.Serials.Count)
            {info.Text="بلغت كمية الدفعة";return;}
            trade.Serials.Add(code);
            Navigate("M54",false);
        }
        entry.KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Enter) Add();};
        var search=TradeInput("بحث في الأرقام المسجلة");
        var history=TradeStack();
        void Draw()
        {
            history.Children.Clear();
            foreach(var row in OpsList("serials").Where(r=>(Cell(r,"serial")+" "+Cell(r,"invoice")+" "+Cell(r,"product")).Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)))
                history.Children.Add(TradeRow(false,Cell(row,"product"),Cell(row,"invoice"),SerialLabel(Cell(row,"serial"))));
            if(history.Children.Count==0)history.Children.Add(TradeText(merchantOps==null?"تعذّر تحميل السجل":"لا توجد تسلسلات مطابقة"));
        }
        search.TextChanged+=(_,_)=>Draw();Draw();
        return TradeStack(TradeColumns(TradeStack(TradeCard("مسح أو إدخال الرقم التسلسلي",entry,info,TradeButton("إضافة للدفعة",Add,true)),
            TradeCard("قطع مسودة الشراء",list)),TradeCard("تفاصيل الدفعة",TradeText(trade.Product),
                TradeText("مرجع الشراء  "+trade.PurchaseRef),TradeText($"عدد القطع   {trade.Serials.Count}",16,true),
                TradeLink("فاتورة الشراء","M51"),TradeLink("مطالبات الضمان","M55"))),TradeCard("تسلسلات الشراء المسجلة بالفرع",search,history));
    }

    FrameworkElement WarrantyPage()
    {
        var query=TradeInput("بحث بالفاتورة أو القطعة");
        var table=TradeStack();
        var detail=TradeStack();
        var picker=TradePicker("القسم","بطاقات الضمان","المطالبات");
        void List()
        {
            table.Children.Clear();detail.Children.Clear();
            var term=query.Text.Trim();
            if(picker.SelectedIndex==0)
            {
                table.Children.Add(TradeRow(true,"الفاتورة","الصنف","تاريخ البيع","التغطية"));
                foreach(var sale in BranchRows(liveMerchantPos).Where(x=>(Cell(x,"title")+" "+Cell(x,"id")).Contains(term,StringComparison.OrdinalIgnoreCase)))
                {
                    var row=TradeRow(false,Cell(sale,"id"),Cell(sale,"title"),MovementTime(sale)?.LocalDateTime.ToString("d")??"—","غير متاحة");
                    void Select()
                    {
                        detail.Children.Clear();
                        detail.Children.Add(TradeText(Cell(sale,"title"),12,true));
                        detail.Children.Add(TradeText(Cell(sale,"id")));
                        detail.Children.Add(Ribbon("لا تتوفر بطاقة ضمان أو شروط التغطية من الخادم","warn"));
                        detail.Children.Add(TradeButton("عرض الفاتورة",()=>{trade.InvoiceId=Cell(sale,"id");Navigate("M45");}));
                        detail.Children.Add(TradeButton("تسجيل مطالبة",()=>Claim(sale),true));
                    }
                    if(detail.Children.Count==0 || Cell(sale,"id")==trade.InvoiceId) Select();
                    row.Cursor=System.Windows.Input.Cursors.Hand;
                    row.MouseLeftButtonUp+=(_,_)=>Select();
                    table.Children.Add(row);
                }
            }
            else
            {
                table.Children.Add(TradeRow(true,"الفاتورة","الصنف","القطعة","تاريخ اكتشاف العيب","المسار"));
                foreach(var claim in trade.Claims.Where(c=>(c.Invoice+" "+c.Product+" "+c.Serial).Contains(term,StringComparison.OrdinalIgnoreCase)))
                {
                    var row=TradeRow(false,claim.Invoice,claim.Product,claim.Serial,claim.Discovered.ToString("d"),claim.Route);
                    void Select()
                    {
                        detail.Children.Clear();
                        detail.Children.Add(Ribbon("طلب فحص مسجل","info"));
                        detail.Children.Add(TradeText(claim.Issue));
                    }
                    if(detail.Children.Count==0) Select();
                    row.MouseLeftButtonUp+=(_,_)=>Select();
                    table.Children.Add(row);
                }
            }
            if(table.Children.Count==1)table.Children.Add(TradeText(picker.SelectedIndex==0?"لا توجد فواتير مطابقة":"لا توجد مطالبات في الفرع"));
        }
        void Claim(JsonObject sale)
        {
            var serial=TradeInput("الرقم التسلسلي");
            serial.FlowDirection=FlowDirection.LeftToRight;
            var issue=TradeInput("وصف العيب");
            issue.MinHeight=60;
            issue.AcceptsReturn=true;
            var action=TradePicker("الإجراء","فحص فني","طلب إصلاح","طلب استبدال");
            var date=new DatePicker{SelectedDate=DateTime.Today,DisplayDateEnd=DateTime.Today};
            System.Windows.Automation.AutomationProperties.SetName(date,"تاريخ اكتشاف العيب");
            var error=TradeText("",10,true,Wine);
            TradeDialog("تسجيل مطالبة",TradeStack(TradeText(Cell(sale,"title"),13,true),TradeText(Cell(sale,"id")),
                TradeText("الرقم التسلسلي"),serial,TradeText("وصف العيب"),issue,TradeText("تاريخ اكتشاف العيب"),date,
                TradeText("المسار المقترح"),action,error,TradeText("تسجيل للفحص دون اعتماد التغطية"),TradeButton("مراجعة المطالبة",()=>{
                    var code=serial.Text.Trim();
                    if(code.Length is <6 or >32 || string.IsNullOrWhiteSpace(issue.Text) || date.SelectedDate==null ||
                        date.SelectedDate<MovementTime(sale)?.LocalDateTime.Date || date.SelectedDate>DateTime.Today)
                    {error.Text="راجع التسلسل والوصف وتاريخ اكتشاف العيب";return;}
                    ReviewRecord(new(){["action"]="claim",["invoice"]=Cell(sale,"id"),["serial"]=code,["issue"]=issue.Text.Trim(),
                        ["route"]=action.Text,["date"]=DayText(date.SelectedDate.Value)},"تسجيل مطالبة",Cell(sale,"title")+" · "+SerialLabel(code)+" · "+action.Text,issue);
                },true)));
        }
        query.TextChanged+=(_,_)=>List();
        picker.SelectionChanged+=(_,_)=>List();
        List();
        return TradeStack(Equal(TradeStack(TradeText("بحث بالفاتورة أو القطعة"),query),TradeStack(TradeText("القسم"),picker),TradeLink("كشف الفواتير","M44")),
            TradeColumns(TradeCard("فواتير البيع ومطالبات الفرع",table),TradeCard("التفاصيل",detail)));
    }

    FrameworkElement ProfitPage()
    {
        var period=TradePicker("الفترة","كل الحركات المحملة","اليوم","الشهر الحالي");
        var statement=TradeStack();
        var metrics=TradeStack();
        var chart=TradeStack();
        void Calculate()
        {
            bool Include(JsonObject row) => period.SelectedIndex switch {
                1=> MovementTime(row)?.LocalDateTime.Date==DateTime.Today,
                2=> MovementTime(row)?.LocalDateTime.ToString("yyyyMM")==DateTime.Today.ToString("yyyyMM"),
                _=>true };
            var invoices=BranchRows(liveMerchantPos).Where(Include).ToArray();
            var sales=invoices.Sum(SaleAmount);
            var costs=StockRows("lots").ToDictionary(l=>Cell(l,"batch"),l=>TradeAmount(Cell(l,"cost")));
            var movements=StockRows("events").Where(e=>Cell(e,"action")=="sell").ToDictionary(e=>Cell(e,"reference"));
            bool complete=inventory!=null && invoices.All(s=>movements.ContainsKey(Cell(s,"id")));
            var cost=invoices.Where(s=>movements.ContainsKey(Cell(s,"id"))).Sum(s=>Units(s)*costs[Cell(movements[Cell(s,"id")],"batch")]);
            metrics.Children.Clear();
            chart.Children.Clear();
            metrics.Children.Add(Equal(AmountPanel("المبيعات الحضورية",Money(sales)),AmountPanel("تكلفة المباع",complete?Money(cost):"غير مكتملة"),
                AmountPanel("مجمل الربح",complete?Money(sales-cost):"—"),AmountPanel("صافي الربح","—")));
            chart.Children.Add(ComparisonBars(("المبيعات الحضورية",sales,"#223554")));
            statement.Children.Clear();
            statement.Children.Add(TradeRow(true,"البند","القيمة"));
            statement.Children.Add(TradeRow(false,"المبيعات الحضورية",dashboardPosLoaded ?
                Money(BranchRows(liveMerchantPos).Where(Include).Sum(SaleAmount)) : "غير متاحة"));
            statement.Children.Add(TradeRow(false,"دفعات الشراء",dashboardBatchesLoaded ?
                Money(BranchRows(liveMerchantBatches).Where(Include).Sum(BatchTotal)) : "غير متاحة"));
            statement.Children.Add(TradeRow(false,"تكلفة المبيعات المرتبطة بدفعات",Money(cost)));
            statement.Children.Add(TradeRow(false,"مرتجعات الشراء",Money(Records("return").Where(Include).Sum(r=>TradeAmount(Cell(r,"amount"))))));
            foreach(var line in new[]{"المصروفات","صافي الربح"})
                statement.Children.Add(TradeRow(false,line,"غير متاح"));
        }
        period.SelectionChanged+=(_,_)=>Calculate();
        Calculate();
        return TradeStack(TradeColumns(period,TradeRefresh()),metrics,Ribbon("بيانات التكلفة والمصروفات غير مكتملة · لا يمكن احتساب صافي الربح","warn"),
            TradeColumns(TradeCard("التفاصيل المالية",statement),TradeStack(chart,
                TradeText("دفعات الشراء قد تشمل بضاعة ما زالت في المخزون. يتطلب حساب الربح تكلفة القطع المباعة والمصروفات والمرتجعات."),
                TradeActions(TradeLink("تفاصيل المبيعات","M44"),TradeLink("المشتريات","M26"))),1));
    }

    FrameworkElement PromotionsPage()
    {
        var title=TradeInput("اسم العرض");
        var product=TradeInput("الصنف");
        var price=TradeInput("السعر الأصلي");
        var rate=TradeInput("نسبة الخصم");
        var kind=TradePicker("نوع الخصم","نسبة","مبلغ");
        var channel=TradePicker("قناة البيع","البيع الحضوري","مقطوب","كل القنوات");
        var sponsor=TradePicker("جهة التحمل","المتجر","المورد");
        var start=new DatePicker{SelectedDate=DateTime.Today};
        var end=new DatePicker{SelectedDate=DateTime.Today.AddDays(6)};
        System.Windows.Automation.AutomationProperties.SetName(start,"بداية العرض");
        System.Windows.Automation.AutomationProperties.SetName(end,"نهاية العرض");
        var net=TradeText("",16,true);
        var discount=TradeText("");
        var error=TradeText("",10,true,Wine);
        decimal? Calculate()
        {
            var value=TradeAmount(price.Text);
            var amount=TradeAmount(rate.Text);
            discount.Text="";
            error.Text="";
            if(value is <=0 or >1000000000000m || amount<=0 || amount>(kind.SelectedIndex==0?100:value))
            {net.Text="راجع السعر وقيمة الخصم";return null;}
            var reduction=kind.SelectedIndex==0?value*amount/100:amount;
            discount.Text="قيمة الخصم   "+Money(reduction);
            net.Text=Money(value-reduction);
            return value-reduction;
        }
        price.TextChanged+=(_,_)=>Calculate();
        rate.TextChanged+=(_,_)=>Calculate();
        kind.SelectionChanged+=(_,_)=>Calculate();
        Calculate();
        var list=TradeStack(TradeRow(true,"العرض","المنتج","بعد الخصم","البداية","النهاية","القناة","جهة التحمل"));
        foreach(var offer in trade.Offers)
            list.Children.Add(TradeRow(false,offer.Name,offer.Product,Money(offer.Price),offer.Start.ToString("d"),offer.End.ToString("d"),offer.Channel,offer.Sponsor));
        void Save()
        {
            if(Calculate() is not decimal amount)return;
            var name=title.Text.Trim();
            var item=product.Text.Trim();
            if(name=="" || item=="" || start.SelectedDate is not DateTime first || end.SelectedDate is not DateTime last || last<first)
            {error.Text="أكمل اسم العرض والصنف وراجع تاريخ البداية والنهاية";return;}
            var collision=trade.Offers.FirstOrDefault(o=>o.Product.Equals(item,StringComparison.OrdinalIgnoreCase) &&
                o.Start<=last && first<=o.End && (o.Channel==channel.Text || o.Channel=="كل القنوات" || channel.SelectedIndex==2));
            if(collision.Name!=null)
            {error.Text=$"يوجد عرض آخر للصنف في هذه الفترة · {collision.Name} · {collision.Start:d} – {collision.End:d}";return;}
            ReviewRecord(new(){["action"]="offer",["name"]=name,["product"]=item,["price"]=DecimalText(amount),["start"]=DayText(first),
                ["end"]=DayText(last),["channel"]=channel.Text,["sponsor"]=sponsor.Text},"حفظ مسودة العرض",
                $"{name} · {item} · {Money(amount)}\n{first:d} – {last:d} · {channel.Text} · {sponsor.Text}\nلا يتم نشر الخصم تلقائيًا.");
        }
        return TradeStack(TradeColumns(TradeCard("عرض جديد",Equal(TradeStack(TradeText("اسم العرض"),title),TradeStack(TradeText("الصنف"),product)),
            Equal(TradeStack(TradeText("قناة البيع"),channel),TradeStack(TradeText("جهة التحمل"),sponsor)),
            Equal(TradeStack(TradeText("السعر الأصلي"),price),TradeStack(TradeText("نوع الخصم"),kind),TradeStack(TradeText("القيمة"),rate)),
            Equal(TradeStack(TradeText("البداية"),start),TradeStack(TradeText("النهاية"),end))),
            TradeCard("معاينة السعر",TradeText(liveSelectedBranch!.Label),discount,net,TradeText("لن يطبّق الخصم على نقطة البيع"),error,
                TradeButton("مراجعة",Save,true))),TradeCard("مسودات الفرع",list));
    }

    FrameworkElement SyncPage()
    {
        Border Status(string title,bool loaded,int count)=>TradeRow(false,title,loaded ? "تم التحميل" : "غير متاح",loaded ? count.ToString() : "—");
        return TradeColumns(TradeStack(TradeCard("نتائج آخر تحميل للفرع",TradeRow(true,"المصدر","حالة البيانات","السجلات"),
                Status("الطلبات",dashboardOrdersLoaded,BranchRows(liveMerchantOrders).Count()),
                Status("فواتير البيع",dashboardPosLoaded,BranchRows(liveMerchantPos).Count()),
                Status("دفعات الشراء",dashboardBatchesLoaded,BranchRows(liveMerchantBatches).Count()),
                Status("أرصدة المخزون",inventory!=null,StockRows("lots").Length),Status("سجلات الفرع",merchantOps!=null,OpsList("records").Length)),
            RetryPanel()),
            TradeCard("جلسة التاجر",TradeText(liveSelectedBranch!.Label,14,true),TradeRefresh(),
                TradeText("التحديث يعيد قراءة الأرصدة دون تكرار الكتابة. لا يُعتمد بيع جديد دون اتصال.")));
    }
}

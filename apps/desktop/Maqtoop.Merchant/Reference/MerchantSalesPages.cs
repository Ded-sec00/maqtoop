using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    Button TradeRefresh(string label="تحديث") => TradeButton(label, () => _ = RunLiveActionAsync(ReloadTradeAsync));

    FrameworkElement OrderSharePage()
    {
        var orders = BranchRows(liveMerchantOrders).ToArray();
        if (!dashboardOrdersLoaded || orders.Length == 0)
            return TradeCard(dashboardOrdersLoaded ? "لا توجد حصص مسجلة لهذا الفرع" : "تعذّر تحميل الحصص",TradeRefresh());
        var order = orders.FirstOrDefault(o => Cell(o,"orderId") == trade.OrderId) ?? orders[0];
        var picker = TradePicker("رقم الطلب",orders.Select(o => Cell(o,"orderId")).ToArray());
        picker.SelectedIndex = Array.IndexOf(orders,order);
        picker.SelectionChanged += (_,_) => {
            trade.OrderId = picker.SelectedItem?.ToString();
            Navigate("M43",false);
        };
        var delivered = order["delivered"]?.GetValue<bool>() == true;
        var picked = delivered || order["pickedUp"]?.GetValue<bool>() == true;
        var state = delivered ? "استلمه العميل" : picked ? "مع المندوب" : "بانتظار الاستلام";
        var checklist = TradeStack();
        var ready=Records("ready").Any(r=>Cell(r,"order")==Cell(order,"orderId"));
        foreach (var label in new[]{"مطابقة الصنف","مراجعة الرقم التسلسلي","تغليف الطرد"})
            checklist.Children.Add(new CheckBox { Content = label, IsEnabled = !picked && !ready, IsChecked=ready, Margin = new Thickness(0,6,0,6) });
        var progress = TradeText(ready?"تم تسجيل الجاهزية":picked?"استلم المندوب الطرد دون تسجيل قائمة التجهيز.":"أكمل القائمة لتأكيد الجاهزية");
        var amount = order["payable"] == null ? "—" : Money(TradeAmount(Cell(order,"payable")));
        return TradeStack(TradeColumns(TradeStack(TradeText("رقم الطلب"),picker),TradeRefresh()),
            Equal(DashboardCard("الدفع",Cell(order,"paymentMethod")=="cod"?"عند الاستلام":"مسبق",null,"i-card","#E7FAF1",Green),
                DashboardCard("التجهيز",ready?"تم التجهيز":picked?"لم تُسجّل الجاهزية":"قيد التجهيز",null,"i-box","#EBF4FF","#1760B1"),
                DashboardCard("التسليم",state,null,"i-truck","#FFF4D6","#946000"),
                DashboardCard("المستحق",amount,null,"i-wallet","#FFF4D6","#946000")),
            TradeColumns(TradeStack(
                TradeCard("منتجات الحصة",TradeRow(true,"المنتج","السعر","التوريد"),
                    TradeRow(false,Cell(order,"skuName"),Cell(order,"price"),Cell(order,"supply"))),
                TradeCard("تجهيز القطعة",checklist,progress,picked || ready ? new Border() : TradeButton("مراجعة التجهيز",() => {
                    var done = checklist.Children.OfType<CheckBox>().Count(c => c.IsChecked == true);
                    if(done!=3 || picked || ready){progress.Text=ready?"تم تسجيل الجاهزية":$"اكتمل {done} من 3";return;}
                    ReviewRecord(new(){["action"]="ready",["order"]=Cell(order,"orderId")},"تأكيد الجاهزية",Cell(order,"skuName")+" · "+Cell(order,"orderId"));
                }))),
                TradeStack(TradeCard("مسار التسليم",TradeText(Cell(order,"branchName")),TradeText(state,14,true),
                    TradeButton("سجل التنفيذ",()=>ShowLiveMessage("سجل التنفيذ",state))),
                    TradeCard("ملخص المستحق",TradeText("العمولة   " + Cell(order,"fee")),
                        TradeText("صافي المستحق",11),TradeText(amount,18,true),
                        TradeText("توقيت الإتاحة يخضع لتأكيد جهة الاستلام.")))));
    }

    FrameworkElement SalesListPage()
    {
        var query = TradeInput("رقم الفاتورة أو الصنف",trade.Search);
        var period=TradePicker("الفترة","كل الفترات","اليوم","آخر 7 أيام","الشهر الحالي");
        period.SelectedIndex=trade.Period;
        bool InPeriod(JsonObject row)
        {
            var date=MovementTime(row)?.LocalDateTime.Date;
            return trade.Period switch {1=>date==DateTime.Today,2=>date>=DateTime.Today.AddDays(-6) && date<=DateTime.Today,
                3=>date?.ToString("yyyyMM")==DateTime.Today.ToString("yyyyMM"),_=>true};
        }
        var list = TradeStack();
        var summary = TradeText("",13,true);
        var details = TradeStack();
        var side=TradeCard("ملخص الفاتورة",details);

        void Filter()
        {
            trade.Search = query.Text.Trim();
            var rows = BranchRows(liveMerchantPos).Where(InPeriod).Where(row =>
                Cell(row,"id").Contains(trade.Search,StringComparison.OrdinalIgnoreCase) ||
                Cell(row,"title").Contains(trade.Search,StringComparison.OrdinalIgnoreCase)).ToList();
            list.Children.Clear();
            details.Children.Clear();
            side.Visibility=rows.Count==0?Visibility.Collapsed:Visibility.Visible;
            if (!dashboardPosLoaded || rows.Count == 0)
            {
                summary.Text = dashboardPosLoaded ? TradeScenarios[44].Empty : "تعذّر تحميل الفواتير";
                return;
            }
            summary.Text = $"{rows.Count} فاتورة  ·  الإجمالي {Money(rows.Sum(SaleAmount))}";
            void Select(JsonObject sale)
            {
                SelectTradeSale(Cell(sale,"id"));
                details.Children.Clear();
                details.Children.Add(TradeText(trade.InvoiceId!,11,true));
                details.Children.Add(TradeText(Cell(sale,"title")));
                details.Children.Add(Pairs("الفرع|"+liveSelectedBranch!.Label,"طريقة الدفع|نقدي"));
                foreach(var button in list.Children.OfType<Button>())
                {
                    if(button.Content is not Border line) continue;
                    var active=ReferenceEquals(button.Tag,sale);
                    line.Background=active ? ColorBrush("#FFF3F5") : Brushes.White;
                    line.BorderThickness=new Thickness(0,0,active?2:0,1);
                    line.BorderBrush=ColorBrush(active ? Wine : "#EDF0F4");
                }
                details.Children.Add(TradeText("الكمية   " + Cell(sale,"quantity")));
                details.Children.Add(TradeText(Money(SaleAmount(sale)),17,true));
                details.Children.Add(TradeLink("فتح الفاتورة","M45",true));
            }
            list.Children.Add(TradeRow(true,"الفاتورة","التاريخ","القطع","المبلغ","الإجراء"));
            foreach (var sale in rows)
            {
                var line = TradeRow(false,Cell(sale,"id"),MovementTime(sale)?.LocalDateTime.ToString("dd/MM HH:mm") ?? "—",
                    Cell(sale,"quantity"),Money(SaleAmount(sale)),"عرض");
                var button = new Button { Content = line, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Background = Brushes.White, BorderThickness = new Thickness(0) };
                button.Tag=sale;
                button.Click += (_,_) => Select(sale);
                list.Children.Add(button);
            }
            Select(rows.FirstOrDefault(x=>Cell(x,"id")==trade.InvoiceId) ?? rows[0]);
        }
        query.TextChanged += (_,_) => Filter();
        period.SelectionChanged+=(_,_)=>{trade.Period=period.SelectedIndex;Filter();};
        Filter();
        return TradeStack(MerchantWorkspaceCard(Equal(TradeStack(TradeText("رقم الفاتورة أو الصنف"),query),
            TradeStack(TradeText("الفترة"),period),TradeButton("مسح الفلاتر",()=>{query.Clear();period.SelectedIndex=0;}),
            TradeActions(TradeRefresh(),TradeLink("بيع جديد","M17",true)))),
            MerchantWorkspaceCard(summary),TradeColumns(TradeCard("فواتير الفرع",list),side));
    }

    JsonObject? SelectedSale() => dashboardPosLoaded
        ? BranchRows(liveMerchantPos).FirstOrDefault(s=>Cell(s,"id")==trade.InvoiceId) : null;

    FrameworkElement SaleDetailsPage()
    {
        var sale = SelectedSale();
        if (sale == null) return TradeCard("اختر فاتورة من كشف الفرع",TradeLink("كشف الفواتير","M44",true));
        return TradeStack(TradeActions(TradeLink("العودة إلى الفواتير","M44"),TradeLink("بدء مرتجع","M46"),
                TradeButton("طباعة",()=>ShowLocalInvoice(sale),true)),
            TradeText($"فاتورة {trade.InvoiceId}   ·   {MovementTime(sale)?.LocalDateTime:g}",14,true),
            TradeColumns(TradeCard("بنود الفاتورة",TradeRow(true,"الصنف","الكمية","سعر الوحدة","الإجمالي"),
                TradeRow(false,Cell(sale,"title"),Cell(sale,"quantity"),Cell(sale,"unitAmount"),Money(SaleAmount(sale))),
                TradeLink("عرض الضمانات","M55")),
                TradeCard("ملخص الدفع",Ribbon("بيع نقدي"),Pairs("الفرع|"+liveSelectedBranch!.Label,"عدد القطع|"+Cell(sale,"quantity")),new Separator(),TradeText("الإجمالي"),
                    TradeText(Money(SaleAmount(sale)),18,true))));
    }

    FrameworkElement SaleReturnPage()
    {
        var sale = SelectedSale();
        if (sale == null) return TradeCard("اختر الفاتورة الأصلية",TradeLink("كشف الفواتير","M44",true));
        var units = TradeInput("الكمية الحالية",trade.ReturnUnits);
        units.TextChanged+=(_,_)=>trade.ReturnUnits=units.Text;
        var reason = TradePicker("سبب المعالجة","عيب في المنتج","عدم مطابقة","أخرى");
        var note = TradeInput("وصف المشكلة",trade.Issue);
        note.TextChanged+=(_,_)=>trade.Issue=note.Text;
        var route = TradePicker("الإجراء المقترح","إحالة لفحص الضمان","طلب استبدال");
        route.SelectedIndex=trade.ReturnRoute;
        reason.SelectedIndex=trade.ReturnReason;
        route.SelectionChanged+=(_,_)=>trade.ReturnRoute=route.SelectedIndex;
        reason.SelectionChanged+=(_,_)=>trade.ReturnReason=reason.SelectedIndex;
        var estimate = TradeText("",15,true);
        void Estimate() => estimate.Text = int.TryParse(NormalizeDecimalInput(units.Text),out var n) && n>0 && n<=TradeAmount(Cell(sale,"quantity"))
            ? Money(n*TradeAmount(Cell(sale,"unitAmount"))) : "راجع الكمية";
        units.TextChanged+=(_,_)=>Estimate();
        Estimate();
        var previous=Records("exchange").Where(r=>Cell(r,"invoice")==Cell(sale,"id") && Cell(r,"state") is not ("rejected" or "cancelled")).Sum(r=>Units(r));
        var status = TradeText($"قيد المعالجة {previous} · المتبقي {Units(sale)-previous}");
        units.TextChanged+=(_,_)=>status.Text=$"قيد المعالجة {previous} · المتبقي {Units(sale)-previous}";
        void Inspect()
        {
            if (!int.TryParse(NormalizeDecimalInput(units.Text),out var count) || count < 1 || count > Units(sale)-previous)
            {
                status.Text = "أدخل كمية صحيحة ضمن الكمية المباعة";
                return;
            }
            var serial = TradeInput("الرقم التسلسلي",trade.ReturnSerial);
            serial.TextChanged+=(_,_)=>trade.ReturnSerial=serial.Text;
            var condition = TradePicker("حالة القطعة","يحتاج إلى فحص فني","سليم","تالف");
            condition.SelectedIndex=trade.ReturnCondition;
            condition.SelectionChanged+=(_,_)=>trade.ReturnCondition=condition.SelectedIndex;
            TradeDialog("فحص القطعة",TradeStack(TradeText(Cell(sale,"title"),15,true),
                TradeText("الرقم التسلسلي"),serial,condition,
                TradeText("تسجيل طلب للفحص دون رد نقدي أو إعادة القطعة للمخزون المتاح."),
                TradeButton("مراجعة الإجراء",()=>ReviewRecord(new(){["action"]="exchange",["invoice"]=Cell(sale,"id"),["quantity"]=count,
                    ["issue"]=reason.Text+" "+note.Text.Trim(),["route"]=route.SelectedIndex==0?"inspection":"replacement",["condition"]=condition.Text,
                    ["serial"]=serial.Text.Trim()},"تسجيل طلب فحص", $"{route.Text} · {reason.Text} · {count} قطعة · {estimate.Text}\n{condition.Text} · {note.Text}",serial),true)));
        }
        return TradeStack(TradeText("فاتورة " + trade.InvoiceId),TradeRow(true,"تحديد البنود","فحص القطعة","مراجعة الإجراء"),
            TradeColumns(TradeCard("بنود الفاتورة",TradeRow(true,"الصنف","المباع","قيمة البيع"),
                TradeRow(false,Cell(sale,"title"),Cell(sale,"quantity"),Money(SaleAmount(sale))),
                TradeText("الكمية الحالية"),units,TradeText("سبب المعالجة"),reason,TradeText("وصف المشكلة"),note),
                TradeCard("الإجراء المقترح",route,TradeText("قيمة القطع المحددة"),estimate,status,
                    TradeActions(TradeButton("متابعة",Inspect,true),TradeLink("إلغاء","M45")))));
    }
}

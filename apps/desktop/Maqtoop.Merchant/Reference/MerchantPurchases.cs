using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    FrameworkElement ContactsPage(bool customers)
    {
        var contacts=customers ? trade.Customers : trade.Suppliers;
        var entries=contacts.ToList();
        if(!customers && dashboardBatchesLoaded)
            entries.AddRange(BranchRows(liveMerchantBatches).Select(b=>Cell(b,"supplierName")).Distinct().Where(n=>!contacts.Any(c=>c.Name==n)).Select(n=>(n,"—")));
        var query=TradeInput("الاسم أو الهاتف");
        var list=TradeStack();
        var details=TradeStack();
        void Select(string name,string phone)
        {
            details.Children.Clear();
            details.Children.Add(TradeText(name,15,true));
            details.Children.Add(TradeText("الهاتف   "+phone));
            if(!customers)
            {
                trade.Supplier=name;
                if(trade.SupplierInfo.TryGetValue(name,out var info))
                    details.Children.Add(Pairs("جهة الاتصال|"+info.Contact,"المدينة|"+info.City,"العنوان|"+info.Address,"شروط الدفع|"+info.Terms,"ملاحظة داخلية|"+info.Note));
                details.Children.Add(TradeLink("كشف الحساب","M50",true));
                details.Children.Add(TradeButton("شراء جديد",()=>{ trade.PurchaseName=name; Navigate("M51"); }));
            }
            else
            {
                details.Children.Add(TradeText(trade.CustomerNotes.GetValueOrDefault(name,"")));
                details.Children.Add(TradeText("ربط الفواتير وحساب العميل غير متاح بعد"));
            }
        }
        void Filter()
        {
            list.Children.Clear();
            details.Children.Clear();
            foreach(var (name,phone) in entries.Where(x=>(x.Name+" "+x.Phone).Contains(query.Text.Trim(),StringComparison.OrdinalIgnoreCase)))
            {
                if(list.Children.Count==0) Select(name,phone);
                list.Children.Add(TradeColumns(TradeRow(false,name,phone),TradeButton("التفاصيل",()=>Select(name,phone))));
            }
            if(list.Children.Count==0) list.Children.Add(TradeText("لا توجد نتائج"));
        }
        void Add()
        {
            var name=TradeInput("الاسم");
            var phone=TradeInput("الهاتف");
            var error=TradeText("");
            var contact=TradeInput("جهة الاتصال");
            var address=TradeInput("العنوان");
            var city=TradeInput("المدينة");
            var terms=TradePicker("شروط الدفع","نقدي","آجل 30 يومًا","آجل 60 يومًا");
            var note=TradeInput("ملاحظة داخلية");
            TradeDialog(customers ? "إضافة عميل" : "إضافة مورد",TradeStack(TradeText(liveSelectedBranch!.Label),
                Equal(TradeStack(TradeText("الاسم"),name),TradeStack(TradeText(customers?"الهاتف (اختياري)":"الهاتف"),phone)),
                customers?new Border():TradeStack(Equal(TradeStack(TradeText("جهة الاتصال"),contact),TradeStack(TradeText("المدينة"),city)),
                    Equal(TradeStack(TradeText("العنوان"),address),TradeStack(TradeText("شروط الدفع"),terms)),TradeText("العملة   ·   ريال يمني")),
                TradeText("ملاحظة داخلية"),note,error,
                TradeText("سيُحفظ السجل في هذا الفرع"),TradeButton("مراجعة الحفظ",()=>{
                    var n=name.Text.Trim();
                    var p=NormalizeDecimalInput(phone.Text.Trim());
                    if(n.Length<2 || ((!customers || p!="") && (p.Length is <7 or >15 || !p.All(char.IsDigit))))
                    { error.Text="راجع الاسم ورقم الهاتف"; return; }
                    if(contacts.Any(x=>x.Phone==p && p!="" || x.Name==n))
                    { error.Text="يوجد سجل بنفس الاسم أو الهاتف";error.Foreground=ColorBrush(Wine);return; }
                    var data=new JsonObject {["action"]=customers?"customer":"supplier",["name"]=n,["phone"]=p,["note"]=note.Text.Trim()};
                    if(!customers)
                    {
                        data["contact"]=contact.Text.Trim();data["city"]=city.Text.Trim();
                        data["address"]=address.Text.Trim();data["terms"]=terms.Text;
                    }
                    ReviewRecord(data,customers?"حفظ العميل":"حفظ المورد",n+" · "+p,name);
                },true)));
        }
        query.TextChanged+=(_,_)=>Filter();
        Filter();
        return TradeStack(TradeColumns(TradeStack(TradeText("بحث بالاسم أو الهاتف"),query),
            TradeButton(customers ? "إضافة عميل" : "إضافة مورد",Add,true)),
            TradeColumns(TradeCard(customers ? "عملاء الفرع" : "موردو الفرع",list),
            TradeCard("الملف المحدد",details)));
    }

    static decimal BatchTotal(JsonObject b)=>TradeAmount(Cell(b,"quantity"))*TradeAmount(Cell(b,"unitCost"));

    FrameworkElement SupplierLedgerPage()
    {
        var batches=BranchRows(liveMerchantBatches).ToArray();
        if(!dashboardBatchesLoaded || batches.Length==0)
            return TradeCard("لا توجد دفعات متاحة للعرض",TradeRefresh(),TradeLink("الموردون","M49"));
        var names=batches.Select(b=>Cell(b,"supplierName")).Concat(trade.Suppliers.Select(s=>s.Name)).Distinct().ToArray();
        var picker=TradePicker("المورد",names);
        picker.SelectedIndex=Math.Max(0,Array.IndexOf(names,trade.Supplier));
        picker.SelectionChanged+=(_,_)=>{trade.Supplier=picker.SelectedItem?.ToString(); Navigate("M50",false);};
        var rows=batches.Where(b=>Cell(b,"supplierName")==picker.SelectedItem?.ToString()).ToList();
        var list=TradeStack(TradeRow(true,"التاريخ","الفاتورة","الكمية","القيمة"));
        foreach(var b in rows)
            list.Children.Add(TradeRow(false,MovementTime(b)?.LocalDateTime.ToString("d") ?? "—",Cell(b,"invoiceRef"),Cell(b,"quantity"),Money(BatchTotal(b))));
        return TradeStack(TradeColumns(picker,TradeRefresh()),Equal(AmountPanel("الرصيد الافتتاحي","—"),
            AmountPanel("إجمالي المشتريات",Money(rows.Sum(BatchTotal))),AmountPanel("مرتجعات المورد",Money(Records("return").Where(r=>Cell(r,"supplier")==picker.Text).Sum(r=>TradeAmount(Cell(r,"amount"))))),AmountPanel("المتبقي للمورد","—")),
            TradeCard("حركات الشراء",list,TradeText("لا تتوفر المدفوعات أو الرصيد المستحق."),TradeActions(TradeLink("الموردون","M49"),TradeLink("مرتجع شراء","M52"))));
    }

    FrameworkElement PurchasePage()
    {
        TextBox Field(string label,string initial,Action<string> change)
        {
            var field=TradeInput(label,initial);
            field.TextChanged+=(_,_)=>change(field.Text.Trim());
            return field;
        }
        var total=TradeText("",18,true);
        bool Update()
        {
            var valid=int.TryParse(NormalizeDecimalInput(trade.Quantity),out var count) && count>0 && TradeAmount(trade.Cost) is >0 and <=1000000000000m;
            total.Text=valid ? Money(count*TradeAmount(trade.Cost)) : "راجع الكمية والتكلفة";
            return valid;
        }
        Update();
        var status=TradeText("تُضاف الدفعة باسم الصنف إلى المخزون. تُحفظ تسلسلات الشراء مع الدفعة إن أُدخلت.");
        return TradeStack(TradeCard("بيانات الفاتورة",TradeColumns(
            TradeStack(TradeText("المورد"),Field("المورد",trade.PurchaseName,v=>trade.PurchaseName=v)),
            TradeStack(TradeText("رقم فاتورة المورد"),Field("رقم الفاتورة",trade.PurchaseRef,v=>trade.PurchaseRef=v)),1),
            TradeActions(TradeText("الفرع    "+liveSelectedBranch!.Label+"     ·     العملة    ر.ي"),TradeLink("دليل الموردين","M49"))),
            TradeColumns(TradeCard("بند الشراء",TradeText("اسم الصنف"),Field("الصنف",trade.Product,v=>trade.Product=v),
                TradeColumns(TradeStack(TradeText("الكمية"),Field("الكمية",trade.Quantity,v=>{trade.Quantity=v;Update();})),
                    TradeStack(TradeText("تكلفة الوحدة"),Field("التكلفة",trade.Cost,v=>{trade.Cost=v;Update();})),1),
                TradeLink($"الأرقام التسلسلية ({trade.Serials.Count})","M54")),
            TradeCard("إجمالي الدفعة",total,status,TradeButton("مراجعة التسجيل في الخادم",()=>{
                if(!Update() || trade.Product.Trim()=="" || trade.PurchaseName=="" || trade.PurchaseRef=="")
                {status.Text="أكمل بيانات الصنف والمورد والفاتورة والكمية والتكلفة";return;}
                if(BranchRows(liveMerchantBatches).Any(b=>Cell(b,"invoiceRef")==trade.PurchaseRef && Cell(b,"supplierName")==trade.PurchaseName))
                {status.Text="رقم الفاتورة مستخدم لدى هذا المورد";status.Foreground=ColorBrush(Wine);return;}
                if(trade.Serials.Count>0 && trade.Serials.Count!=int.Parse(NormalizeDecimalInput(trade.Quantity)))
                {status.Text="راجع عدد الأرقام التسلسلية قبل المتابعة";return;}
                ShowQuickPosOrBatchDialog(true);
            },true),TradeLink("سجل المشتريات","M26"))));
    }

    FrameworkElement PurchaseReturnPage()
    {
        var rows=BranchRows(liveMerchantBatches).ToArray();
        if(!dashboardBatchesLoaded || rows.Length==0) return TradeCard("اختر دفعة شراء مسجلة أولاً",TradeLink("شراء جديد","M51"),TradeRefresh());
        var picker=TradePicker("دفعة الشراء",rows.Select(b=>Cell(b,"invoiceRef")+" · "+Cell(b,"supplierName")).ToArray());
        picker.SelectedIndex=Math.Max(0,Array.FindIndex(rows,b=>Cell(b,"id")==trade.Batch));
        picker.SelectionChanged+=(_,_)=>{if(picker.SelectedIndex>=0){trade.Batch=Cell(rows[picker.SelectedIndex],"id");Navigate("M52",false);}};
        var row=rows[picker.SelectedIndex];
        var lot=StockRows("lots").FirstOrDefault(l=>Cell(l,"batch")==Cell(row,"id"));
        var prior=Records("return").Where(r=>Cell(r,"batch")==Cell(row,"id")).Sum(r=>Units(r));
        var limit=lot==null?0:Math.Min(Units(lot),Units(row)-prior);
        var qty=TradeInput("كمية المرتجع","1");
        var reason=TradePicker("السبب","تالف","اختلاف المواصفات","نقص الملحقات");
        var sum=TradeText("",16,true);
        bool Update()
        {
            var ok=int.TryParse(NormalizeDecimalInput(qty.Text),out var count) && count>0 && count<=limit;
            sum.Text=ok ? Money(count*TradeAmount(Cell(row,"unitCost"))) : "كمية غير صالحة";
            return ok;
        }
        qty.TextChanged+=(_,_)=>Update();
        Update();
        return TradeColumns(TradeCard("فاتورة المصدر",picker,TradeRow(true,"الكمية الأصلية","تكلفة الوحدة"),
            TradeRow(false,Cell(row,"quantity"),Cell(row,"unitCost")),TradeText("كمية المرتجع"),qty,TradeText("السبب"),reason),
            TradeCard("قيمة المرتجع",sum,TradeText($"المرتجع سابقًا {prior} · المتاح للإرجاع {limit}"),
                lot==null?TradeLink("ربط دفعة الشراء","M18"):TradeButton("مراجعة المرتجع",()=>{
                    if(Update()) ReviewRecord(new(){["action"]="return",["batch"]=Cell(row,"id"),["version"]=Units(lot,"version"),
                        ["quantity"]=int.Parse(NormalizeDecimalInput(qty.Text)),["reason"]=reason.Text},"تأكيد تسليم المرتجع للمورد",
                        $"{picker.Text} · {qty.Text} قطعة · {sum.Text} · {reason.Text}\nسيُخصم المرتجع من المخزون دون تسجيل قبض نقدي.");
                },true)));
    }
}

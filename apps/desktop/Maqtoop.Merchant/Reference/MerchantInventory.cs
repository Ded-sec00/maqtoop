using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Maqtoop.Desktop.Core;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    JsonObject? inventory;
    string stockBatch="", stockNotice="";
    JsonObject[] StockRows(string name) => inventory?["branchId"]?.ToString()==liveSelectedBranch?.Id &&
        inventory?[name] is JsonArray rows ? rows.OfType<JsonObject>().ToArray() : [];
    static int Units(JsonObject row,string key="quantity")=>row[key]!.GetValue<int>();
    static string StockStatus(string state)=>state switch
    {
        "pending"=>"قيد الانتظار","received"=>"مستلم","approved"=>"معتمد","cancelled"=>"ملغي","rejected"=>"مرفوض",
        "return"=>"مرتجع شراء","purchase"=>"شراء","assign"=>"رصيد افتتاحي","send"=>"تحويل صادر","receive"=>"تحويل وارد",
        "cancel"=>"إلغاء تحويل","reject"=>"إعادة تحويل","approve"=>"تسوية","sell"=>"بيع نقدي",_=>state
    };
    string BranchName(string id)=>liveBranches.FirstOrDefault(b=>b.Id==id)?.Label ?? "فرع آخر";
    static string LotName(JsonObject lot)=>Cell(lot,"product")+"  ·  "+Cell(lot,"invoice")+"  ·  "+Units(lot)+" قطعة";
    static string Difference(int n)=>n==0?"مطابق":n>0?"زيادة "+n:"عجز "+(-n);

    (string Branch,JsonObject[] Rows)? saleAvailability;

    FrameworkElement AvailableSaleProducts()
    {
        if(saleAvailability is not {} available || available.Branch!=liveSelectedBranch?.Id)
            return TradeCard("تعذّر تحميل أصناف نقطة البيع",TradeRefresh("إعادة المحاولة"));
        var list=TradeStack();
        // Multiple warranties can point to the same stock. Never sum their available quantities.
        foreach(var product in available.Rows.GroupBy(row=>(Cell(row,"submissionId"),Cell(row,"available"))))
            list.Children.Add(TradeRow(false,Cell(product.First(),"title"),"المتاح للبيع: "+product.Key.Item2));
        if(list.Children.Count==0)list.Children.Add(TradeText("لا توجد أصناف متاحة للبيع حاليًا."));
        return TradeCard("أصناف نقطة البيع في هذا الفرع",
            TradeText("هذه الكميات تخص عروض البيع. لا تُجمع مع أرصدة دفعات الشراء.",12),
            new ScrollViewer { Content=list,MaxHeight=156,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
    }

    void InventoryPage(StackPanel root,string id)
    {
        if(trade.Loading){root.Children.Add(TradeCard("جارٍ تحديث الأرصدة…"));return;}
        if(inventory?["branchId"]?.ToString()!=liveSelectedBranch!.Id || trade.LoadFailed)
        {
            root.Children.Add(TradeCard("تعذّر تحميل مخزون الفرع",TradeText("تحقق من الاتصال وصلاحية الفرع ثم أعد المحاولة."),TradeRefresh("إعادة المحاولة")));
            return;
        }
        if(stockNotice!=""){root.Children.Add(TradeText(stockNotice,12,true,Green)); stockNotice="";}
        var lots=StockRows("lots");
        var requests=StockRows("requests");
        var pending=requests.Where(r=>Cell(r,"state")=="pending").ToArray();
        var transfers=pending.Where(r=>r["to"]!=null).ToArray();
        var incoming=transfers.Where(r=>Cell(r,"to")==liveSelectedBranch.Id).Sum(r=>(long)Units(r));
        var outgoing=transfers.Where(r=>Cell(r,"from")==liveSelectedBranch.Id).Sum(r=>(long)Units(r));
        root.Children.Add(Equal(AmountPanel("المتاح في الدفعات",lots.Sum(r=>(long)Units(r)).ToString("N0"),true),
            AmountPanel("في الطريق إلى الفرع",incoming.ToString()),AmountPanel("صادر قيد النقل",outgoing.ToString()),
            AmountPanel("جرد بانتظار القرار",pending.Count(r=>r["to"]==null).ToString())));
        if(id=="M18")
        {
            if(localDemoMode)root.Children.Add(AvailableSaleProducts());
            var query=TradeInput("بحث في سجلات الفرع");
            var filter=TradePicker("حالة المخزون","كل الدفعات","متاحة","نافدة");
            var list=TradeStack();
            int page=0;
            void Draw()
            {
                list.Children.Clear();
                var rows=lots.Where(r=>(LotName(r)+" "+Cell(r,"supplier")+" "+Cell(r,"batch")).Contains(query.Text.Trim(),StringComparison.OrdinalIgnoreCase)
                    && (filter.SelectedIndex==0 || (Units(r)>0)==(filter.SelectedIndex==1))).ToArray();
                list.Children.Add(TradeColumns(TradeRow(true,"الصنف","الفاتورة","المورد","المتاح","تكلفة الوحدة"),TradeText("إجراءات الدفعة",10,true),3));
                foreach(var row in rows.Skip(page*8).Take(8))
                {
                    var details=TradeButton("تفاصيل",()=>ShowLot(row));
                    var move=TradeButton("تحويل",()=>{stockBatch=Cell(row,"batch");Navigate("M19");});
                    move.IsEnabled=Units(row)>0;
                    list.Children.Add(TradeColumns(TradeRow(false,Cell(row,"product"),Cell(row,"invoice"),Cell(row,"supplier"),
                        Units(row).ToString(),Money(TradeAmount(Cell(row,"cost")))),TradeActions(details,move,
                        TradeButton("جرد",()=>{stockBatch=Cell(row,"batch");Navigate("M38");})),3));
                }
                if(rows.Length==0)list.Children.Add(TradeText(lots.Length==0?"لم تُربط دفعات بهذا الفرع بعد. سجّل واردًا أو اربط فاتورة سابقة.":"لا توجد نتائج مطابقة"));
                var previous=TradeButton("السابق",()=>{page--;Draw();});
                var next=TradeButton("التالي",()=>{page++;Draw();});
                previous.IsEnabled=page>0; next.IsEnabled=(page+1)*8<rows.Length;
                list.Children.Add(TradeActions(TradeText($"{rows.Length} دفعة  ·  صفحة {page+1}"),previous,next));
            }
            query.TextChanged+=(_,_)=>{page=0;Draw();};filter.SelectionChanged+=(_,_)=>{page=0;Draw();};Draw();
            root.Children.Add(TradeCard("أرصدة الدفعات",TradeColumns(TradeStack(TradeText("بحث بالصنف أو المورد أو الفاتورة"),query),
                TradeStack(TradeText("الحالة"),filter)),list,TradeActions(TradeLink("سجل حركة الصنف","M53"),TradeLink("المشتريات","M26"),
                TradeLink("تتبّع القطع","M54"),TradeButton("تسجيل دفعة مختصرة",()=>ShowQuickPosOrBatchDialog(true)))));
            var legacy=BranchRows(liveMerchantBatches).Where(b=>!lots.Any(l=>Cell(l,"batch")==Cell(b,"id"))).ToArray();
            if(!dashboardBatchesLoaded)root.Children.Add(TradeCard("تعذر تحميل الفواتير القديمة",TradeRefresh()));
            else if(legacy.Length>0)
            {
                var box=TradeStack();
                foreach(var b in legacy)
                    box.Children.Add(TradeColumns(TradeRow(false,Cell(b,"invoiceRef"),Cell(b,"supplierName"),Cell(b,"quantity")+" قطعة"),
                        TradeActions(TradeButton("ربط الصنف",()=>AssignLot(b)),TradeButton("كشف المورد",()=>OpenSupplier(b,"supplierName")))));
                root.Children.Add(TradeCard("دفعات بانتظار الربط",TradeText("لا تدخل في المتاح حتى تؤكد اسم الصنف ورصيد الدفعة."),box));
            }
            return;
        }
        var counting=id=="M38";
        if(!counting)root.Children.Add(TradeActions(TradeButton("تسجيل دفعة مختصرة",()=>ShowQuickPosOrBatchDialog(true)),TradeLink("فاتورة شراء جديدة","M51")));
        var eligible=lots.Where(l=>counting || Units(l)>0).ToArray();
        var others=liveBranches.Where(b=>b.Id!=liveSelectedBranch.Id).ToArray();
        if(eligible.Length==0 || !counting && others.Length==0)
            root.Children.Add(TradeCard(eligible.Length==0?"لا توجد دفعة متاحة":"يلزم فرع آخر مخول للتحويل",TradeLink("إدارة المخزون","M18")));
        else
        {
            var picker=TradePicker("الدفعة",eligible.Select(LotName).ToArray());
            picker.SelectedIndex=Math.Max(0,Array.FindIndex(eligible,l=>Cell(l,"batch")==stockBatch));
            var destination=TradePicker("الفرع المستلم",others.Select(b=>b.Label).ToArray());
            var qty=TradeInput(counting?"العدد الفعلي":"كمية التحويل");
            var reason=TradeInput(counting?"سبب الجرد":"سبب التحويل");reason.MaxLength=300;
            var info=TradeText("",12,true);
            var review=TradeButton(counting?"معاينة فرق الجرد":"معاينة التحويل",()=>{
                var lot=eligible[picker.SelectedIndex];
                var n=int.Parse(NormalizeDecimalInput(qty.Text));
                var body=new JsonObject {["action"]=counting?"count":"send",["batch"]=Cell(lot,"batch"),["version"]=Units(lot,"version"),
                    ["quantity"]=n,["reason"]=reason.Text.Trim()};
                if(!counting)body["destination"]=others[destination.SelectedIndex].Id;
                ConfirmStock(body,counting?"إرسال الجرد للمراجعة":"تأكيد إرسال التحويل",LotName(lot)+"\n"+info.Text+"\n"+
                    (counting?"لا يتغير الرصيد قبل الاعتماد.":"المستلم: "+destination.SelectedItem+" · تُخصم الكمية الآن وتبقى قيد النقل حتى الاستلام.")+"\n"+reason.Text);
            },true);
            void Update()
            {
                var lot=eligible[picker.SelectedIndex];
                int available=Units(lot);
                bool valid=int.TryParse(NormalizeDecimalInput(qty.Text),out var n) && (counting?n>=0:n>0 && n<=available);
                bool blocked=counting && pending.Any(r=>r["to"]==null && Cell(r,"batch")==Cell(lot,"batch"));
                info.Text=blocked?"يوجد جرد معلّق لهذه الدفعة. راجعه في السجل.":!valid?
                    (counting?"أدخل عددًا صحيحًا من صفر فأكثر":"أدخل كمية بين 1 و"+available):
                    counting?$"الرصيد {available}   ·   الفعلي {n}   ·   {Difference(n-available)}":$"إرسال {n} قطعة   ·   المتبقي {available-n}";
                review.IsEnabled=valid && !blocked && reason.Text.Trim().Length>0;
            }
            picker.SelectionChanged+=(_,_)=>{qty.Clear();Update();};qty.TextChanged+=(_,_)=>Update();reason.TextChanged+=(_,_)=>Update();Update();
            root.Children.Add(TradeCard(counting?"جرد دفعة":"تحويل بين الفروع",
                TradeColumns(TradeStack(TradeText("الصنف والدفعة"),picker),counting?TradeStack(TradeText("الفرع"),TradeText(liveSelectedBranch.Label,12,true)):
                TradeStack(TradeText("الفرع المستلم"),destination)),
                TradeColumns(TradeStack(TradeText("السبب أو مرجع المستند (مطلوب)"),reason),TradeStack(TradeText(counting?"العدد الفعلي":"كمية التحويل"),qty)),
                TradeColumns(info,review)));
        }
        root.Children.Add(StockRequests(requests.Where(r=>(r["to"]==null)==counting).ToArray(),counting));
    }

    Border StockRequests(JsonObject[] rows,bool counting)
    {
        var list=TradeStack();
        var filter=TradePicker("حالة الطلب","كل الحالات","قيد الانتظار","مكتملة","مرفوضة أو ملغاة");
        void Draw()
        {
            list.Children.Clear();
            foreach(var r in rows.OrderByDescending(r=>Cell(r,"state")=="pending"))
            {
                var state=Cell(r,"state");
                var waiting=state=="pending";
                bool inbound=Cell(r,"to")==liveSelectedBranch!.Id;
                if(filter.SelectedIndex switch {1=>!waiting,2=>state is not ("approved" or "received"),3=>state is not ("cancelled" or "rejected"),_=>false})continue;
                var stale=r["stale"]?.GetValue<bool>()==true;
                var line=counting?$"المسجل {Units(r,"expected")} · الفعلي {Units(r)} · {Difference(Units(r)-Units(r,"expected"))}":
                    "من "+BranchName(Cell(r,"from"))+" إلى "+BranchName(Cell(r,"to"))+" · "+Units(r)+" قطعة";
                var rawBatch=Cell(r,"batch");
                var shortBatch=rawBatch.Length<=8?rawBatch:rawBatch[..8];
                var desc=Cell(r,"product")+"  ·  دفعة "+shortBatch+"  ·  "+line+"\n"+RegisterTime(r)+"  ·  "+Cell(r,"creator")+"  ·  "+Cell(r,"reason");
                var actions=new WrapPanel();
                void Decision(string label,string action,bool primary=false)
                {
                    actions.Children.Add(TradeButton(label,()=>ConfirmStock(new JsonObject{["action"]=action,["request"]=Cell(r,"id")},
                        label,desc,true),primary));
                }
                if(waiting)
                {
                    if(counting){if(!stale)Decision("اعتماد التسوية","approve",true);Decision("رفض الجرد","dismiss");}
                    else if(inbound){Decision("تأكيد الاستلام","receive",true);Decision("رفض التحويل","reject");}
                    else Decision("إلغاء التحويل","cancel");
                }
                else
                {
                    var date=DateTimeOffset.TryParse(Cell(r,"decided"),out var when)?when.LocalDateTime.ToString("dd/MM/yyyy HH:mm"):"";
                    var decision=TradeText(Cell(r,"reviewer")+" · "+date+"\n"+Cell(r,"decision"));
                    decision.MaxWidth=245;
                    actions.Children.Add(decision);
                }
                list.Children.Add(TradeColumns(TradeStack(TradeText(desc,11,true),
                    TradeText(StockStatus(state)+" · "+Cell(r,"id"),10,false,waiting?Wine:Muted)),actions));
                if(stale)list.Children.Add(TradeText("تغير الرصيد بعد العدّ. ارفض هذا الجرد ثم أعد العدّ.",11,true,Wine));
                list.Children.Add(new Separator());
            }
            if(list.Children.Count==0)list.Children.Add(TradeText("لا توجد طلبات بهذه الحالة في الفرع"));
        }
        filter.SelectionChanged+=(_,_)=>Draw();Draw();
        return TradeCard(counting?"سجل الجرد والتسويات":"التحويلات الواردة والصادرة",filter,list);
    }

    void OpenSupplier(JsonObject row,string key)
    {
        trade.Supplier=Cell(row,key);
        Navigate("M50");
    }

    void ShowLot(JsonObject lot)
    {
        var dlg=new Window{Owner=this,Title="تفاصيل الدفعة",Width=670,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var actions=TradeActions();
        if(Cell(lot,"origin")==liveSelectedBranch?.Id && BranchRows(liveMerchantBatches).Any(b=>Cell(b,"id")==Cell(lot,"batch")))
            actions.Children.Add(TradeButton("كشف المورد",()=>{dlg.Close();OpenSupplier(lot,"supplier");}));
        else if(Cell(lot,"origin")!=liveSelectedBranch?.Id)actions.Children.Add(TradeText("دفعة محوّلة · كشف المورد في فرع الشراء"));
        if(!localDemoMode && Units(lot)>0)
            actions.Children.Add(TradeButton("بيع من الدفعة",()=>{dlg.Close();ShowQuickPosOrBatchDialog(false,lot);},true));
        var body=TradeStack(TradeText(LotName(lot),15,true),TradeText(Cell(lot,"batch")),
            TradeRow(true,"المورد","تكلفة الوحدة","قيمة المتاح","تاريخ الشراء"),
            TradeRow(false,Cell(lot,"supplier"),Money(TradeAmount(Cell(lot,"cost"))),Money(Units(lot)*TradeAmount(Cell(lot,"cost"))),RegisterTime(lot)),
            actions,new ScrollViewer{Content=StockHistory(Cell(lot,"batch")),MaxHeight=250},TradeButton("إغلاق",dlg.Close));
        body.Margin=new Thickness(16);dlg.Content=body;
        ShowReferenceDialog(dlg,dimOwner:true);
    }

    FrameworkElement StockHistory(string batch="")
    {
        var search=TradeInput("بحث في الحركات");
        var list=TradeStack();
        void Draw()
        {
            list.Children.Clear();
            list.Children.Add(TradeRow(true,"التاريخ","الصنف","الحركة","التغير","الرصيد","المرجع","المستخدم"));
            foreach(var e in StockRows("events").Where(e=>batch=="" || Cell(e,"batch")==batch))
            {
                var action=StockStatus(Cell(e,"action"));
                if(!(Cell(e,"product")+" "+Cell(e,"batch")+" "+Cell(e,"reference")+" "+action).Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase))continue;
                list.Children.Add(TradeRow(false,RegisterTime(e),Cell(e,"product"),action,Units(e,"delta").ToString("+0;-0;0"),
                    Cell(e,"balance"),Cell(e,"reference"),Cell(e,"actor")));
            }
            if(list.Children.Count==1)list.Children.Add(TradeText(inventory==null?"تعذر تحميل الحركات":"لا توجد حركات مطابقة"));
        }
        search.TextChanged+=(_,_)=>Draw();Draw();
        return TradeCard("حركة الدفعات · الرصيد بعد كل عملية",TradeText("بحث بالصنف أو نوع الحركة أو المرجع"),search,list);
    }

    void AssignLot(JsonObject batch)
    {
        var data=new JsonObject{["action"]="assign",["batch"]=Cell(batch,"id")};
        ConfirmStock(data,"ربط الصنف",Cell(batch,"supplierName")+" · "+Cell(batch,"invoiceRef")+"\nسيُضاف كامل الوارد ("+Cell(batch,"quantity")+
            " قطعة) مرة واحدة. تأكد من مطابقته للموجود أو نفّذ جردًا لتسوية الفرق.",true);
    }

    void ConfirmStock(JsonObject body,string label,string summary,bool inputRequired=false,bool operations=false,Window? owner=null,Action? onSuccess=null)
    {
        var branch=liveSelectedBranch;
        var stamp=liveGuard?.Capture();
        if(branch==null || stamp==null || liveApi==null)return;
        bool assigning=Cell(body,"action")=="assign";
        string field=assigning?"اسم الصنف":"ملاحظة القرار";
        var input=TradeInput(field);input.MaxLength=assigning?160:300;
        var dialog=new Window{Owner=owner??this,Title=label,Width=510,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var error=TradeText("",11,true,Wine);
        var save=SettingsAction("تأكيد العملية",null,true);
        var content=TradeStack(TradeText(branch.Label,13,true),TradeText(summary,12),inputRequired?TradeStack(TradeText(field+" (مطلوب)"),input):new Border(),
            error,TradeActions(save,TradeButton("رجوع",dialog.Close)));
        content.Margin=new Thickness(18);dialog.Content=content;
        WriteIntent? intent=null;
        save.Click+=async (_,_)=>{
            if(!save.IsEnabled || !liveGuard!.IsCurrent(stamp) || liveSelectedBranch?.Id!=branch.Id)return;
            if(inputRequired && input.Text.Trim()==""){error.Text="أدخل "+field;return;}
            if(inputRequired)body[assigning?"product":"reason"]=input.Text.Trim();
            intent??=WriteIntent.New("POST",["v1","merchant",operations?"operations":"inventory",branch.Id],body);
            save.IsEnabled=false;input.IsReadOnly=true;error.Text="جارٍ الحفظ…";
            try { await SendRecorded(stamp,intent); }
            catch(Exception ex)
            {
                if(!liveGuard.IsCurrent(stamp) || liveGuard.HandleDenied(ex,stamp))return;
                if(ex is ApiException {Status:>=400 and <500} api)
                {
                    error.Text=api.Code switch {
                        "RETRY_PENDING"=>"توجد عملية معلقة. افتح تفاصيل المزامنة للتحقق من النتيجة.",
                        "BUSY"=>"انتظر انتهاء العملية السابقة.",
                        "SHIFT_CHANGED"=>"تغيرت الوردية أو سُجلت مبيعات جديدة. حدّث البيانات قبل الإغلاق.",
                        "CASE_PENDING" or "DUPLICATE_RECORD"=>"السجل موجود بالفعل.",
                        "OFFER_OVERLAP"=>"العرض يتداخل مع عرض مسجل.",
                        "INSUFFICIENT_FUNDS"=>"المبلغ يتجاوز الرصيد المتاح.",
                        "EXPLAIN_DIFFERENCE"=>"أدخل تفسير فرق الصندوق.",
                        "COUNT_PENDING"=>"يوجد جرد معلق لهذه الدفعة.",
                        "OUT_OF_STOCK"=>"الكمية أكبر من المتاح.",
                        "STOCK_CHANGED"=>"تغير الرصيد أو حُسم الطلب. ارجع وحدّث السجل.",
                        _=>"تعذر الحفظ. راجع البيانات والصلاحيات ثم حدّث السجل."};
                    intent=null;input.IsReadOnly=false;
                }
                else error.Text="نتيجة الحفظ غير مؤكدة. اضغط تأكيد مجددًا بنفس الطلب.";
                save.IsEnabled=true;return;
            }
            if(!liveGuard.IsCurrent(stamp) || liveSelectedBranch?.Id!=branch.Id)return;
            if(dialog.IsVisible)dialog.Close();
            onSuccess?.Invoke();
            if(!operations)stockNotice="تم الحفظ · "+label;
            await RefreshMerchantLiveAsync();
        };
        ShowReferenceDialog(dialog,dimOwner:true);
    }
}

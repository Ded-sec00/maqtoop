using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    FrameworkElement ReviewShift(int s)
    {
        bool opening=s is 1 or 3, closed=s==5;
        var head=ReviewHeading("وردية الكاشير    ·    "+(opening?"متاح للفتح":closed?"مغلقة":"مفتوحة"),
            "فرع حدة · الصندوق 02 · الكاشير أحمد · 15 ديسمبر 2026");
        if(s==3) Overlay("الصندوق مستخدم في وردية أخرى",315,false,Ribbon("حدّث حالة الصندوق أو اختر صندوقًا آخر متاحًا","warn"),
            TradeActions(Go("تحديث الحالة",1,true),Go("اختيار صندوق آخر")));
        if(opening)
        {
            var balance=TradeInput("رصيد البداية","20,000");
            balance.BorderBrush=ColorBrush(Wine);
            return TradeStack(head,TradeColumns(TradeCard("بيانات فتح الوردية",FieldBox("الفرع","فرع حدة",true),FieldBox("الصندوق","02",true),
                FieldBox("الكاشير","أحمد"),FieldBox("وقت البدء","08:00"),TradeText("رصيد البداية (ر.ي)"),balance,FieldBox("ملاحظة افتتاحية","")),
                TradeCard("ملخص الافتتاح",Pairs("الفرع|حدة","الصندوق|02","الكاشير|أحمد"),new Separator(),TradeText("رصيد البداية    20,000 ر.ي",14,true),
                    Go("فتح الوردية",2,true),Go("إلغاء",6))));
        }
        if(s==4) Overlay("تأكيد إغلاق الوردية",353,false,Pairs("الوردية|SH-015","المطابقة|MAT-015","الحالة|مطابقة معتمدة","المتوقع|265,000 ر.ي","المعدود|265,000 ر.ي","الفرق|0 ر.ي"),
            new Separator(),TradeText("التسليم",12,true),Pairs("المسلّم|أحمد","المستلم|سارة","مبلغ التسليم|265,000 ر.ي","وقت التسليم|16:00"),
            TradeActions(Go("إغلاق الوردية",5,true),Go("رجوع",2)));
        return TradeStack(head,closed?Ribbon("أُغلقت الوردية SH-015 بنجاح"):Ribbon("وردية SH-015 · بدأت 08:00","info"),
            TradeColumns(TradeCard(closed?"سجل الحركات    ·    08:00–16:00":"سجل الحركات",
                Sheet("الوقت|المرجع|الحركة|داخل|خارج","12:00|EXP-014|مصروف نقدي|—|4,000","10:30|POS-1084|بيع نقدي|232,500|—",
                    "10:15|POS-1083|بيع نقدي|13,000|—","09:50|POS-1082|بيع نقدي|3,500|—","08:00|SH-015|رصيد البداية|20,000|—")),
                closed?TradeCard("ملخص التسليم",Pairs("المستلم|سارة","المبلغ|265,000 ر.ي","الفرق|0 ر.ي","المطابقة|MAT-015"),
                    Go("طباعة تقرير الوردية",0,true),Go("العودة إلى نقطة البيع",0)):
                TradeCard("ملخص الصندوق",Pairs("رصيد البداية|20,000 ر.ي","المبيعات النقدية|249,000 ر.ي","المصروفات|4,000 ر.ي"),
                    TradeText("المتوقع   265,000 ر.ي",14,true),Go("بدء الإغلاق",1,true,48),TradeText("تتم مطابقة النقد قبل الإغلاق النهائي",10))));
    }

    FrameworkElement ReviewCount(int s)
    {
        var head=ReviewHeading("مطابقة الصندوق 02","الوردية SH-015   ·   الصندوق 02   ·   أحمد   ·   15 ديسمبر 2026، 16:00");
        if(s==5) return TradeStack(head,TradeCard("سُجّلت المطابقة MAT-015",Ribbon("مطابقة معتمدة"),
            Pairs("الوردية|SH-015","المستلم|سارة","المتوقع|265,000 ر.ي","المعدود|265,000 ر.ي","الفرق|0 ر.ي"),
            TradeText("تبقى الوردية مفتوحة حتى تأكيد الإغلاق"),Go("العودة إلى الوردية",4,true,47)));
        int bills=s==2?30:s==3?32:28;
        var reason="أُعيد العدّ ولم يتضح سبب النقص";
        if(s==4) Overlay("مراجعة فرق الصندوق",355,false,Pairs("الوردية|SH-015","الصندوق|02","المسلّم|أحمد","المستلم|سارة","المتوقع|265,000 ر.ي","المعدود|264,000 ر.ي"),
            Ribbon("عجز 1,000 ر.ي","error"),TradeText(reason),TradeText("جهة المراجعة · المشرف المالي"),
            Ribbon("يبقى الإغلاق معلّقًا حتى مراجعة الفرق","warn"),TradeActions(Go("تأكيد الإرسال",2,true,47),Go("إعادة العدّ")));
        var count=TradeInput("عدد أوراق 500",bills.ToString());
        count.KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Enter && int.TryParse(count.Text,out var n)) ShowTradeScenario(48,n==30?2:n>30?3:1);};
        return TradeStack(head,TradeColumns(TradeStack(TradeCard("بيانات التسليم",Equal(TradeText("المسلّم   أحمد"),TradeText("المستلم   سارة"),TradeText("وقت التسليم   16:00"))),
            TradeCard("عدّ النقد",TradeRow(true,"الفئة (ر.ي)","عدد الأوراق","القيمة (ر.ي)"),
                Equal(TradePicker("الفئة","1,000"),TradeInput("عدد أوراق 1000","250"),TradeText("250,000",11,true)),
                Equal(TradePicker("الفئة","500"),count,TradeText((bills*500).ToString("N0"),11,true)),
                TradeText($"إجمالي الأوراق   {250+bills}          إجمالي النقد المعدود   {Money(250000+bills*500)}",11,true),TradeText("ملاحظة العدّ"),TradeInput("ملاحظة العدّ"))),
            TradeCard("ملخص الصندوق",Pairs("رصيد البداية|20,000 ر.ي","المبيعات النقدية|249,000 ر.ي","المصروفات|4,000 ر.ي"),new Separator(),
                Pairs("النقد المتوقع|265,000 ر.ي","النقد المعدود|"+Money(250000+bills*500)),
                s==2?Ribbon("الصندوق مطابق   ·   الفرق 0 ر.ي"):s==3?Ribbon("زيادة 1,000 ر.ي","warn"):Ribbon("عجز 1,000 ر.ي","error"),
                s==2?new Border():TradeStack(FieldBox("سبب الفرق",s==3?"":reason),s==3?TradeText("أدخل سبب الفرق قبل الإرسال",10,true,Wine):new Border(),
                    FieldBox("جهة المراجعة","المشرف المالي",true)),
                Go(s==2?"تأكيد المطابقة":"إرسال للمراجعة",s==2?5:s==3?0:4,true),Go("إعادة العدّ",2))));
    }

    FrameworkElement ReviewContacts(int page,int s)
    {
        var client=page==56;
        var add=client?"إضافة عميل":"إضافة مورد";
        if(s is 2 or 3)
        {
            var duplicate=s==3;
            var phone=FieldBox("الهاتف"+(client?" (اختياري)":""),client?"7•••218":duplicate?"7•••014":"7•••038");
            Overlay(add,client?320:430,false,TradeText("فرع حدة"),
                client?TradeStack(FieldBox("الاسم","ليلى علي"),phone):
                    TradeStack(Equal(FieldBox("اسم المورد","النور للتقنية"),FieldBox("جهة الاتصال","نادر سالم")),
                        Equal(phone,FieldBox("المدينة","صنعاء"))),
                duplicate?TradeStack(Ribbon(client?"يوجد سجل بنفس الهاتف":"يوجد مورد بهذا الرقم","error"),
                    Go(client?"فتح العميل":"فتح سجل مورد صنعاء  ·  SUP-012")):new Border(),
                client?new Border():TradeStack(Equal(FieldBox("العنوان","شارع الزبيري"),FieldBox("العملة","ريال يمني",true)),FieldBox("شروط الدفع","نقدي",true)),
                FieldBox("ملاحظة داخلية",""),TradeActions(duplicate?Go("تعديل الرقم",2,true):Go(client?"حفظ":"حفظ المورد",client?1:5,true),Go("إلغاء")));
        }
        if(s==4 && client) Overlay("اختيار العميل",283,true,TradeInput("بحث بالاسم أو الهاتف","ليلى"),
            Ribbon("ليلى علي    ·    7•••218","info"),TradeText("سامي حسن    ·    7•••032"),Go("متابعة كمشتري نقدي",1,true));
        if(s==4 && !client) Overlay("تعطيل مورد صنعاء؟",320,false,TradeText("SUP-012"),TradeText("المتبقي للمورد 205,000 ر.ي",12,true),
            TradeText("سيتوقف اختيار هذا المورد في فواتير الشراء الجديدة. ستبقى فواتيره السابقة وكشف حسابه متاحين."),
            TradeActions(Go("تأكيد التعطيل",1,true),Go("إلغاء")));
        var rows=new List<string>{(s==5?"":"*")+"SUP-012|مورد صنعاء|7•••014|14 ديسمبر|205,000|ر.ي|نشط","SUP-011|الأفق للملحقات|7•••027|10 ديسمبر|0|ر.ي|نشط"};
        if(s==5) rows.Insert(0,"*SUP-013|النور للتقنية|7•••038|—|0|ر.ي|نشط");
        var table=client?Sheet("الرمز|الاسم|الهاتف|آخر عملية|عدد الفواتير|التفاصيل","*CL-021|ليلى علي|7•••218|12 ديسمبر|3|عرض","CL-022|سامي حسن|7•••032|10 ديسمبر|1|عرض"):
            Sheet("الرمز|المورد|الهاتف|آخر فاتورة|المتبقي|العملة|الحالة",rows.ToArray());
        return TradeStack(ReviewHeading(client?"عملاء المتجر":"الموردون",client?"عميلان":s==5?"3 موردين":"موردان",Go(add,2,true)),
            s==5?Ribbon("✓   حُفظ المورد SUP-013"):new Border(),Filters("بحث بالاسم أو الهاتف","فرع حدة",client?"آخر زيارة · الكل":"الحالة · الكل","مسح الفلاتر"),
            TradeColumns(MerchantWorkspaceCard(TradeStack(table,TradeText(s==5?"1–3 من 3":"1–2 من 2"))),
                client?TradeCard("ليلى علي",Ribbon("عميل محلي"),Pairs("الرمز|CL-021","الهاتف|7•••218","الفرع|حدة","عدد الفواتير|3","آخر عملية|12 ديسمبر"),
                    Go("اختيار العميل",4),Go("عرض الفواتير",1,false,44)):
                s==5?TradeCard("النور للتقنية",Ribbon("SUP-013    ·    نشط"),Pairs("جهة الاتصال|نادر سالم","الهاتف|7•••038","العنوان|صنعاء، شارع الزبيري","شروط الدفع|نقدي"),
                    TradeText("لا توجد فواتير شراء بعد"),Go("إنشاء فاتورة شراء",1,true,51)):
                TradeCard("مورد صنعاء",Ribbon("SUP-012    ·    نشط"),TradeText("المتبقي للمورد",10),TradeText("205,000 ر.ي",16,true),
                    Pairs("جهة الاتصال|خالد علي","الهاتف|7•••014","العنوان|صنعاء، شارع حدة","شروط الدفع|آجل 30 يومًا","ملاحظة داخلية|التنسيق قبل استلام الشحنة","آخر فاتورة شراء|PU-015"),
                    Go("كشف الحساب",1,false,50),TradeActions(Go("تعديل",2),Go("تعطيل",4)))));
    }

    FrameworkElement ReviewLedger(int s)
    {
        StackPanel Rows()=>Sheet("التاريخ|المرجع|البيان|زيادة الالتزام|السداد أو التخفيض|المتبقي للمورد",
            "1 ديسمبر|—|رصيد افتتاحي|—|—|0","14 ديسمبر|PU-015|شراء · INV-B2-1|2,050,000|—|2,050,000","15 ديسمبر|PAY-022|سداد|—|1,845,000|205,000");
        if(s==2) Overlay("تفاصيل السداد",275,true,TradeText("PAY-022",13,true),Pairs("المبلغ|1,845,000 ر.ي","الصندوق|02","المستفيد|مورد صنعاء","مرجع السند|PAY-022"));
        if(s==3) Overlay("معاينة الطباعة",680,false,TradeColumns(TradeStack(FieldBox("الطابعة","طابعة المكتب",true),FieldBox("المقاس","A4",true),FieldBox("عدد النسخ","1"),Go("طباعة",1,true),Go("إلغاء")),
            TradeCard("مقطوب   ·   كشف حساب مورد صنعاء",TradeText("SUP-012   ·   1–15 ديسمبر 2026"),Rows(),TradeText("الرصيد الختامي   205,000 ر.ي",12,true)),1));
        var table=Rows();
        table.Children[3].MouseLeftButtonUp+=(_,_)=>ShowTradeScenario(50,2);
        return TradeStack(ReviewHeading("كشف حساب مورد صنعاء","SUP-012   ·   فرع حدة   ·   ر.ي",ReviewButton("تصدير",()=>ExportLedger()),Go("طباعة",3,true)),
            Equal(AmountPanel("الرصيد الافتتاحي","0 ر.ي"),AmountPanel("إجمالي المشتريات","2,050,000 ر.ي"),AmountPanel("السداد والتخفيض","1,845,000 ر.ي"),AmountPanel("المتبقي للمورد","205,000 ر.ي")),
            Filters("بحث بالمرجع","1–15 ديسمبر 2026","نوع الحركة · الكل","مسح الفلاتر"),TradeCard("كشف الحركة",table,Go("تفاصيل السداد",2)));
    }
    void ExportLedger()
    {
        ExportReview("تصدير الكشف","مورد صنعاء · فرع حدة · 1–15 ديسمبر 2026",1);
        if(reviewLayer!=null) reviewSurface!.Children.Add(new Grid {Background=new SolidColorBrush(Color.FromArgb(95,18,22,34)),Children={reviewLayer}});
    }
}

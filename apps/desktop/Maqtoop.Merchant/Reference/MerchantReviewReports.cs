using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    Border ComparisonBars(params (string Name,decimal Value,string Color)[] entries)
    {
        var stack=TradeStack();
        decimal max=entries.Max(x=>x.Value);
        foreach(var (name,value,color) in entries)
        {
            stack.Children.Add(TradeText(name+"    ·    "+Money(value),10,true));
            stack.Children.Add(new ProgressBar { Height=17,Minimum=0,Maximum=(double)Math.Max(1,max),Value=(double)value,
                Background=ColorBrush("#F3F5F7"),Foreground=ColorBrush(color),BorderThickness=new Thickness(0),Margin=new Thickness(0,3,0,10) });
        }
        return TradeCard("مقارنة المبيعات والتكلفة والربح",stack);
    }

    FrameworkElement ReviewProfit(int s)
    {
        bool missing=s==3;
        if(s==2) Overlay("تفصيل تكلفة المباع",310,true,TradeText("1–15 ديسمبر 2026   ·   فرع حدة"),TradeCard("الدفعة B-02",TradeText("4 × 205,000 ر.ي"),TradeText("820,000 ر.ي",14,true)),
            TradeCard("الدفعة B-03",TradeText("2 × 40,000 ر.ي"),TradeText("80,000 ر.ي",14,true)),TradeText("الإجمالي    900,000 ر.ي",15,true));
        if(s==4) ExportReview("معاينة تصدير التقرير","1–15 ديسمبر 2026   ·   فرع حدة   ·   ر.ي   ·   مكتمل",1);
        return TradeStack(ReviewHeading("الأرباح والخسائر","1–15 ديسمبر 2026 · فرع حدة · ر.ي",Go("تصدير",missing?0:4,true)),
            Filters("1–15 ديسمبر 2026","فرع حدة","قناة البيع · الكل","العملة · ر.ي"),
            missing?TradeActions(Ribbon("دفعة واحدة بلا تكلفة معتمدة","warn"),Go("مراجعة الدفعة",1,false,53)):new Border(),
            Equal(AmountPanel("صافي المبيعات","1,200,000 ر.ي"),AmountPanel("تكلفة المباع",missing?"غير مكتملة":"900,000 ر.ي"),
                AmountPanel("مجمل الربح",missing?"—":"300,000 ر.ي"),AmountPanel("صافي الربح",missing?"—":"205,000 ر.ي",!missing)),
            TradeColumns(TradeCard("التفاصيل المالية",Sheet("البند|المبلغ|التفاصيل","صافي المبيعات|1,200,000|الدخل",
                missing?"تكلفة المباع|—|غير مكتملة":"تكلفة المباع|900,000|6 قطع",missing?"مجمل الربح|—|—":"مجمل الربح|300,000|قبل المصاريف",
                "العمولات|35,000|مصروف","المصاريف|60,000|مصروف",missing?"صافي الربح|—|غير مكتمل":"صافي الربح|205,000|بعد المصاريف"),Go("تفصيل التكلفة",2)),
                missing?ComparisonBars(("المبيعات",1200000,"#223554")):ComparisonBars(("المبيعات",1200000,"#223554"),("التكلفة",900000,"#E87B55"),("صافي الربح",205000,"#249D89")),1));
    }

    FrameworkElement ReviewOffers(int s)
    {
        var preview=TradeCard("ملخص الخصم",Ribbon("خصم 10%","warn"),Pairs("اسم العرض|أسبوع الملحقات","النطاق|فرع حدة","جهة التحمل|المتجر","قناة البيع|البيع الحضوري"),
            new Separator(),TradeText("معاينة السعر · كابل شحن",11,true),Pairs("قبل الخصم|3,500 ر.ي","قيمة الخصم|350 ر.ي"),TradeText("بعد الخصم    3,150 ر.ي",14,true));
        if(s==4) Overlay("تأكيد جدولة العرض",360,false,TradeText("أسبوع الملحقات",13,true),
            Pairs("البداية|16 ديسمبر 2026","النهاية|22 ديسمبر 2026","الأصناف|1","الفروع|1","السعر قبل الخصم|3,500 ر.ي","بعد الخصم|3,150 ر.ي"),
            TradeActions(Go("تأكيد الجدولة",5,true),Go("رجوع",2)));
        if(s is 2 or 3 or 4) return TradeStack(ReviewHeading("عرض جديد","",Go("حفظ مسودة"),Go("مراجعة",s==3?0:4,true)),
            s==3?Ribbon("يوجد عرض آخر للصنف في هذه الفترة    ·    التداخل من 16 إلى 18 ديسمبر 2026","error"):new Border(),
            TradeColumns(TradeCard("بيانات العرض",FieldBox("اسم العرض","أسبوع الملحقات"),
                Equal(FieldBox("الفروع","فرع حدة",true),FieldBox("قناة البيع","البيع الحضوري",true)),FieldBox("اختيار الأصناف","كابل شحن",true),
                Equal(FieldBox("نوع الخصم","نسبة",true),FieldBox("القيمة","10%"),FieldBox("جهة التحمل","المتجر",true)),
                Equal(FieldBox("البداية","16 ديسمبر 2026"),FieldBox("النهاية","22 ديسمبر 2026")),s==3?Go("تعديل النطاق",2):new Border()),preview));
        return TradeStack(ReviewHeading("العروض والخصومات","",Go("＋ عرض جديد",2,true)),s==5?Ribbon("تمت جدولة عرض أسبوع الملحقات   ·   مجدول"):new Border(),
            Filters("فرع حدة","ديسمبر 2026","الحالة · الكل","الصنف · الكل","مسح الفلاتر"),
            TradeColumns(TradeCard("قائمة العروض",Sheet("اسم العرض|النطاق|الخصم|البداية|النهاية|الحالة|الإجراءات",
                "*أسبوع الملحقات|فرع حدة|10%|16 ديسمبر|22 ديسمبر|مجدول|عرض","عرض الشواحن|فرع حدة|5%|1 ديسمبر|5 ديسمبر|منتهي|عرض"),
                TradeActions(Go("عرض التفاصيل",2),s==5?Go("إيقاف",0):new Border())),preview));
    }

    FrameworkElement ReviewSync(int s)
    {
        bool matched=s is 2 or 5;
        if(s==4) Overlay("إعادة إرسال العملية نفسها؟",371,false,TradeText("تأكد غياب السجل على الخادم. ستُستخدم هوية العملية الأصلية."),
            Pairs("المرجع|LOC-048","الصنف|كابل شحن","المبلغ|3,500 ر.ي"),FieldBox("ملاحظة",""),
            TradeActions(Go("إعادة الإرسال",5,true),Go("إلغاء")));
        return TradeStack(ReviewHeading("تفاصيل العملية SY-048","فرع حدة   ·   صندوق 02   ·   15 ديسمبر 2026   ·   LOC-048",
            matched?Go("عرض الفاتورة",1,false,44):Go("إحالة للمراجعة",3),s==5?Go("العودة إلى المزامنة"):Go("التحقق من الحالة",2,true)),
            s==5?Ribbon("اكتملت المعالجة    ·    POS-1082    ·    التحقق 09:55    ·    أحمد"):
                matched?Ribbon("تمت المطابقة   ·   POS-1082"):Ribbon(s==3?"تعارض مخزون   ·   المطلوب 1   ·   المتاح على الخادم 0":"اتصال متقطع    ·    أُرسلت دون تأكيد",s==3?"error":"warn"),
            TradeColumns(TradeStack(TradeCard("مقارنة البيانات",Sheet("الحقل|على الجهاز|على الخادم|النتيجة",
                "الصنف|كابل شحن|"+(matched?"كابل شحن|مطابق":"—|بانتظار التحقق"),"الكمية|1|"+(s==3?"0|تعارض":matched?"1|مطابق":"—|بانتظار التحقق"),
                "المبلغ|3,500 ر.ي|"+(matched?"3,500 ر.ي|مطابق":"—|بانتظار التحقق"),"المرجع|LOC-048|"+(matched?"POS-1082|مطابق":"جارٍ التحقق|غير مؤكد"))),
                TradeCard("ما الذي حدث؟",TradeText(matched?"تأكد تسجيل الفاتورة على الخادم مرة واحدة.":"انقطع الاتصال بعد إرسال العملية وقبل استلام التأكيد. تحقق من الحالة قبل إعادة الإرسال."),
                    s==3?TradeStack(FieldBox("ملاحظة اختيارية",""),Go("رفع للمشرف",1,true)):new Border())),
                TradeCard("سجل المحاولات",HistoryLines("09:50   حفظ محلي","09:51   إرسال","09:51   انقطع الاتصال",matched?"09:55   تأكيد المطابقة":""))));
    }
}

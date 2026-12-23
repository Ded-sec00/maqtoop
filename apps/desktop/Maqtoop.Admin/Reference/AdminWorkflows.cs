using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    readonly List<Dictionary<string,string>> localCards=new();
    readonly Dictionary<string,List<string>> desktopAttachments=new();

    bool HandleAdminAction(JsonElement node)
    {
        var label=Text(node,"label");
        if(Text(node,"behavior")=="route")return false;
        var destination=(current,label) switch
        {
            ("A03","إجراءات بصلاحية خاصة") => "A05",
            ("A04","عرض الشحنة") => "A15",
            ("A04","إسناد مندوب") => "A15",
            ("A04","إبلاغ عن استثناء") => "A33",
            ("A06","جرد المخزون") => "A06",
            ("A07","العودة إلى المخزن") => "A06",
            ("A13","عرض أرشيف التاجر") => "A12",
            ("A18","راجع") => "A19",
            ("A21","كشف مستحقات") => "A22",
            ("A22","دليل الحسابات") => "A24",
            ("A30","فتح ملف الموظف") => "A29",
            ("A31","إدارة الأدوار") => "A31",
            _ => ""
        };
        if(destination!="" && destination!=current){Navigate(destination);return true;}
        if(label.Contains("طباعة")||label.Contains("تصدير")||label.Contains("PDF"))return false;
        if(label.Contains("سجل")||label.Contains("أرشيف"))
        {
            ShowJournal();return true;
        }
        if(label.Contains("أرفق") || label.Contains("إرفاق"))
        {
            PickDesktopAttachment();return true;
        }
        if(label is "مشكلة في الوصول" or "تحقق من الاتصال")
        {
            DesktopDetails(label,"استخدم حسابك المخول عند تفعيل خدمة الدخول. هذه النسخة تتيح مراجعة الواجهات والبيانات المحلية.");
            return true;
        }
        if(current=="A32" && label=="التكاملات")
        {
            var areas=new Dictionary<string,string>{{"جهات التحصيل والدفع","A25"},{"بطاقات الهدايا","A47"},
                {"دردشة الفريق","A48"},{"مساعد الإدارة","A49"},{"إعدادات المتجر","A37"}};
            DesktopPick(label,areas.Keys,choice=>Navigate(areas[choice]));
            return true;
        }
        if(current=="A08" && label=="استيراد"){ImportAdminFile("استيراد أصناف الكتالوج","Excel أو CSV|*.xlsx;*.csv",true);return true;}
        if(current=="A20" && label=="استيراد كشف"){ImportAdminFile("استيراد كشف التحصيل","كشف حساب|*.xlsx;*.csv;*.json",false);return true;}
        if(current=="A15" && label=="إسناد / تغيير")
        {
            var row=activeTables.FirstOrDefault()?.Grid?.SelectedItem as ReferenceRow ?? activeTables.FirstOrDefault()?.All.FirstOrDefault();
            if(row==null){DesktopDetails(label,"لا توجد شحنة محددة.");return true;}
            DesktopPick($"إسناد مندوب للشحنة {row.Cells[0]}",new[]{"عبدالله أ.","سالم م.","أحمد ق."},courier=>
            {
                row.Cells[2]=courier;row.Cells[3]="جاهز (تجربة)";
                ApplyDesktopFilters();
                activity.Text=$"تم إسناد {row.Cells[0]} إلى {courier} محليًا.";
            });
            return true;
        }
        if(current=="A38" && label=="معاينة الويب")
        {
            DesktopDetails("قنوات الظهور — سياسة مقطوب","وفق متطلبات مقطوب المعتمدة لا توجد واجهة ويب؛ المعاينة متاحة لتطبيق الهاتف فقط.");
            return true;
        }
        if(current=="A38" && label=="معاينة الهاتف")
        {
            DesktopDetails("معاينة ترتيب تطبيق الهاتف",string.Join("\n",DesktopValues().Select(p=>p.Key+" · "+p.Value)));
            return true;
        }
        if(current=="A37" && label=="معاينة في المتجر")
        {
            DesktopDetails("معاينة قواعد الطلب للمتجر",string.Join("\n",DesktopValues().Select(p=>p.Key+" · "+p.Value))+"\n\nملاحظة: الدفع عند الاستلام للمطاعم القريبة فقط وفق مسافة الطريق التي تحددها الإدارة.");
            return true;
        }
        if(current=="A46" && label=="إنهاء الجلسة")
        {
            var row=activeTables.FirstOrDefault()?.Grid?.SelectedItem as ReferenceRow ?? activeTables.FirstOrDefault()?.All.FirstOrDefault();
            if(row==null){DesktopDetails(label,"حدد جلسة موظف من الجدول أولًا.");return true;}
            var reason=DesktopValues().GetValueOrDefault("سبب إنهاء الجلسة","");
            DesktopEdit(label,new Dictionary<string,string>{{"الموظف",row.Cells[0]},{"الجهاز",row.Cells[2]},{"السبب",reason}},values=>
            {
                row.Cells[4]="تم الإنهاء (تجربة)";
                SaveTrial(current,label,values);
            },values=>string.IsNullOrWhiteSpace(values["السبب"])?"اكتب سبب إنهاء الجلسة.":null);
            return true;
        }
        if(Text(node,"kind")=="tab")return false;
        if(TryAdminCreate(label))return true;
        if(label.Contains("رفض")||label.Contains("طلب دليل")||label.Contains("إثبات بديل")||label.Contains("تعليق بسبب"))
        {
            DesktopEdit(label,new Dictionary<string,string>{{"السبب",""},{"ملاحظة",""}},values=>
                SaveTrial(current,label,values),values=>string.IsNullOrWhiteSpace(values["السبب"])?"اكتب سبب الإجراء.":null);
            return true;
        }
        if(label.Contains("اختبار") || label.Contains("استعلام"))
        {
            DesktopDetails(label,"تفعيل هذا الفحص يحتاج اتصال الخدمة المهيأ. يمكنك مراجعة بيانات الجهة والسجل المحلي من الواجهة.");
            return true;
        }
        if(label.Contains("معاينة") && Text(node,"behavior")=="inspect")
        {
            DesktopDetails(label,string.Join("\n",DesktopValues().Select(p=>p.Key+" · "+p.Value)));
            return true;
        }
        if(Text(node,"behavior")=="inspect" && selectedReferenceOrigin==current && selectedReferenceRow!=null &&
            activeTables.Any(t=>t.All.Contains(selectedReferenceRow)) &&
            ReferenceChoiceOptions(label)==null && label is not ("اليوم" or "الفترة" or "الوقت"))
        {
            DesktopDetails(label,string.Join("\n",selectedReferenceColumns.Zip(selectedReferenceRow.Cells,(k,v)=>k+" · "+v)));
            return true;
        }
        return false;
    }

    void ImportAdminFile(string title,string filter,bool expectCatalogXlsx)
    {
        var picker=new Microsoft.Win32.OpenFileDialog {Title=title,Filter=filter,Multiselect=false};
        if(picker.ShowDialog(this)!=true){activity.Text="تم إلغاء اختيار الملف.";return;}
        try
        {
            var info=new System.IO.FileInfo(picker.FileName);
            if(info.Length==0)throw new System.IO.InvalidDataException("الملف المختار فارغ.");
            if(info.Length>10*1024*1024)throw new System.IO.InvalidDataException("حجم الملف يتجاوز 10 ميغابايت.");
            var ext=System.IO.Path.GetExtension(picker.FileName).ToLowerInvariant();
            if(ext==".xlsx")
            {
                var sheet=ReadDesktopXlsx(picker.FileName);
                if(expectCatalogXlsx && !sheet.Columns.Any(c=>c.Contains("اسم")||c.Contains("الصنف")))
                    throw new System.IO.InvalidDataException("استخدم أعمدة الكتالوج الصالحة في ملف Excel.");
                DesktopDetails(title,$"{info.Name}\nتمت قراءة {sheet.Rows.Count} صف بنجاح للمعاينة المحلية.\nالأعمدة: {string.Join(" · ",sheet.Columns)}");
            }
            else if(ext is ".csv" or ".json")
            {
                var lines=System.IO.File.ReadAllLines(picker.FileName);
                if(lines.Length<2 && ext==".csv")throw new System.IO.InvalidDataException("ملف CSV لا يحتوي صفوف بيانات.");
                DesktopDetails(title,$"{info.Name}\nتمت قراءة {lines.Length} سطر للمعاينة المحلية.");
            }
            else
            {
                throw new System.IO.InvalidDataException("صيغة الملف غير مدعومة لهذا الاستيراد.");
            }
        }
        catch(Exception error) when(error is System.IO.IOException or System.IO.InvalidDataException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            DesktopDetails(title,error.Message is "الملف المختار فارغ." or "حجم الملف يتجاوز 10 ميغابايت." or "استخدم أعمدة الكتالوج الصالحة في ملف Excel." or "ملف CSV لا يحتوي صفوف بيانات." or "صيغة الملف غير مدعومة لهذا الاستيراد." ? error.Message : "تعذّرت قراءة الملف. تأكد من صلاحية الملف وتطابق الأعمدة مع نموذج الاستيراد.");
        }
    }

    bool TryAdminCreate(string label)
    {
        var fields=(current,label) switch
        {
            ("A10","قسم جديد") => new[]{"اسم القسم","المجموعة","الترتيب"},
            ("A10","وحدة جديدة") => new[]{"نوع الوحدة","الرمز","أين تظهر","النطاق"},
            ("A14","إضافة مورد") => new[]{"الاسم","المنطقة","الهاتف"},
            ("A17","شركة شحن جديدة") => new[]{"الشركة","المحافظة","المنطقة","رسوم نموذجية"},
            ("A17","إضافة منطقة") => new[]{"المحافظة","المنطقة","المسار","الشركة","رسوم نموذجية"},
            ("A18","إنشاء تذكرة") => new[]{"الطلب","النوع","الوصف","الأولوية"},
            ("A25","إضافة جهة") => new[]{"الجهة","النوع","التحصيل","التسوية","بيئة الربط"},
            ("A26","حملة جديدة") => new[]{"الحملة","النوع","مصدر الخصم","الشرط"},
            ("A27","قالب جديد") => new[]{"القالب","الجهة","نص الرسالة"},
            ("A29","مسير جديد") => new[]{"الفترة","القسم","ملاحظة"},
            _ => Array.Empty<string>()
        };
        if(fields.Length==0)return false;
        DesktopEdit(label,fields.ToDictionary(key=>key,_=>""),values=>
        {
            SaveTrial(current,label,values);
        },values=>string.IsNullOrWhiteSpace(values[fields[0]])?"أكمل "+fields[0]+".":null);
        return true;
    }

    void PickDesktopAttachment()
    {
        var picker=new Microsoft.Win32.OpenFileDialog
        {
            Title="إرفاق ملف للجلسة",Filter="مستند أو صورة|*.pdf;*.png;*.jpg;*.jpeg",Multiselect=false
        };
        if(picker.ShowDialog(this)!=true){activity.Text="تم إلغاء اختيار المرفق.";return;}
        var ext=System.IO.Path.GetExtension(picker.FileName).ToLowerInvariant();
        if(ext is not (".pdf" or ".png" or ".jpg" or ".jpeg"))
        {
            DesktopDetails("المرفق","صيغة الملف غير مدعومة. اختر PDF أو PNG أو JPEG.");
            return;
        }
        var file=new System.IO.FileInfo(picker.FileName);
        if(file.Length==0){DesktopDetails("المرفق","الملف المختار فارغ.");return;}
        if(file.Length>10*1024*1024){DesktopDetails("المرفق","حجم المرفق الأقصى 10 ميغابايت.");return;}
        try {using var _=System.IO.File.OpenRead(picker.FileName);}
        catch(Exception){DesktopDetails("المرفق","تعذرت قراءة الملف المختار.");return;}
        if(!desktopAttachments.TryGetValue(current,out var list))desktopAttachments[current]=list=new();
        list.Add(file.Name);
        DesktopDetails("المرفق",file.Name+"\nتم اختياره لهذه الجلسة.");
    }

    void MountAdminUploads()
    {
        var page=screens.Single(s=>Text(s,"id")==current);
        var layers=page.GetProperty("layers").EnumerateArray().ToList();
        foreach(var node in layers.Where(n=>Text(n,"type")=="text" &&
            (Text(n,"text").Contains("ارفع")||Text(n,"text").Contains("أرفق")||Text(n,"text").StartsWith("إرفاق"))))
        {
            var bounds=DesktopUploadBounds(node);
            if(layers.Any(n=>Text(n,"type")=="action" && Bounds(n.GetProperty("box")).Contains(
                new Point(bounds.X+bounds.Width/2,bounds.Y+bounds.Height/2))))continue;
            var upload=new Button {Width=bounds.Width,Height=bounds.Height,Background=System.Windows.Media.Brushes.Transparent,
                BorderThickness=new Thickness(0),ToolTip=Text(node,"text")};
            System.Windows.Automation.AutomationProperties.SetName(upload,"اختيار مرفق");
            upload.Click+=(_,_)=>PickDesktopAttachment();
            Canvas.SetLeft(upload,bounds.X);Canvas.SetTop(upload,bounds.Y);canvas.Children.Add(upload);
        }
    }

    void MountAdminSupplementActions()
    {
        var screen=screens.Single(s=>Text(s,"id")==current);
        if(!screen.TryGetProperty("planExtension",out _))return;
        foreach(var heading in screen.GetProperty("layers").EnumerateArray().Where(n=>Text(n,"type")=="text" && Number(n,"weight")>=700 && Number(n,"size")==13))
        {
            var title=Text(heading,"text");
            var button=new Button {Background=System.Windows.Media.Brushes.Transparent,BorderThickness=new Thickness(0),
                Width=heading.GetProperty("box")[2].GetDouble(),Height=25,ToolTip=title,Content=""};
            System.Windows.Automation.AutomationProperties.SetName(button,title);
            Canvas.SetLeft(button,heading.GetProperty("box")[0].GetDouble());Canvas.SetTop(button,heading.GetProperty("box")[1].GetDouble());
            button.Click+=(_,_)=>OpenAdminSupplement(title);
            canvas.Children.Add(button);
        }
    }

    void OpenAdminSupplement(string title)
    {
        if(current=="A47" && title=="إضافة بطاقة")
        {
            DesktopEdit(title,new Dictionary<string,string>{{"القيمة",""},{"العملة","YER"},{"سبب الإضافة",""}},values=>
            {
                values["مرجع المعاينة"]="DEMO-"+(localCards.Count+1).ToString("0000");
                localCards.Add(values);SaveTrial(current,title,values);
            },values=>!TryDesktopAmount(values["القيمة"],out _)?"أدخل قيمة موجبة.":null);
            return;
        }
        if(current=="A47" && title=="البطاقات")
        {
            DesktopDetails(title,localCards.Count==0?"لا توجد بطاقات في جلسة المعاينة.":
                string.Join("\n\n",localCards.Select(c=>string.Join("\n",c.Select(p=>p.Key+" · "+p.Value)))));
            return;
        }
        if(current=="A50")
        {
            if(title=="طلب تجربة استعادة")
                DesktopDetails(title,"تحذير أمان: تُنفذ تجربة الاستعادة في بيئة معزولة فقط وبمرجع نسخة معتمد؛ لا يجري أي استرجاع فوق بيانات الإنتاج أو بيانات الجلسة.\nالحالة الحالية: بانتظار دليل فعلي من نظام النسخ.");
            else if(title=="آخر نسخة واختبار استعادة")
                DesktopDetails(title,"• آخر نسخة أُخذت: لا توجد نسخة متصلة مسجلة.\n• آخر اختبار استعادة معزول: لم يُنفذ بعد.\nيُفصل دائمًا بين تاريخ أخذ النسخة وتاريخ نجاح اختبار استعادتها.");
            else
                DesktopDetails(title,"بانتظار خدمة النسخ ودليل استعادة معزولة. تُراجع النسخ والمرفقات والمفاتيح ونقطة الاستعادة من بيئة التشغيل المعتمدة.");
            return;
        }
        if(current=="A49")
        {
            var req=DesktopValues().GetValueOrDefault("الطلب","").Trim();
            if(req=="" || req=="الطلب")
            {
                DesktopDetails(title,"اكتب الطلب أولًا في حقل «الطلب» ثم افتح المعاينة. لا يُنفذ أي تعديل إلا عبر الخادم وبعد فحص صلاحية المستخدم وتأكيده.");
                return;
            }
            DesktopDetails(title,$"الطلب المدخل: {req}\n\n• فحص الصلاحيات: يتبع صلاحية الموظف الحالي في الخادم (خاصة بيانات الرواتب والموظفين وسعر الصرف).\n• الحالة: يتطلب خدمة مساعد الإدارة على الخادم لمعاينة السجل ونسخته ثم التأكيد.");
            return;
        }
        DesktopDetails(title,"المعلومات المعروضة من خطة المشروع. الربط التشغيلي يعتمد على خدمة النظام.");
    }
}

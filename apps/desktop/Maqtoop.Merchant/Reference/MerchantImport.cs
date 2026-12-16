using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Maqtoop.Desktop.Core;
using Microsoft.Win32;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    static readonly string[] ImportColumns=["اسم الصنف","الماركة","الموديل","اللون","السعة GB","الذاكرة GB","سعر التوريد YER","الكمية","الوصف"];
    static JsonObject ImportProduct(string[] fields)
    {
        var v=fields.Select(x=>x.Trim()).ToArray();
        if(v.Length!=9 || v.Any(string.IsNullOrEmpty) || v.Take(4).Any(x=>x.Length>200) || v[8].Length>4000)
            throw new InvalidDataException("راجع الحقول الفارغة وطول النصوص");
        int Read(int i)
        {
            if(!int.TryParse(NormalizeDecimalInput(v[i]),out var n) || n is <1 or >999999999)
                throw new InvalidDataException("راجع "+ImportColumns[i]);
            return n;
        }
        if(!TryParsePositiveAmount(v[6],out var price))throw new InvalidDataException("سعر التوريد غير صالح");
        return new(){["category"]="phone",["condition"]="new",["currency"]="YER",["brand"]=v[1],["model"]=v[2],
            ["color"]=v[3],["storageGb"]=Read(4),["ramGb"]=Read(5),["suggestedTitle"]=v[0],["supplyAmount"]=price,
            ["initialQuantity"]=Read(7),["description"]=v[8],["proposedWarranty"]="",["mediaAssetIds"]=new JsonArray(),["warrantyOptions"]=new JsonArray()};
    }

    FrameworkElement ImportPage()
    {
        var branch=liveSelectedBranch!;
        var status=TradeText("استخدم الورقة الأولى بترتيب القالب. تُحفظ المنتجات كمسودات ولا تُنشر تلقائيًا.");
        var preview=TradeStack();
        var jobs=new List<(int Line,WriteIntent Intent)>();
        var import=SettingsAction("حفظ المسودات",null,true);
        import.IsEnabled=false;
        void Template()
        {
            var picker=new SaveFileDialog{FileName="maqtoop-products.xlsx",Filter="Excel|*.xlsx"};
            try {if(picker.ShowDialog(this)==true)SaveDesktopSheet(picker.FileName,new DesktopSheet(ImportColumns,new()));}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){status.Text="تعذر حفظ الملف. اختر مجلدًا متاحًا.";}
        }
        void Load()
        {
            var picker=new OpenFileDialog{Filter="Excel|*.xlsx"};
            if(picker.ShowDialog(this)!=true)return;
            jobs.Clear();preview.Children.Clear();import.IsEnabled=false;
            try
            {
                var sheet=ReadDesktopXlsx(picker.FileName,ImportColumns.Length);
                if(!sheet.Columns.SequenceEqual(ImportColumns))throw new InvalidDataException("استخدم عناوين القالب الحالي بنفس الترتيب.");
                var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int number=1,invalid=0;
                preview.Children.Add(TradeRow(true,"صف","الصنف","سعر التوريد","الكمية","التحقق"));
                foreach(var row in sheet.Rows)
                {
                    number++;
                    if(row.All(string.IsNullOrWhiteSpace))continue;
                    var result="جاهز";
                    try
                    {
                        var data=ImportProduct(row);
                        var key=new JsonArray("brand","model","color","storageGb","ramGb");
                        var fingerprint=string.Join("\u001f",key.Select(k=>Cell(data,k!.ToString())));
                        if(!keys.Add(fingerprint))throw new InvalidDataException("صنف مكرر في الملف");
                        jobs.Add((number,CatalogIntents.ImportDraft(branch.Id,data)));
                    }
                    catch(InvalidDataException e){result=e.Message;invalid++;}
                    if(number<=51 || result!="جاهز" && invalid<51)
                        preview.Children.Add(TradeRow(false,number.ToString(),row[0][..Math.Min(90,row[0].Length)],row[6][..Math.Min(20,row[6].Length)],row[7][..Math.Min(13,row[7].Length)],result));
                }
                status.Text=$"جاهز {jobs.Count} · أخطاء {invalid} · عرض أول 50 صفًا وأول 50 خطأ. صحّح الأخطاء قبل الحفظ.";
                import.IsEnabled=invalid==0 && jobs.Count>0;
            }
            catch(InvalidDataException e){status.Text=e.Message;}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Xml.XmlException or ArgumentException)
            {status.Text="تعذرت قراءة ملف Excel. راجع القالب وصلاحيات الملف.";}
        }
        var select=TradeButton("اختيار ملف ومعاينته",Load);
        import.Click+=async (_,_)=>{
            var stamp=liveGuard?.Capture();
            if(stamp==null || liveApi==null || !import.IsEnabled)return;
            if(!ShowReferencePrompt(this,"استيراد الجوالات",$"حفظ {jobs.Count} مسودة في {branch.Label}؟ تكرار نفس الصف يعيد المسودة السابقة.","حفظ"))return;
            import.IsEnabled=select.IsEnabled=false;
            int total=jobs.Count;
            try
            {
                while(jobs.Count>0)
                {
                    if(!liveGuard!.IsCurrent(stamp) || liveSelectedBranch?.Id!=branch.Id || current!="M21")return;
                    var job=jobs[0];status.Text=$"حفظ الصف {job.Line} · اكتمل {total-jobs.Count} من {total}";
                    await liveApi.SendDraftAsync(stamp.Session.Token,job.Intent);
                    jobs.RemoveAt(0);
                }
                if(liveGuard!.IsCurrent(stamp) && liveSelectedBranch?.Id==branch.Id)
                {
                    await RefreshMerchantLiveAsync();
                    if(current=="M21" && liveGuard.IsCurrent(stamp) && liveSelectedBranch?.Id==branch.Id)Navigate("M20");
                }
            }
            catch(Exception ex)
            {
                if(liveGuard!.HandleDenied(ex,stamp))return;
                status.Text=$"توقف بعد {total-jobs.Count} من {total}. راجع الصف {jobs.FirstOrDefault().Line} أو أعد المحاولة.";
            }
            finally { select.IsEnabled=true; import.IsEnabled=jobs.Count>0; }
        };
        return TradeCard("استيراد مسودات الجوالات الجديدة",status,TradeActions(TradeButton("تحميل نموذج Excel",Template),select,import),preview);
    }
}

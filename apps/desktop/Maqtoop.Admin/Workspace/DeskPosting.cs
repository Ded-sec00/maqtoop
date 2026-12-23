using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Maqtoop.Desktop.Core;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    static readonly Dictionary<string,string> PostingHelp=new()
    {
        ["A10"]="اكتب - للقسم الرئيسي، أو اسم قسم موجود للقسم الأب.",
        ["A23"]="اختر قبض أو صرف أو تحويل. يُخصم المبلغ من الحساب الأول ويضاف للثاني. لا يتم دفع خارجي.",
        ["A24"]="سجّل سعرًا مرجعيًا بتاريخ YYYY-MM-DD. لا يعاد تقييم الأرصدة تلقائيًا.",
        ["A54"]="اختر دفعة من سجل المخزون. يُرحّل الفرق بتكلفة شرائها إلى حساب فروق الجرد.",
        ["A55"]="اختر الدفعة المصدر من السجل. يتطلب التحويل الفوري تطابق الكميتين. استخدم رمز مخزن مختلفًا للوجهة.",
        ["A61"]="مرجع الاتفاق هو رمز المورد الفريد الذي يُستخدم في فاتورة الشراء.",
        ["A69"]="اكتب - للحساب الرئيسي. الأنواع المتاحة تشمل أصل، التزام، حقوق ملكية، إيراد، مصروف، صندوق، مخزون، ذمم الموردين، فروق الجرد. استخدم رمز عملة مثل YER.",
        ["A70"]="اختر حسابين مختلفين بالعملة نفسها من الأرصدة، مع مبلغين متساويين. لا تستخدم حساب المخزون لقيد يدوي.",
        ["A75"]="استخدم مرجع الاتفاق للمورد ورمزًا للمخزن. فاتورة لصنف واحد. يزيد المخزون وتُسجّل الدفعة على الصندوق والباقي على ذمم الموردين.",
        ["A78"]="الاسم فريد في هذا السجل. استخدم تاريخ سريان بصيغة YYYY-MM-DD. لا ينشئ حساب دخول.",
        ["A79"]="أدخل اسم موظف مسجّل وتاريخي البداية والنهاية بصيغة YYYY-MM-DD. التسجيل لا يوافق على الطلب تلقائيًا."
    };

    static bool IsStockSelection(string id,string field) =>
        (id=="A54" && field=="رمز الصنف") || (id=="A55" && field=="رقم الدفعة");

    static string PostingValue(string id,string field,string value)
    {
        if(!IsStockSelection(id,field))return value;
        var parts=value.Split(':');
        return parts.Length==3 ? $"دفعة {parts[0]} · مخزن {parts[1]}" : "اختر دفعة من المخزون";
    }

    void AddPostingControls(string id,Panel panel,Dictionary<string,TextBox> inputs,StackPanel preview,WrapPanel actions,TextBlock note,List<Action>? onDraftUpdated=null)
    {
        if(!PostingHelp.TryGetValue(id,out var help))return;
        var page=deskBody;
        var path=new[]{"v1","admin","drafts",id,"execute"};
        var history=new StackPanel();
        var view=DeskButton(id is "A54" or "A55" ? "اختيار دفعة من المخزون" : id is "A23" or "A70" ? "اختيار الحسابات والأرصدة" : "السجل والأرصدة",()=>{});
        actions.Children.Add(view);
        panel.Children.Insert(1,new Border{Background=Paint("#FFF0F2"),CornerRadius=new CornerRadius(8),
            Margin=new Thickness(0,10,0,8),Padding=new Thickness(12,8,12,8),Child=Caption(help,13,"#AB142A")});
        panel.Children.Add(history);
        var commit=DeskButton("تأكيد التنفيذ",()=>{},true,"shield");
        actions.Children.Add(commit);
        commit.IsEnabled=false;
        bool busy=false;
        (int Revision,string Hash)? previewedSnapshot=null;
        void InvalidatePreview()
        {
            previewedSnapshot=null;
            preview.Children.Clear();
            commit.IsEnabled=false;
        }
        onDraftUpdated?.Add(InvalidatePreview);
        void Freeze(bool value)
        {
            busy=value;actions.IsEnabled=!value;history.IsEnabled=!value;
            foreach(var input in inputs.Values)input.IsReadOnly=value;
        }
        foreach(var input in inputs.Values)input.TextChanged+=(_,_)=>{previewedSnapshot=null;commit.IsEnabled=false;};
        ((Button)actions.Children[0]).Click+=(_,_)=>{
            previewedSnapshot=null;
            commit.IsEnabled=false;
            if(preview.Children.Count==0)return;
            var rev=deskRevisions.GetValueOrDefault(id);
            var currentHash=ComputeDeskFieldsHash(inputs.Select(p=>new KeyValuePair<string,string>(p.Key,p.Value.Text)));
            if(rev<=0 || !deskSavedSnapshots.TryGetValue(id,out var saved) || saved.Revision!=rev)
            {
                note.Text="احفظ مسودة أولًا ثم أعد المعاينة لتأكيد التنفيذ.";
                return;
            }
            if(saved.Hash!=currentHash)
            {
                note.Text="عُدّلت الحقول بعد آخر حفظ. احفظ المسودة أولًا ثم أعد المعاينة لتأكيد التنفيذ.";
                return;
            }
            previewedSnapshot=(rev,currentHash);
            commit.IsEnabled=true;
        };
        void Report(Exception ex)
        {
            if(ex is ApiException { Status:401 } && liveGuard?.Capture() is {} active)
                liveGuard.HandleDenied(ex,active);
            else note.Text=ex switch {
                ApiException { Status:403 }=>"حسابك غير مخوّل لهذا السجل أو لتنفيذ العملية.",
                ApiException { Code:"INSUFFICIENT_CASH" }=>"رصيد الصندوق غير كافٍ.",
                ApiException { Code:"MISSING_CONTROL" }=>"أنشئ حسابات الرقابة المطلوبة للعملة أولًا.",
                ApiException { Code:"DUPLICATE_DOCUMENT" }=>"مرجع مسجل من قبل أو فترة متداخلة.",
                ApiException { Code:"REVISION_CHANGED" or "STALE_DOCUMENT" }=>"تغيّرت نسخة المسودة على الخادم. أعد الاسترجاع والمعاينة قبل التنفيذ.",
                ApiException { Status:409 }=>"تغيّرت البيانات. راجع السجل والنسخة المحفوظة قبل المحاولة.",
                ApiException { Status:400 }=>"راجع القيم والعملة والمراجع والكميات.",
                _=>"تعذر تأكيد النتيجة. راجع السجل قبل إعادة المحاولة بنفس النسخة."
            };
        }
        async Task Read()
        {
            if(busy||page!=deskBody||liveApi==null||liveGuard?.Capture() is not {} stamp)return;
            Freeze(true);history.Children.Clear();
            try
            {
                var result=await liveApi.GetJsonAsync(stamp.Session.Token,path);
                if(!liveGuard.IsCurrent(stamp)||page!=deskBody)return;
                if(result["stock"] is JsonArray stock)
                {
                    history.Children.Add(Caption("كميات مخازن الإدارة · أحدث 100 رصيد",16,Ink,true));
                    if(stock.Count==0)history.Children.Add(Caption("لا توجد دفعات مسجلة. سجّل استلام فاتورة شراء أولًا.",14,Muted));
                    foreach(var row in stock.OfType<JsonObject>())
                    {
                        var code=row["lot"]+":"+row["warehouse"]+":"+row["revision"];
                        var label=$"{row["sku"]}   ·   {row["warehouse"]}   ·   الرصيد {row["quantity"]}   ·   دفعة {row["lot"]}";
                        if(id=="A75"){history.Children.Add(Caption(label));continue;}
                        history.Children.Add(DeskButton(label,()=>{
                            inputs[id=="A54"?"رمز الصنف":"رقم الدفعة"].Text=code;
                            if(id=="A54")inputs["الكمية الدفترية"].Text=row["quantity"]!.ToString();
                            else inputs["مخزن المصدر"].Text=row["warehouse"]!.ToString();
                            inputs.Values.First().BringIntoView();
                        }));
                    }
                }
                if(result["balances"] is JsonArray balances)
                {
                    history.Children.Add(Caption("أرصدة الحسابات · مدين موجب ودائن سالب",16,Ink,true));
                    if(balances.Count==0)history.Children.Add(Caption("لا توجد حسابات. أضف حسابًا من دليل الحسابات أولًا.",14,Muted));
                    foreach(var row in balances.OfType<JsonObject>())
                    {
                        var code=row["code"]!.ToString();
                        var currency=row["currency"]!.ToString();
                        var line=new WrapPanel { Margin=new Thickness(0,4,0,4) };
                        line.Children.Add(Caption($"{code}   ·   {row["label"]}   ·   {row["net"]} {currency}  "));
                        if(id is "A23" or "A70")
                        {
                            var targets=id=="A23" ? new[]{"من حساب","إلى حساب"} : new[]{"الحساب المدين","الحساب الدائن"};
                            foreach(var target in targets)
                            {
                                var select=DeskButton(target,()=>{
                                    var other=inputs[targets.First(x=>x!=target)];
                                    if(other.Text.Trim()==code){note.Text="اختر حسابين مختلفين.";note.BringIntoView();return;}
                                    var unit=inputs["العملة"];
                                    if(unit.Text.Length>0 && unit.Text!=currency && other.Text.Length>0)
                                    {note.Text="اختر حسابين بالعملة نفسها.";note.BringIntoView();return;}
                                    unit.Text=currency;
                                    inputs[target].Text=code;
                                    inputs[target].BringIntoView();
                                });
                                System.Windows.Automation.AutomationProperties.SetName(select,target+" "+code);
                                line.Children.Add(select);
                            }
                        }
                        history.Children.Add(line);
                    }
                }
                history.Children.Add(Caption("آخر 50 عملية منفذة",16,Ink,true));
                var items=result["items"]!.AsArray();
                if(items.Count==0)history.Children.Add(Caption("لا توجد عمليات بعد.",14,Muted));
                foreach(var item in items.OfType<JsonObject>())
                {
                    var summary=string.Join("   ·   ",item["fields"]!.AsObject().Take(3).Select(pair=>pair.Key+" "+PostingValue(id,pair.Key,pair.Value?.ToString()??"")));
                    history.Children.Add(DeskCard(Caption($"#{item["id"]}   {summary}",13),10));
                }
                history.BringIntoView();
            }
            catch(Exception ex){if(liveGuard.IsCurrent(stamp)&&page==deskBody)Report(ex);}
            finally{Freeze(false);}
        }
        view.Click+=async (_,_)=>await Read();
        commit.Click+=async (_,_)=>{
            var currentHash=ComputeDeskFieldsHash(inputs.Select(p=>new KeyValuePair<string,string>(p.Key,p.Value.Text)));
            var rev=deskRevisions.GetValueOrDefault(id);
            deskSavedSnapshots.TryGetValue(id,out var savedSnapshot);
            if(busy||page!=deskBody||liveApi==null||liveGuard?.Capture() is not {} stamp||
               !CanCommitDeskPreview(preview.Children.Count,rev,deskSavedSnapshots.ContainsKey(id)?savedSnapshot:null,previewedSnapshot,currentHash))
            {
                InvalidatePreview();
                note.Text="تغيّرت البيانات أو النسخة بعد المعاينة. احفظ المسودة ثم أعد المعاينة.";
                return;
            }
            var fields=new JsonObject();
            foreach(var (key,input) in inputs)fields[key]=input.Text.Trim();
            var text=string.Join("\n",inputs.Select(p=>p.Key+"  "+PostingValue(id,p.Key,p.Value.Text.Trim())));
            if(!ShowReferencePrompt(this,"تأكيد "+DeskForms[id].Name,text+"\nتنفيذ النسخة "+rev+" وتسجيلها في السجل؟","تنفيذ"))return;
            if(!liveGuard.IsCurrent(stamp)||page!=deskBody)return;
            Freeze(true);
            try
            {
                var request=WriteIntent.New("POST",path,new JsonObject {["revision"]=rev,["fields"]=fields});
                var result=await liveApi.SendJsonAsync(stamp.Session.Token,request);
                if(!liveGuard.IsCurrent(stamp)||page!=deskBody)return;
                string number=result["receipt"]!.GetValue<string>();
                history.Children.Clear();InvalidatePreview();
                note.Text=(result["replayed"]!.GetValue<bool>()?"سبق تسجيل العملية رقم ":"تم تسجيل العملية رقم ")+number;
                note.BringIntoView();
            }
            catch(Exception ex){if(liveGuard.IsCurrent(stamp)&&page==deskBody)Report(ex);}
            finally{Freeze(false);}
        };
    }
}
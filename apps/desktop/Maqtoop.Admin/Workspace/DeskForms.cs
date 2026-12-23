using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Maqtoop.Desktop.Core;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    WriteIntent? pendingDeskMessage;
    bool sendingDeskMessage;
    void DeskChat(Panel body)
    {
        if(deskCommerceFailed)return;
        var composer=new StackPanel();
        composer.Children.Add(Caption("رسالة داخلية لفريق الإدارة",16,Ink,true));
        var input=DeskInput("نص الرسالة",deskInputs.GetValueOrDefault("A48",""));
        input.MaxLength=2000;input.AcceptsReturn=true;input.TextWrapping=TextWrapping.Wrap;input.Height=78;
        input.Margin=new Thickness(0,8,0,8);
        composer.Children.Add(input);
        var status=Caption("",13,Red);
        composer.Children.Add(status);
        input.TextChanged+=(_,_)=>{deskInputs["A48"]=input.Text;pendingDeskMessage=null;};
        var send=DeskButton("إرسال",()=>{} ,true,"send");
        send.IsEnabled=!sendingDeskMessage && !localDemoMode;
        if(localDemoMode)status.Text="الإرسال غير متاح في وضع العرض المحلي.";
        input.IsReadOnly=sendingDeskMessage||localDemoMode;
        send.Click+=async (_,_)=>{
            if(liveApi==null||liveGuard?.Capture() is not {} stamp||sendingDeskMessage)return;
            if(string.IsNullOrWhiteSpace(input.Text)){status.Text="اكتب رسالة أولًا.";return;}
            pendingDeskMessage??=CatalogIntents.SendMessage("admin",input.Text);
            sendingDeskMessage=true;send.IsEnabled=false;input.IsReadOnly=true;
            try
            {
                var result=await liveApi.SendJsonAsync(stamp.Session.Token,pendingDeskMessage);
                if(!liveGuard.IsCurrent(stamp))return;
                if(result["sent"]?.GetValue<bool>()!=true)throw new InvalidOperationException();
                pendingDeskMessage=null;deskInputs.Remove("A48");input.Clear();
                await RefreshAdminLiveAsync();
            }
            catch(Exception ex)
            {
                if(liveGuard.IsCurrent(stamp)&&!liveGuard.HandleDenied(ex,stamp))
                    status.Text="تعذر تأكيد الإرسال. أعد المحاولة بالرسالة نفسها.";
            }
            finally
            {
                sendingDeskMessage=false;
                send.IsEnabled=true;input.IsReadOnly=false;
                if(liveGuard.IsCurrent(stamp)&&current=="A48"&&!input.IsLoaded)MountDesk();
            }
        };
        composer.Children.Add(send);body.Children.Add(DeskCard(composer));
        var messages=liveAdminMessages.Where(m=>ValueOf(m,"channel")=="admin").ToArray();
        deskCount=messages.Length;
        if(messages.Length==0)body.Children.Add(DeskCard(Caption("لا توجد رسائل داخلية بعد.",14,Muted)));
        foreach(var m in messages)
        {
            var block=new StackPanel();
            block.Children.Add(Caption(ValueOf(m,"senderLogin")+"   ·   "+ValueOf(m,"createdAt"),13,Muted,true));
            block.Children.Add(Caption(ValueOf(m,"body"),15));body.Children.Add(DeskCard(block));
        }
    }

    static readonly HashSet<string> DeskNumbers=new(("الكمية،الكمية المستلمة،ترتيب العرض،نسبة العمولة،المبلغ،سعر الصرف،قيمة الخصم،الأجر،الرسوم،المبلغ المتوقع،المبلغ المستلم،القيمة،السعر الأصلي،السعر البديل،الكمية الدفترية،الكمية الفعلية،الكمية المرسلة،عدد الطرود المطلوبة،عدد الطرود المستلمة،مسافة الطريق،حد المسافة،عدد الطلبات،عدد الطلبات المسلّمة،مدين،دائن،عدد القيود المعلقة،الرصيد المتاح،تكلفة الوحدة،المدفوع،المبلغ المردود،قيمة السلفة،عدد الأقساط،العمولات،الاستقطاعات،قيمة البطاقة،المبلغ المستخدم،تكلفة التوصيل،رسوم التوصيل").Split('،'));

    static bool DeskNumber(string raw,out decimal amount)
    {
        var normalized=string.Concat(raw.Trim().Select(c=>c is >= '٠' and <= '٩'?(char)('0'+c-'٠'):c=='٫'?'.':c));
        return decimal.TryParse(normalized,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out amount)&&amount is >=0 and <=1000000000000m;
    }

    internal static string DeskCalculation(string id, Dictionary<string,decimal> values)
    {
        decimal N(string name)=>values[name];
        return id switch
        {
            "A45"=>$"فرق التحصيل: {N("المبلغ المستلم")-N("المبلغ المتوقع"):N2}",
            "A52"=>$"فرق السعر: {N("السعر البديل")-N("السعر الأصلي"):N2}",
            "A54"=>$"فرق الجرد: {N("الكمية الفعلية")-N("الكمية الدفترية")}",
            "A55"=>$"فرق الاستلام: {N("الكمية المستلمة")-N("الكمية المرسلة")}",
            "A56"=>N("عدد الطرود المطلوبة")==N("عدد الطرود المستلمة")?"عدد الطرود مطابق":"عدد الطرود غير مطابق. راجع الشحنة.",
            "A64"=>N("حد المسافة")<=0?"راجع الحد المعتمد":N("مسافة الطريق")<=N("حد المسافة")?"داخل النطاق المدخل":"خارج نطاق الدفع عند التسليم",
            "A67"=>N("عدد الطلبات المسلّمة")<N("عدد الطلبات")?"التسليم غير مكتمل":"راجع شروط الاستحقاق قبل اتخاذ القرار",
            "A68"=>N("قيمة الخصم")>N("السعر الأصلي")?"الخصم أكبر من السعر":$"بعد الخصم: {N("السعر الأصلي")-N("قيمة الخصم"):N2}",
            "A70"=>N("مدين")==N("دائن")&&N("مدين")>0?"القيد متوازن":"راجع طرفي القيد والمبلغ.",
            "A71"=>N("عدد القيود المعلقة")>0?"توجد قيود معلقة تمنع الإقفال":"راجع بقية شروط الإقفال",
            "A72"=>N("سعر الصرف")<=0?"سعر الصرف مطلوب":$"المقابل قبل الرسوم: {N("المبلغ")*N("سعر الصرف"):N2}",
            "A74"=>N("المبلغ")+N("الرسوم")>N("الرصيد المتاح")?"المبلغ والرسوم يتجاوزان المتاح":$"إجمالي الخصم: {N("المبلغ")+N("الرسوم"):N2}",
            "A75"=>$"الإجمالي: {N("الكمية")*N("تكلفة الوحدة"):N2}   ·   المتبقي: {N("الكمية")*N("تكلفة الوحدة")-N("المدفوع"):N2}",
            "A76"=>$"بعد الخصم والرد: {N("السعر الأصلي")-N("قيمة الخصم")-N("المبلغ المردود"):N2}",
            "A80"=>N("عدد الأقساط")<1||N("المدفوع")>N("قيمة السلفة")?"راجع المدفوع والأقساط":$"المتبقي: {N("قيمة السلفة")-N("المدفوع"):N2}",
            "A81"=>$"صافي الأجر: {N("الأجر")+N("العمولات")-N("الاستقطاعات"):N2}",
            "A85"=>N("المبلغ المستخدم")>N("قيمة البطاقة")?"رصيد غير كافٍ":$"الرصيد المتبقي: {N("قيمة البطاقة")-N("المبلغ المستخدم"):N2}",
            _=>""
        };
    }
    readonly Dictionary<string,int> deskRevisions=new();
    readonly Dictionary<string,(int Revision,string Hash)> deskSavedSnapshots=new();
    readonly Dictionary<string,(string Payload,WriteIntent Request)> draftRetries=new();

    internal static string ComputeDeskFieldsHash(IEnumerable<KeyValuePair<string,string>> pairs)
    {
        var sorted=new JsonObject();
        foreach(var pair in pairs.OrderBy(p=>p.Key,StringComparer.Ordinal))
            if(!string.IsNullOrWhiteSpace(pair.Value)) sorted[pair.Key]=pair.Value.Trim();
        var bytes=System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(sorted.ToJsonString()));
        return Convert.ToHexString(bytes);
    }

    internal static bool CanCommitDeskPreview(int previewCount,int currentRevision,(int Revision,string Hash)? savedSnapshot,(int Revision,string Hash)? previewedSnapshot,string currentHash) =>
        previewCount>0 && currentRevision>0 &&
        savedSnapshot is {} saved && saved.Revision==currentRevision && saved.Hash==currentHash &&
        previewedSnapshot is {} previewed && previewed.Revision==currentRevision && previewed.Hash==currentHash;

    Action? flushPendingDraft;
    void BindDraft(string id,Dictionary<string,TextBox> inputs,WrapPanel action,TextBlock note,List<Action>? onDraftUpdated=null)
    {
        var sourcePage=deskBody;
        string[] path=["v1","admin","drafts",id];
        var save=DeskButton("حفظ مسودة",()=>{});
        var load=DeskButton("استرجاع المسودة",()=>{});
        action.Children.Add(save);
        action.Children.Add(load);
        int changes=0;
        var editingSession=liveGuard?.Capture();
        Action? pending=null;
        void CancelPending()
        {
            changes++;
            if(ReferenceEquals(flushPendingDraft,pending))flushPendingDraft=null;
            pending=null;
        }
        async Task ScheduleSave()
        {
            CancelPending();
            var ticket=changes;
            if (!inputs.Values.Any(box=>!string.IsNullOrWhiteSpace(box.Text)))
            {
                note.Text="الحقول فارغة. بقيت النسخة السابقة محفوظة.";
                return;
            }
            note.Text="تغييرات بانتظار الحفظ…";
            pending=flushPendingDraft=()=>{
                if(ticket==changes && action.IsEnabled && editingSession!=null &&
                   liveGuard?.IsCurrent(editingSession)==true) _=Transfer(true);
            };
            await Task.Delay(1800);
            if(ticket!=changes || current!=id || !ReferenceEquals(sourcePage,deskBody))return;
            if(!action.IsEnabled || liveGuard?.IsActive!=true)
            {
                note.Text="لم تُحفظ التغييرات بعد. تحقق من الجلسة ثم اختر حفظ مسودة.";
                return;
            }
            await Transfer(true);
        }
        foreach(var input in inputs.Values)
            input.TextChanged+=(_,_)=>{
                if(!input.IsReadOnly && action.IsEnabled)_=ScheduleSave();
            };
        save.Click+=async (_,_)=>await Transfer(true);
        load.Click+=async (_,_)=>await Transfer(false);

        async Task Transfer(bool write)
        {
            if(liveApi==null||liveGuard?.Capture() is not {} stamp)
            {
                note.Text="سجّل الدخول للاتصال بالخادم.";
                return;
            }
            var fields=new JsonObject();
            foreach(var (key,box) in inputs)
                if(!string.IsNullOrWhiteSpace(box.Text)) fields[key]=box.Text.Trim();
            if(write && fields.Count==0){note.Text="أدخل حقلًا واحدًا على الأقل.";return;}
            if(!write && fields.Count!=0 && !ShowReferencePrompt(this,"استرجاع المسودة","استبدال المدخلات الحالية بالنسخة المحفوظة إن وجدت؟","استرجاع"))return;
            CancelPending();
            action.IsEnabled=false;
            foreach(var box in inputs.Values)box.IsReadOnly=true;
            note.Text=write?"جارٍ حفظ المسودة…":"جارٍ الاسترجاع…";
            try
            {
                JsonObject result;
                if(write)
                {
                    var body=new JsonObject { ["revision"]=deskRevisions.GetValueOrDefault(id), ["fields"]=fields };
                    var payload=body.ToJsonString();
                    if(!draftRetries.TryGetValue(id,out var retry)||retry.Payload!=payload)
                        draftRetries[id]=retry=(payload,WriteIntent.New("POST",path,body));
                    result=await liveApi.SendJsonAsync(stamp.Session.Token,retry.Request);
                }
                else result=await liveApi.GetJsonAsync(stamp.Session.Token,path);
                if(!liveGuard.IsCurrent(stamp)||(!write && sourcePage!=deskBody))return;
                var revision=result["revision"]!.GetValue<int>();
                var data=result["fields"]!.AsObject();
                if(write && (revision<=0||!JsonNode.DeepEquals(data,fields)))throw new InvalidOperationException();
                deskRevisions[id]=revision;
                draftRetries.Remove(id);
                if(revision==0)
                {
                    deskSavedSnapshots.Remove(id);
                    if(onDraftUpdated!=null)foreach(var cb in onDraftUpdated)cb();
                    note.Text="لا توجد مسودة محفوظة.";
                    return;
                }
                if(!write)
                    foreach(var (key,box) in inputs)box.Text=data[key]?.GetValue<string>()??"";
                var savedHash=ComputeDeskFieldsHash(data.Select(p=>new KeyValuePair<string,string>(p.Key,p.Value?.GetValue<string>()??"")));
                deskSavedSnapshots[id]=(revision,savedHash);
                if(sourcePage!=deskBody)return;
                if(onDraftUpdated!=null)foreach(var cb in onDraftUpdated)cb();
                note.Text=(write?"حُفظت المسودة الخاصة":"استُرجعت المسودة الخاصة")+$" · النسخة {revision} · {(PostingHelp.ContainsKey(id)?"أعد المعاينة ثم تأكيد التنفيذ.":"لم تُنفذ العملية.")}";
            }
            catch(Exception ex)
            {
                if(!liveGuard.IsCurrent(stamp)||liveGuard.HandleDenied(ex,stamp))return;
                note.Text=ex is ApiException {Status:409}
                    ?"توجد نسخة أحدث. احتفظ بتغييراتك قبل استرجاعها."
                    :write?"تعذر تأكيد الحفظ. أعد المحاولة بنفس المدخلات.":"تعذر استرجاع المسودة. بقيت مدخلاتك دون تغيير.";
            }
            finally
            {
                action.IsEnabled=true;
                foreach(var box in inputs.Values)box.IsReadOnly=false;
            }
        }
    }

    void DeskEditor(Panel body,DeskForm form)
    {
        var id=current;
        var panel=new StackPanel();
        panel.Children.Add(Caption(form.Name,18,Ink,true));
        panel.Children.Add(Caption(PostingHelp.ContainsKey(id)
            ?"تُحفظ المدخلات تلقائيًا بعد توقفك عن الكتابة. انتظر تأكيد الحفظ ثم عاين التفاصيل قبل تأكيد التنفيذ."
            :"تُحفظ المدخلات تلقائيًا كمسودة خاصة فقط. لا ينفّذ الحفظ العملية. لا تدخل أسرارًا.",13,Muted));
        var grid=new UniformGrid{Columns=ActualWidth<810?1:2,Margin=new Thickness(0,14,0,10)};
        var inputs=new Dictionary<string,TextBox>();
        var action=new WrapPanel();
        var note=Caption("",14,Red);
        var preview=new StackPanel();
        foreach(var field in form.Fields)
        {
            var block=new StackPanel {Margin=new Thickness(5)};
            var name=id+field;
            var box=DeskInput(field,deskInputs.GetValueOrDefault(name,""));
            box.MaxLength=1000;
            if(DeskNumbers.Contains(field))box.FlowDirection=FlowDirection.LeftToRight;
            box.TextChanged+=(_,_)=>{
                deskInputs[name]=box.Text;
                box.BorderBrush=Paint(Line);note.Text="";preview.Children.Clear();
            };
            inputs.Add(field,box);
            block.Children.Add(Caption(IsStockSelection(id,field) ? "دفعة المخزون" : field,13,Muted,true));
            if(IsStockSelection(id,field))
            {
                var selection=Caption(PostingValue(id,field,box.Text),14,Ink,true);
                selection.Margin=new Thickness(6,10,6,6);
                System.Windows.Automation.AutomationProperties.SetName(selection,"الدفعة المختارة");
                box.TextChanged+=(_,_)=>selection.Text=PostingValue(id,field,box.Text);
                block.Children.Add(selection);
            }
            else if(field is "العملة" or "عملة المصدر" or "عملة الهدف" or "نوع السند")
            {
                var options=field=="نوع السند" ? new[]{new OptionItem("قبض","قبض"),new OptionItem("صرف","صرف"),new OptionItem("تحويل","تحويل")}
                    : new[]{new OptionItem("YER","ريال يمني (YER)"),new OptionItem("SAR","ريال سعودي (SAR)"),new OptionItem("USD","دولار أمريكي (USD)")};
                var picker=new ComboBox { ItemsSource=options,DisplayMemberPath="Label",SelectedValuePath="Id",
                    MinHeight=37,Padding=new Thickness(8),Tag="desk-choice",ToolTip=field,SelectedValue=box.Text };
                System.Windows.Automation.AutomationProperties.SetName(picker,field);
                picker.SelectionChanged+=(_,_)=>{if(picker.SelectedValue is string value && !box.IsReadOnly)box.Text=value;};
                box.TextChanged+=(_,_)=>picker.SelectedValue=box.Text;
                picker.SetBinding(IsEnabledProperty,new System.Windows.Data.Binding("IsEnabled"){Source=action});
                block.Children.Add(picker);
            }
            else block.Children.Add(box);
            grid.Children.Add(block);
        }
        action.Children.Add(DeskButton("معاينة",()=>{
            preview.Children.Clear();
            var values=new Dictionary<string,decimal>();
            foreach(var (name,box) in inputs)
            {
                var raw=box.Text.Trim();
                bool numeric=DeskNumbers.Contains(name);
                decimal amount=0;
                if(IsStockSelection(id,name) && raw.Split(':').Length!=3)
                {
                    note.Text="اختر دفعة من المخزون قبل المعاينة.";
                    return;
                }
                if(raw=="" || (numeric&&!DeskNumber(raw,out amount)) ||
                    (numeric&&name.StartsWith("عدد")&&amount!=decimal.Truncate(amount)))
                {
                    note.Text=raw==""?"أدخل "+name:"تحقق من قيمة "+name;
                    box.BorderBrush=Paint(Red);box.Focus();return;
                }
                if(numeric)values[name]=amount;
            }
            note.Text="";
            preview.Children.Add(Caption("مراجعة المدخلات",16,Ink,true));
            foreach(var (name,box) in inputs)preview.Children.Add(Caption(name+"   ·   "+PostingValue(id,name,box.Text.Trim()),14));
            preview.Children.Add(Caption(DeskCalculation(id,values),16,Ink,true));
            preview.BringIntoView();
        },true,"eye"));
        var onDraftUpdated=new List<Action>();
        BindDraft(id,inputs,action,note,onDraftUpdated);
        action.Children.Add(DeskButton("مسح الحقول",()=>{
            if(inputs.Values.Any(x=>x.Text.Length!=0)&&ShowReferencePrompt(this,"مسح الحقول","مسح المدخلات المعروضة؟ تبقى المسودة المحفوظة على الخادم.","مسح"))
                foreach(var box in inputs.Values)box.Clear();
        }));
        panel.Children.Add(grid);panel.Children.Add(note);panel.Children.Add(action);panel.Children.Add(preview);
        AddPostingControls(id,panel,inputs,preview,action,note,onDraftUpdated);
        body.Children.Add(DeskCard(panel,20));
    }
}
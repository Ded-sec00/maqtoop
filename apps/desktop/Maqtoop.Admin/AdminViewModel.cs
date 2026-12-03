using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using System.Threading;
using Maqtoop.Desktop.Core;
using Maqtoop.Desktop.UI;

namespace Maqtoop.Admin;

public sealed record PrivatePhoto(string Id, ImageSource Source);
public sealed record DisplayField(string Label, string Value);

/// <summary>Private, memory-only administrative review state. Every response is scoped to its session and view.</summary>
public sealed partial class AdminViewModel : ObservableObject, IDisposable
{
 public SessionGuard Guard { get; }
 readonly Dispatcher dispatcher;
 Session? owner;
 long view, merchantRequest, branchRequest, listRequest, historyRequest, filterRequest;
 bool disposed, listBusy, detailBusy, historyBusy, decisionBusy, merchantBusy, branchBusy;
 string merchantQuery="", branchQuery="";
 public ObservableCollection<OptionItem> Merchants { get; }=[];
 public ObservableCollection<OptionItem> Branches { get; }=[];
 public ObservableCollection<Draft> Drafts { get; }=[];
 public ObservableCollection<RevisionRecord> Revisions { get; }=[];
 public ObservableCollection<PrivatePhoto> Images { get; }=[];
 public ObservableCollection<PrivatePhoto> DetailImages { get; }=[];
 public ObservableCollection<PrivatePhoto> RevisionImages { get; }=[];
 public ObservableCollection<PrivatePhoto> ComparisonFromImages { get; }=[];
 public ObservableCollection<PrivatePhoto> ComparisonToImages { get; }=[];
 public Draft? Detail { get; private set; }
 public RevisionRecord? RevisionDetail { get; private set; }
 public JsonObject? Comparison { get; private set; }
 public WriteIntent? PendingDecision { get; private set; }
 string? pendingId;
 public string? PreviewDecision { get; private set; }
 public string? PreviewReason { get; private set; }
 int previewVersion, previewRevision;
 public bool Conflict { get; private set; }
 public string? Error { get; private set; }
 public string? Notice { get; private set; }
 public string? MerchantCursor { get; private set; }
 public string? BranchCursor { get; private set; }
 public string? DraftCursor { get; private set; }
 public string? RevisionCursor { get; private set; }
 public OptionItem? SelectedMerchant { get; private set; }
 public OptionItem? SelectedBranch { get; private set; }
 public string Query { get; private set; }="";
 public string? FilterState { get; private set; }
 public bool Busy => Guard.IsBusy || listBusy || detailBusy || historyBusy || decisionBusy || merchantBusy || branchBusy;
 public bool IsCovered => Guard.Current != null && !Guard.IsActive;
 public bool SignedIn => Guard.Current != null;
 public bool CanNavigate => Guard.IsActive && PendingDecision == null && pendingWarranty == null && !decisionBusy;
 public bool CanDecide => CanNavigate && Detail?.State == "pending_review" && !Conflict && !detailBusy;
 public bool HasPreview => PreviewDecision != null;
 public bool HasPending => PendingDecision != null;
 public bool CanConfirm => HasPreview && CanDecide;
 public string Status => Error ?? Guard.Error ?? Notice ?? (Busy ? "جارٍ التحميل…" : "");
 public string DetailContext => Detail == null ? "اختر مسودة من قائمة المراجعة" : $"{Detail.MerchantName ?? Drafts.FirstOrDefault(x=>x.Id==Detail.Id && x.BranchId==Detail.BranchId)?.MerchantName ?? Detail.MerchantId} • الفرع {Detail.BranchId} • {StateLabel(Detail.State)} • نسخة {Detail.Revision} • إصدار {Detail.Version}";
 public string PreviewText => HasPreview ? $"{(PreviewDecision=="reject" ? "رفض المسودة — لن يمكن تعديلها بعد الرفض" : "طلب تعديل")}\n{PreviewReason}\nنسخة المحتوى {previewRevision} • إصدار السجل {previewVersion}" : "";
 public IEnumerable<DisplayField> ContentFields => Fields(Detail?.Content, includeWarranty: false);
 public IEnumerable<DisplayField> ReviewFields => Detail?.Reviews.Select(x=>new DisplayField(x["decision"]?.ToString()=="reject"?"رفض":"طلب تعديل",x["reason"]?.ToString()??"")) ?? [];
 public IEnumerable<DisplayField> RevisionFields => Fields(RevisionDetail?.Content);
 public string RevisionCaption => RevisionDetail == null ? "اختر نسخة لقراءة محتواها" : $"نسخة {RevisionDetail.Revision} • {RevisionDetail.CreatedAt.LocalDateTime:g} • {RevisionDetail.Review?["reason"]}";
 public IEnumerable<DisplayField> ComparisonFields => (Comparison?["changes"] as JsonArray)?.OfType<JsonObject>().Select(c=>new DisplayField(Label(c["field"]?.ToString()??""),$"قبل: {ComparisonValue(c,"before")}\nبعد: {ComparisonValue(c,"after")}")) ?? [];
 public string ComparisonCaption => Comparison == null ? "اختر نسختين ثم اعرض المقارنة" : $"من نسخة {Comparison["from"]?["revision"]} إلى نسخة {Comparison["to"]?["revision"]}" + ((Comparison["changes"] as JsonArray)?.Count==0 ? " — لا اختلافات في المحتوى" : "");
 public AdminViewModel(SessionGuard guard) { Guard=guard; dispatcher=Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher; owner=guard.Current; guard.Changed+=GuardChanged; }
 Task Ui(Func<Task> action) {
  if(!dispatcher.CheckAccess())return dispatcher.InvokeAsync(action).Task.Unwrap();
  var previous=SynchronizationContext.Current;
  if(previous==null)SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
  try{return action();}finally{if(previous==null)SynchronizationContext.SetSynchronizationContext(previous);}
 }
 void Notify()
 {
  Raise(nameof(Guard),nameof(Busy),nameof(IsCovered),nameof(SignedIn),nameof(CanNavigate),nameof(CanDecide),nameof(HasPreview),nameof(HasPending),nameof(CanConfirm),nameof(Status),nameof(Detail),nameof(DetailContext),nameof(ContentFields),nameof(ReviewFields),nameof(RevisionFields),nameof(RevisionCaption),nameof(ComparisonFields),nameof(ComparisonCaption),nameof(PreviewText),nameof(PreviewDecision),nameof(PreviewReason),nameof(PendingDecision),nameof(Conflict),nameof(Error),nameof(Notice),nameof(MerchantCursor),nameof(BranchCursor),nameof(DraftCursor),nameof(RevisionCursor),nameof(SelectedMerchant),nameof(SelectedBranch),nameof(Query),nameof(FilterState),nameof(RevisionDetail),nameof(Comparison));
  NotifyWarranty();
 }
 void GuardChanged(object? sender, EventArgs e) { if(!dispatcher.CheckAccess()) { dispatcher.Invoke(()=>GuardChanged(sender,e)); return; } if(disposed)return; if(!ReferenceEquals(owner,Guard.Current)) { owner=Guard.Current; ClearProtected(false); } else if(!Guard.IsActive) ClearProtected(true); Notify(); }
 bool Valid(SessionStamp s,long v) => !disposed && Guard.IsCurrent(s) && view==v;
 static bool Denied(Exception e)=>e is ApiException { Status: 401 or 403 };
 void Failure(Exception e, SessionStamp s) { if(disposed || !Guard.IsCurrent(s))return; if(Guard.HandleDenied(e,s))return; Error=e is ApiException a?a.Message:"تعذر إتمام الطلب. حاول مرة أخرى."; Notify(); }
 void ClearDetail(bool preservePending=false) { view++; historyRequest++; Detail=null; RevisionDetail=null; Comparison=null; Images.Clear(); DetailImages.Clear(); RevisionImages.Clear(); ComparisonFromImages.Clear(); ComparisonToImages.Clear(); Revisions.Clear(); RevisionCursor=null; detailBusy=historyBusy=decisionBusy=false; Conflict=false; PreviewDecision=PreviewReason=null; ClearWarrantyEditor(); if(!preservePending){PendingDecision=null;pendingWarranty=null;pendingId=null;} }
 void ClearProtected(bool preservePending) { ClearDetail(preservePending); merchantRequest++;branchRequest++;listRequest++;filterRequest++; Merchants.Clear();Branches.Clear();Drafts.Clear();SelectedMerchant=SelectedBranch=null; MerchantCursor=BranchCursor=DraftCursor=null; Query=merchantQuery=branchQuery="";FilterState=null;merchantBusy=branchBusy=listBusy=false;Error=Notice=null; }
 public Task LoginAsync(string name,string password)=>Ui(async()=>{ await Guard.LoginAsync(name,password); if(Guard.IsActive){await LoadMerchantsAsync(); if(Guard.IsActive)await LoadDraftsAsync();} Notify(); });
 public Task LogoutAsync()=>Ui(async()=>{await Guard.LogoutAsync();Notify();});
 public void Suspend() { if(!dispatcher.CheckAccess()){dispatcher.Invoke(Suspend);return;} Guard.Suspend(); }
 public Task ResumeAsync()=>Ui(async()=>{ if(await Guard.ResumeAsync()) { if(pendingId!=null)await ReadDetailAsync(pendingId);else {await LoadMerchantsAsync();if(Guard.IsActive)await LoadDraftsAsync();} } Notify(); });
 public Task RefreshAsync()=>Ui(async()=>{if(CanNavigate && await Guard.RevalidateAsync()){await LoadMerchantsAsync();await LoadDraftsAsync();}});
 public Task LoadMerchantsAsync(bool more=false,string q="")=>Ui(async()=>{
  var s=Guard.Capture();if(s==null || more && (MerchantCursor==null || merchantBusy))return;var r=++merchantRequest;
  if(!more){merchantQuery=q;Merchants.Clear();MerchantCursor=null;}merchantBusy=true;Error=null;Notify();
  try{var p=await Guard.Api.GetMerchantsAsync(s.Session.Token,merchantQuery,more?MerchantCursor:null);if(!Guard.IsCurrent(s)||r!=merchantRequest)return;Merge(Merchants,p.Items,x=>x.Id);if(SelectedMerchant!=null&&!Merchants.Any(x=>x.Id==SelectedMerchant.Id))Merchants.Insert(0,SelectedMerchant);MerchantCursor=p.HasMore?p.NextCursor:null;}
  catch(Exception e){if(r==merchantRequest||Denied(e))Failure(e,s);}finally{if(Guard.IsCurrent(s)&&r==merchantRequest){merchantBusy=false;Notify();}}
 });
 public Task LoadBranchesAsync(bool more=false,string q="")=>Ui(async()=>{
  var s=Guard.Capture();var m=SelectedMerchant?.Id;if(s==null || m==null || more && (BranchCursor==null||branchBusy))return;var r=++branchRequest;
  if(!more){branchQuery=q;Branches.Clear();BranchCursor=null;}branchBusy=true;Error=null;Notify();
  try{var p=await Guard.Api.GetAdminBranchesAsync(s.Session.Token,m,branchQuery,more?BranchCursor:null);if(!Guard.IsCurrent(s)||r!=branchRequest||SelectedMerchant?.Id!=m)return;Merge(Branches,p.Items,x=>x.Id);if(SelectedBranch!=null&&!Branches.Any(x=>x.Id==SelectedBranch.Id))Branches.Insert(0,SelectedBranch);BranchCursor=p.HasMore?p.NextCursor:null;}
  catch(Exception e){if(r==branchRequest||Denied(e))Failure(e,s);}finally{if(Guard.IsCurrent(s)&&r==branchRequest){branchBusy=false;Notify();}}
 });
 public Task SelectMerchantAsync(OptionItem? merchant)=>Ui(async()=>{if(!CanNavigate)return;SelectedMerchant=merchant;SelectedBranch=null;branchRequest++;Branches.Clear();BranchCursor=null;branchBusy=false;listRequest++;Drafts.Clear();DraftCursor=null;ClearDetail();var f=++filterRequest;Notify();if(merchant!=null)await LoadBranchesAsync();if(f==filterRequest && Guard.IsActive)await LoadDraftsAsync();});
 public Task SelectBranchAsync(OptionItem? branch)=>Ui(async()=>{if(!CanNavigate || branch!=null&&!Branches.Any(x=>x.Id==branch.Id))return;SelectedBranch=branch;filterRequest++;await LoadDraftsAsync();});
 public Task SearchDraftsAsync(string q)=>Ui(async()=>{if(!CanNavigate)return;Query=q;filterRequest++;await LoadDraftsAsync();});
 public Task SetStateFilterAsync(string? state)=>Ui(async()=>{if(!CanNavigate)return;FilterState=state;filterRequest++;await LoadDraftsAsync();});
 public Task LoadDraftsAsync(bool more=false)=>Ui(async()=>{
  var s=Guard.Capture();if(s==null || !CanNavigate || more&&(DraftCursor==null||listBusy))return;ClearDetail();var r=++listRequest;
  if(!more){Drafts.Clear();DraftCursor=null;}listBusy=true;Error=null;Notify();
  try{var p=await Guard.Api.ListDraftsAsync(s.Session.Token,"admin",new DraftFilter(Query,SelectedMerchant?.Id,SelectedBranch?.Id,FilterState),more?DraftCursor:null);if(!Guard.IsCurrent(s)||r!=listRequest)return;Merge(Drafts,p.Items,x=>x.Id);DraftCursor=p.HasMore?p.NextCursor:null;}
  catch(Exception e){if(r==listRequest||Denied(e))Failure(e,s);}finally{if(Guard.IsCurrent(s)&&r==listRequest){listBusy=false;Notify();}}
 });
 public Task OpenDraftAsync(Draft draft)=>Ui(async()=>{if(!CanNavigate)return;listRequest++;listBusy=false;ClearDetail();await ReadDetailAsync(draft.Id);});
 public Task ReloadDetailAsync()=>Ui(async()=>{if(!CanNavigate||Detail==null)return;var id=Detail.Id;ClearDetail();await ReadDetailAsync(id);});
 public void CloseDetail(){if(!dispatcher.CheckAccess()){dispatcher.Invoke(CloseDetail);return;}if(!CanNavigate)return;ClearDetail();Notify();}
 async Task ReadDetailAsync(string id)
 {
  var s=Guard.Capture();if(s==null)return;var v=view;detailBusy=true;Error=null;Notify();
  try
  {
   var d=await Guard.Api.GetDraftAsync(s.Session.Token,"admin",id);
   if(!Valid(s,v))return;
   if(d.Id!=id)throw new InvalidOperationException("Scope mismatch");
   SetReviewDetail(d,pendingWarranty?.Option.Index);
   ReconcilePendingWarranty(d);
   Notify();await LoadImagesAsync(d.MediaIds,DetailImages,s,v);
   if(Valid(s,v))await LoadRevisionsAsync();
  }
  catch(Exception e)
  {
   if(Valid(s,v) && pendingWarranty != null && e is ApiException { Status: 404 }) { pendingWarranty=null;pendingId=null; }
   if(Valid(s,v)||Denied(e))Failure(e,s);
  }
  finally{if(Valid(s,v)){detailBusy=false;Notify();}}
 }
 async Task LoadImagesAsync(IEnumerable<string> ids,ObservableCollection<PrivatePhoto> target,SessionStamp s,long v,long? history=null){target.Clear();foreach(var id in ids){if(!Valid(s,v)||history!=null&&history!=historyRequest)return;var photo=Images.FirstOrDefault(x=>x.Id==id);if(photo==null){var bytes=await Guard.Api.GetImageAsync(s.Session.Token,"admin",id);if(!Valid(s,v)||history!=null&&history!=historyRequest)return;photo=new(id,ImageUtil.FromBytes(bytes));Images.Add(photo);}target.Add(photo);}}
 public Task LoadRevisionsAsync(bool more=false)=>Ui(async()=>{var s=Guard.Capture();if(s==null||Detail==null||more&&(RevisionCursor==null||historyBusy))return;var v=view;var r=++historyRequest;var id=Detail.Id;if(!more){Revisions.Clear();RevisionCursor=null;}historyBusy=true;Notify();try{var p=await Guard.Api.GetRevisionsAsync(s.Session.Token,"admin",id,more?RevisionCursor:null);if(!Valid(s,v)||r!=historyRequest)return;Merge(Revisions,p.Items,x=>x.Revision);RevisionCursor=p.HasMore?p.NextCursor:null;}catch(Exception e){if((Valid(s,v)&&r==historyRequest)||Denied(e))Failure(e,s);}finally{if(Valid(s,v)&&r==historyRequest){historyBusy=false;Notify();}}});
 public Task OpenRevisionAsync(int number)=>Ui(async()=>{var s=Guard.Capture();if(s==null||Detail==null)return;var v=view;var r=++historyRequest;RevisionDetail=null;Comparison=null;RevisionImages.Clear();ComparisonFromImages.Clear();ComparisonToImages.Clear();historyBusy=true;Notify();try{var result=await Guard.Api.GetRevisionAsync(s.Session.Token,"admin",Detail.Id,number);if(!Valid(s,v)||r!=historyRequest)return;RevisionDetail=result;await LoadImagesAsync(MediaIds(result.Content),RevisionImages,s,v,r);}catch(Exception e){if((Valid(s,v)&&r==historyRequest)||Denied(e))Failure(e,s);}finally{if(Valid(s,v)&&r==historyRequest){historyBusy=false;Notify();}}});
 public Task CompareAsync(int from,int to)=>Ui(async()=>{var s=Guard.Capture();if(s==null||Detail==null)return;var v=view;var r=++historyRequest;Comparison=null;RevisionDetail=null;RevisionImages.Clear();ComparisonFromImages.Clear();ComparisonToImages.Clear();historyBusy=true;Notify();try{var result=await Guard.Api.CompareAsync(s.Session.Token,"admin",Detail.Id,from,to);if(!Valid(s,v)||r!=historyRequest)return;Comparison=result;await LoadImagesAsync(MediaIds(result["from"]?["content"] as JsonObject),ComparisonFromImages,s,v,r);await LoadImagesAsync(MediaIds(result["to"]?["content"] as JsonObject),ComparisonToImages,s,v,r);}catch(Exception e){if((Valid(s,v)&&r==historyRequest)||Denied(e))Failure(e,s);}finally{if(Valid(s,v)&&r==historyRequest){historyBusy=false;Notify();}}});
 public bool PrepareDecision(string decision,string reason){if(!dispatcher.CheckAccess())return dispatcher.Invoke(()=>PrepareDecision(decision,reason));if(!CanDecide)return false;if(decision is not("request_changes" or "reject") || string.IsNullOrWhiteSpace(reason) || reason.EnumerateRunes().Count()>2000){Error="أدخل سببًا من 1 إلى 2000 حرف واختر طلب تعديل أو رفض.";Notify();return false;}WarrantyPreview=null;PreviewDecision=decision;PreviewReason=reason.Trim();previewVersion=Detail!.Version;previewRevision=Detail.Revision;Error=null;Notify();return true;}
 public void CancelPreview(){if(!dispatcher.CheckAccess()){dispatcher.Invoke(CancelPreview);return;}if(PendingDecision!=null||decisionBusy)return;PreviewDecision=PreviewReason=null;Notify();}
 public Task ConfirmDecisionAsync()=>Ui(async()=>{if(!CanConfirm || Detail==null || Detail.Version!=previewVersion || Detail.Revision!=previewRevision)return;PendingDecision=CatalogIntents.DecideDraft(Detail.Id,PreviewDecision!,PreviewReason!,previewVersion,previewRevision);pendingId=Detail.Id;PreviewDecision=PreviewReason=null;await RetryDecisionAsync();});
 public Task RetryDecisionAsync()=>Ui(()=>SendReviewAsync(PendingDecision));
 async Task SendReviewAsync(WriteIntent? intent, WarrantyApprovalPreview? warranty=null)
 {
  var s=Guard.Capture();
  if(s==null || intent==null || pendingId==null || decisionBusy || detailBusy)return;
  var v=view;var committed=false;decisionBusy=true;Error=Notice=null;Notify();
  try
  {
   var result=await Guard.Api.SendDraftAsync(s.Session.Token,intent);
   if(!Valid(s,v))return;
   if(warranty!=null && (result.State!="pending_review" || !warranty.HasRecordedApproval(result)))
    throw new ApiException(null,"INVALID_RESPONSE","تعذر التحقق من اعتماد الخيار في استجابة الخادم.");
   committed=true;PendingDecision=null;pendingWarranty=null;pendingId=null;SetReviewDetail(result,warranty?.Option.Index);
   historyRequest++;historyBusy=false;Revisions.Clear();RevisionCursor=null;
   Notice=warranty==null ? "حُفظ قرار المراجعة." : "حُفظ اعتماد خيار الضمان لهذه النسخة.";
   for(var i=Drafts.Count-1;i>=0;i--)if(Drafts[i].Id==result.Id){if((FilterState??"pending_review")=="all" || (FilterState??"pending_review")==result.State)Drafts[i]=result;else Drafts.RemoveAt(i);}
   Images.Clear();DetailImages.Clear();RevisionImages.Clear();ComparisonFromImages.Clear();ComparisonToImages.Clear();RevisionDetail=null;Comparison=null;
   await LoadImagesAsync(result.MediaIds,DetailImages,s,v);if(Valid(s,v))await LoadRevisionsAsync();
  }
  catch(Exception e)
  {
   if(!Valid(s,v))return;
   if(committed){Failure(e,s);return;}
   if(e is ApiException a && a.Status is >=400 and <500)
   {
    PendingDecision=null;pendingWarranty=null;pendingId=null;
    if(a.Status==409){Conflict=true;Notice="تغيرت المسودة. أعد تحميلها وراجعها قبل قرار جديد.";}
    if(warranty!=null && a.Status==409){Error=Notice;Notify();return;}
   }
   else Notice="لم نتأكد من نتيجة القرار. أعد المحاولة باستخدام الطلب نفسه.";
   Failure(e,s);
  }
  finally{if(Valid(s,v)){decisionBusy=false;Notify();}}
 }
 static void Merge<T,TKey>(ObservableCollection<T> target,IEnumerable<T> items,Func<T,TKey> key){foreach(var item in items){var old=target.FirstOrDefault(x=>EqualityComparer<TKey>.Default.Equals(key(x),key(item)));if(old!=null)target.Remove(old);target.Add(item);}}
 static IEnumerable<string> MediaIds(JsonObject? content)=>(content?["mediaAssetIds"] as JsonArray)?.Select(x=>x?.ToString()??"").Where(x=>x.Length>0)??[];
 static IEnumerable<DisplayField> Fields(JsonObject? content,bool includeWarranty=true)=>content?.Where(x=>x.Key!="mediaAssetIds" && (includeWarranty || x.Key!="warrantyOptions")).Select(x=>new DisplayField(Label(x.Key),x.Key=="warrantyOptions"?WarrantyHistoryText(x.Value):x.Value?.ToString()??"غير موجود"))??[];
 static string ComparisonValue(JsonObject c,string side)=>c[side+"Present"] is JsonValue flag && flag.TryGetValue<bool>(out var present) && !present?"الحقل غير موجود":c["field"]?.ToString()=="warrantyOptions"?WarrantyHistoryText(c[side]):c[side]?.ToString()??"قيمة فارغة";
 static string Label(string field)=>field switch{"brand"=>"الماركة","model"=>"الموديل","storageGb"=>"التخزين GB","ramGb"=>"الذاكرة RAM GB","color"=>"اللون","description"=>"الوصف","supplyAmount"=>"سعر التوريد الداخلي","currency"=>"العملة","initialQuantity"=>"الكمية المقترحة","proposedWarranty"=>"ضمان التاجر المقترح — داخلي وغير معتمد","warrantyOptions"=>"خيارات الضمان","suggestedTitle"=>"العنوان المقترح","mediaAssetIds"=>"الصور المرتبطة","condition"=>"الحالة","category"=>"النوع",_=>field};
 public static string StateLabel(string state)=>state switch{"pending_review"=>"بانتظار المراجعة","draft"=>"مسودة","changes_requested"=>"مطلوب تعديل","rejected"=>"مرفوضة","withdrawn"=>"مسحوبة",_=>state};
 public void Dispose(){if(!dispatcher.CheckAccess()){dispatcher.Invoke(Dispose);return;}if(disposed)return;disposed=true;Guard.Changed-=GuardChanged;ClearProtected(false);Guard.Dispose();}
}

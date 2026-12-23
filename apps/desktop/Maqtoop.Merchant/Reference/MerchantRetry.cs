using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Maqtoop.Desktop.Core;

namespace Maqtoop.Desktop;

public sealed partial class InterfaceWindow
{
    // Store only a confirmed write awaiting its HTTP result. Never persist a session token.
    string PendingPath(SessionStamp stamp,string branch)
    {
        var scope=liveApi!.BaseUri.AbsoluteUri+"|"+stamp.Session.AccountId+"|"+branch;
        var id=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scope)));
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Maqtoop","Pending",id+".bin");
    }

    static WriteIntent? ReadPending(string file,string branch)
    {
        if(!File.Exists(file))return null;
        var bytes=ProtectedData.Unprotect(File.ReadAllBytes(file),Encoding.UTF8.GetBytes(Path.GetFileName(file)),DataProtectionScope.CurrentUser);
        using var doc=JsonDocument.Parse(bytes);
        var root=doc.RootElement;
        return WriteIntent.ResumeMerchant(root.GetProperty("Resource").GetString()!,branch,
            root.GetProperty("Body").GetString()!,root.GetProperty("Key").GetString()!);
    }

    bool posting;
    async Task<JsonObject> SendRecorded(SessionStamp stamp,WriteIntent intent)
    {
        if(posting || liveSelectedBranch==null || liveGuard?.IsCurrent(stamp)!=true || liveApi==null)
            throw new ApiException(409,"BUSY","توجد عملية جارية");
        var file=PendingPath(stamp,liveSelectedBranch.Id);
        posting=true;
        try
        {
            var prior=ReadPending(file,liveSelectedBranch.Id);
            if(prior!=null && (prior.Key!=intent.Key || prior.Body!=intent.Body || !prior.Segments.SequenceEqual(intent.Segments)))
                throw new ApiException(409,"RETRY_PENDING","تحقق من العملية المعلقة أولًا");
            if(prior==null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                var bytes=JsonSerializer.SerializeToUtf8Bytes(new {Resource=intent.Segments[2],intent.Body,intent.Key});
                var encrypted=ProtectedData.Protect(bytes,Encoding.UTF8.GetBytes(Path.GetFileName(file)),DataProtectionScope.CurrentUser);
                var temp=file+"."+Guid.NewGuid().ToString("N");
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {stream.Write(encrypted);stream.Flush(true);}
                File.Move(temp,file);
            }
            try
            {
                var result=await liveApi.SendJsonAsync(stamp.Session.Token,intent);
                File.Delete(file);
                return result;
            }
            catch(ApiException ex) when(ex.Status is 400 or 404 or 409 or 422)
            {
                File.Delete(file);
                throw;
            }
        }
        finally {posting=false;}
    }

    FrameworkElement RetryPanel()
    {
        var stamp=liveGuard?.Capture();
        var branch=liveSelectedBranch?.Id;
        if(stamp==null || branch==null || liveApi==null)return TradeText("تعذّر التحقق من الجلسة");
        try
        {
            var saved=ReadPending(PendingPath(stamp,branch),branch);
            if(saved==null)return TradeCard("حالة الإرسال",TradeText("لا توجد عملية معلقة لهذا الحساب والفرع على هذا الجهاز."));
            var body=JsonNode.Parse(saved.Body)!.AsObject();
            var status=TradeText("لم نتأكد من الحفظ. أعد المحاولة هنا دون إنشاء عملية جديدة. قد تُنفّذ العملية الآن إذا لم تصل سابقًا.",11,true,Wine);
            string action=body["action"]?.ToString()??saved.Segments[2];
            var summary=string.Join(" · ",new[]{"product","invoiceRef","title","quantity","amount","reason","batch","name","invoice"}
                .Where(k=>body[k]!=null).Select(k=>body[k]!.ToString()));
            var retry=SettingsAction("التحقق وإعادة الإرسال",null,true);
            retry.Click+=async (_,_)=>{
                if(liveGuard?.IsCurrent(stamp)!=true || liveSelectedBranch?.Id!=branch || !retry.IsEnabled)return;
                if(!ShowReferencePrompt(this,"إعادة إرسال العملية",action+" · "+summary+"\nقد يُنفذ الطلب الآن. هل تريد إرساله؟","إرسال"))return;
                retry.IsEnabled=false;
                try
                {
                    await SendRecorded(stamp,saved);
                    if(liveGuard.IsCurrent(stamp) && liveSelectedBranch?.Id==branch)
                    {
                        if(action=="purchase"){trade.PurchaseName=trade.PurchaseRef=trade.Product=trade.Quantity=trade.Cost="";trade.Serials.Clear();}
                        await RefreshMerchantLiveAsync();
                    }
                }
                catch(Exception ex)
                {
                    if(!liveGuard.HandleDenied(ex,stamp))status.Text=ex is ApiException {Status:400 or 404 or 409 or 422}?
                        "رُفضت العملية. حدّث البيانات وراجع السجل قبل إنشاء عملية جديدة.":"تعذر التأكد من النتيجة. راجع الاتصال وأعد المحاولة.";
                }
                finally {retry.IsEnabled=true;}
            };
            return TradeCard("عملية بانتظار التأكيد",TradeText(action+" · "+summary),TradeText(saved.Key),status,retry);
        }
        catch(Exception ex) when(ex is IOException or CryptographicException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException)
        {return TradeCard("تعذرت قراءة العملية المعلقة",TradeText("راجع حساب Windows وصلاحيات الملفات. لا تُعد إنشاء العملية قبل مطابقة السجل."));}
    }
}

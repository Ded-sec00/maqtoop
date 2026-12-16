using System.Windows;
using Maqtoop.Desktop;
namespace Maqtoop.Merchant;
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (InterfaceWindow.TryRunCommandLine(e.Args, "merchant", this)) return;
        try
        {
            if (!SingleDesktopInstance.TryStart(this, "merchant")) { Shutdown(); return; }
            if (e.Args is ["--trade-review"])
            {
                var review = new InterfaceWindow("merchant");
                review.OpenTradeReview();
                review.Show();
                return;
            }
            if (e.Args is [LocalDemoRuntime.StartupFlag]) { LocalDemoSetupWindow.Open("merchant", this); return; }
            if (e.Args.Contains("--legacy")) { new MainWindow().Show(); return; }
            InterfaceWindow.OpenSignIn("merchant").Show();
        }
        catch (Exception)
        {
            MessageBox.Show(e.Args is [LocalDemoRuntime.StartupFlag] ? "تعذر فتح النسخة التجريبية من مقطوب."
                : "تعذر فتح التطبيق. تحقق من عنوان الخادم MAQTOOP_API_URL.", "مقطوب");
            Shutdown(1);
        }
    }
}

public sealed class MerchantInterfaceProbe : IDisposable
{
    readonly InterfaceWindow window;
    public MerchantInterfaceProbe(Uri? apiUri = null, bool localDemo = false) => window = localDemo
        ? InterfaceWindow.OpenLocalDemoSignIn("merchant") : apiUri == null
        ? InterfaceWindow.OpenSignIn("merchant") : new InterfaceWindow("merchant", apiUri);
    public Window Window => window;
    public string ScreenId => window.LiveScreenId;
    public int TableRows => window.LiveTableRows;
    public double ScrollOffset => window.LiveScrollOffset;
    public void SetScrollOffset(double offset) => window.SetLiveScrollOffset(offset);
    public string? Token => window.LiveToken;
    public Maqtoop.Desktop.Core.Draft? EditingDraft => window.LiveEditingMerchantDraftForTest;
    public int BranchCount => window.LiveMerchantBranchCount;
    public int ImageCount => window.LiveMerchantImageCount;
    public void Navigate(string id) => window.LiveNavigate(id);
    public Task RefreshAsync() => window.LiveRefreshForTestAsync();
    public Task OpenDraftAsync(string draftId) => window.LiveOpenDraftForTestAsync(draftId);
    public Task<bool> LoginAsync(string login, string password) => window.LiveLoginForTestAsync(login, password);
    public void Dispose() => window.Close();
}

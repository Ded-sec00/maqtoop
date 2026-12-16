using System.Windows;
using Maqtoop.Desktop;
namespace Maqtoop.Admin;
public partial class App : Application
{
 protected override void OnStartup(StartupEventArgs e)
 {
  base.OnStartup(e);
  if (InterfaceWindow.TryRunCommandLine(e.Args, "admin", this)) return;
  try
  {
   if (!SingleDesktopInstance.TryStart(this, "admin")) { Shutdown(); return; }
   if (e.Args is [LocalDemoRuntime.StartupFlag]) { LocalDemoSetupWindow.Open("admin", this); return; }
   if (e.Args.Contains("--legacy")) { new MainWindow().Show(); return; }
   InterfaceWindow.OpenSignIn("admin").Show();
  }
  catch (Exception)
  {
   MessageBox.Show(e.Args is [LocalDemoRuntime.StartupFlag] ? "تعذر فتح النسخة التجريبية من مقطوب."
    : "تعذر فتح التطبيق. تحقق من عنوان الخادم MAQTOOP_API_URL.", "مقطوب");
   Shutdown(1);
  }
 }
}

public sealed class AdminInterfaceProbe : IDisposable
{
    readonly InterfaceWindow window;
    public AdminInterfaceProbe(Uri? apiUri = null, bool localDemo = false) => window = localDemo
        ? InterfaceWindow.OpenLocalDemoSignIn("admin") : apiUri == null
        ? InterfaceWindow.OpenSignIn("admin") : new InterfaceWindow("admin", apiUri);
    public Window Window => window;
    public string ScreenId => window.LiveScreenId;
    public int TableRows => window.LiveTableRows;
    public double ScrollOffset => window.LiveScrollOffset;
    public void SetScrollOffset(double offset) => window.SetLiveScrollOffset(offset);
    public string? Token => window.LiveToken;
    public Maqtoop.Desktop.Core.Draft? SelectedDraft => window.LiveSelectedAdminDraftForTest;
    public int ImageCount => window.LiveAdminImageCount;
    public void Navigate(string id) => window.LiveNavigate(id);
    public Task RefreshAsync() => window.LiveRefreshForTestAsync();
    public Task OpenDraftAsync(string draftId) => window.LiveOpenDraftForTestAsync(draftId);
    public Task<bool> LoginAsync(string login, string password) => window.LiveLoginForTestAsync(login, password);
    public void Dispose() => window.Close();
}

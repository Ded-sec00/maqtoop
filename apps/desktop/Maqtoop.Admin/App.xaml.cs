using System.Windows;
namespace Maqtoop.Admin;
public partial class App : Application
{
 protected override void OnStartup(StartupEventArgs e) { base.OnStartup(e); try { new MainWindow().Show(); } catch (Exception) { MessageBox.Show("تعذر فتح التطبيق. تحقق من عنوان الخادم MAQTOOP_API_URL.", "مقطوب"); Shutdown(1); } }
}

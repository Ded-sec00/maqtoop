using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Maqtoop.Desktop;

internal partial class SignInView : UserControl
{
    public SignInView(string role, ImageSource logo, Func<string, string, Task<string?>> authenticate, Func<Task> configure)
    {
        InitializeComponent();
        var admin = role == "admin";
        Workspace.Text = admin ? "مقطوب  /  الإدارة" : "مقطوب  /  التاجر";
        RoleTitle.Text = admin ? "مساحة الإدارة" : "مساحة التاجر";
        Introduction.Text = admin ? "ادخل بحساب الموظف للوصول إلى لوحة الإدارة." : "ادخل بحساب التاجر لإدارة منتجاتك وطلبات فروعك.";
        AccountLabel.Text = admin ? "حساب الموظف" : "اسم الحساب";
        AutomationProperties.SetName(Account, AccountLabel.Text);
        Mark.Source = HeroMark.Source = logo;
        SizeChanged += (_, _) =>
        {
            var wide = ActualWidth >= 760;
            BrandPanel.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
            BrandColumn.Width = wide ? new GridLength(2, GridUnitType.Star) : new GridLength(0);
        };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) { Password.Clear(); Account.Clear(); SetMessage(""); }
            else Dispatcher.BeginInvoke(new Action(() => { if (IsVisible) Account.Focus(); }));
        };
        Connection.Click += async (_, _) => await configure();
        Submit.Click += async (_, _) =>
        {
            if (!Submit.IsEnabled) return;
            if (string.IsNullOrWhiteSpace(Account.Text)) { SetMessage("أدخل اسم الحساب."); Account.Focus(); return; }
            if (Password.Password.Length == 0) { SetMessage("أدخل كلمة المرور."); Password.Focus(); return; }
            var secret = Password.Password;
            Password.Clear();
            Submit.IsEnabled = Connection.IsEnabled = Account.IsEnabled = Password.IsEnabled = false;
            Submit.Content = "جارٍ تسجيل الدخول…";
            SetMessage("");
            try { SetMessage(await authenticate(Account.Text.Trim(), secret) ?? ""); }
            finally
            {
                Submit.IsEnabled = Connection.IsEnabled = Account.IsEnabled = Password.IsEnabled = true;
                Submit.Content = "تسجيل الدخول";
                if (IsVisible) Password.Focus();
            }
        };
    }

    void SetMessage(string text)
    {
        Message.Text = text;
        Message.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void ClearPassword() => Password.Clear();
}

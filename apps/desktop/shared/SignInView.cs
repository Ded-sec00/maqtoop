using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Maqtoop.Desktop;

internal partial class SignInView : UserControl
{
    bool passwordVisible;
    string rememberedAccount = "";

    public SignInView(string role, ImageSource eye, ImageSource accountIcon,
        Func<string, string, Task<string?>> authenticate, Func<Task>? configure)
    {
        InitializeComponent();
        var admin = role == "admin";
        Workspace.Text = admin ? "مقطوب  /  الإدارة" : "مقطوب  /  التاجر";
        RoleTitle.Text = admin ? "مساحة الإدارة" : "مساحة التاجر";
        Introduction.Text = admin ? "ادخل بحساب الموظف للوصول إلى لوحة الإدارة." : "ادخل بحساب التاجر لإدارة منتجاتك وطلبات فروعك.";
        AccountLabel.Text = admin ? "حساب الموظف" : "اسم الحساب";
        AutomationProperties.SetName(Account, AccountLabel.Text);
        RevealEye.Source = eye;
        ConfigureLoginAppearance(accountIcon, admin);
        if (!admin)
        {
            // Remember only the account identifier for this window's lifetime.
            RememberAccount.Unchecked += (_, _) => rememberedAccount = "";
            ForgotPassword.Click += (_, _) => SetMessage("تواصل مع إدارة مقطوب للمساعدة في استعادة الوصول إلى حسابك.");
        }
        SizeChanged += (_, _) => ArrangeLogin(admin);
        ArrangeLogin(admin);
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) { ClearPassword(); Account.Text = rememberedAccount; SetMessage(""); }
            else if (admin) Dispatcher.BeginInvoke(new Action(() => { if (IsVisible) Account.Focus(); }));
        };
        SetPasswordVisibility(false);
        Reveal.Click += (_, _) =>
        {
            SetPasswordVisibility(!passwordVisible);
            Password.Focus();
        };
        Password.PasswordChanged += (_, _) =>
        {
            if (passwordVisible) RevealedPassword.Text = Password.Password;
        };
        if (configure == null) Connection.Visibility = ConnectionDivider.Visibility = Visibility.Collapsed;
        else Connection.Click += async (_, _) =>
        {
            ClearPassword();
            await configure();
        };
        Submit.Click += async (_, _) =>
        {
            if (!Submit.IsEnabled) return;
            if (string.IsNullOrWhiteSpace(Account.Text)) { SetMessage("أدخل اسم الحساب."); Account.Focus(); return; }
            if (Password.Password.Length == 0) { SetMessage("أدخل كلمة المرور."); Password.Focus(); return; }
            var account = Account.Text.Trim();
            var secret = Password.Password;
            ClearPassword();
            Submit.IsEnabled = Connection.IsEnabled = Account.IsEnabled = Password.IsEnabled = Reveal.IsEnabled = false;
            Submit.Content = "جارٍ تسجيل الدخول…";
            SetMessage("");
            try
            {
                var error = await authenticate(account, secret);
                if (error == null && RememberAccount.IsChecked == true)
                    Account.Text = rememberedAccount = account;
                SetMessage(error ?? "");
            }
            finally
            {
                Submit.IsEnabled = Connection.IsEnabled = Account.IsEnabled = Password.IsEnabled = Reveal.IsEnabled = true;
                Submit.Content = "تسجيل الدخول";
                if (IsVisible) Password.Focus();
            }
        };
    }

    void SetPasswordVisibility(bool visible)
    {
        passwordVisible = visible;
        RevealedPassword.Text = visible ? Password.Password : "";
        RevealedPassword.Visibility = RevealSlash.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        // Keep a single editable credential control so keyboard input and submit are consistent.
        Password.Foreground = visible ? Brushes.Transparent : Foreground;
        var label = visible ? "إخفاء كلمة المرور" : "إظهار كلمة المرور";
        Reveal.ToolTip = label;
        AutomationProperties.SetName(Reveal, label);
    }

    internal void SetMessage(string text)
    {
        Message.Text = text;
        Message.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void ClearPassword()
    {
        SetPasswordVisibility(false);
        Password.Clear();
    }
}

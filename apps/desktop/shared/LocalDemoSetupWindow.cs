using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace Maqtoop.Desktop;

internal partial class LocalDemoSetupWindow : Window
{
    bool creating;

    internal static void Open(string role, Application app)
    {
        var runtime = LocalDemoRuntime.ForRole(role);
        var signIn = InterfaceWindow.OpenLocalDemoSignIn(role);
        var setup = new LocalDemoSetupWindow(signIn.FontFamily,
            async cancellationToken => {
                var needsAdmin = await runtime.EnsureRunningAsync(cancellationToken);
                if (needsAdmin && role != "admin") throw new InvalidOperationException("ADMIN_SETUP_REQUIRED");
                return needsAdmin;
            },
            runtime.CreateAdminAsync);
        var shutdownMode = app.ShutdownMode;
        bool ready;
        try
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ready = setup.ShowDialog() == true;
        }
        finally { app.ShutdownMode = shutdownMode; }
        if (!ready)
        {
            app.Shutdown();
            return;
        }
        app.MainWindow = signIn;
        signIn.Show();
    }

    public LocalDemoSetupWindow(FontFamily font, Func<CancellationToken, Task<bool>> prepare,
        Func<string, string, Task<string?>> createAdmin)
    {
        InitializeComponent();
        FontFamily = font;
        Width = Math.Min(Width, Math.Max(320, SystemParameters.WorkArea.Width - 24));
        MaxHeight = Math.Max(320, SystemParameters.WorkArea.Height - 24);
        SizeChanged += (_, _) => RecenterInWorkArea();
        Loaded += async (_, _) => await PrepareAsync(prepare);
        Closing += (_, e) => { if (creating) e.Cancel = true; };
        Closed += (_, _) => ClearPasswords();
        Submit.Click += async (_, _) => await SubmitAsync(createAdmin);
    }

    async Task PrepareAsync(Func<CancellationToken, Task<bool>> prepare)
    {
        using var cancellation = new CancellationTokenSource();
        void CancelOnClose(object? sender, EventArgs args) => cancellation.Cancel();
        Closed += CancelOnClose;
        try
        {
            var needsAdmin = await prepare(cancellation.Token);
            if (cancellation.IsCancellationRequested) return;
            if (!needsAdmin)
            {
                DialogResult = true;
                return;
            }
            Heading.Text = "إنشاء حساب المدير الأول";
            Description.Text = "أنشئ الحساب الذي ستستخدمه للدخول إلى إدارة النسخة التجريبية.";
            Form.Visibility = Visibility.Visible;
            Account.Focus();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (InvalidOperationException ex) when (ex.Message == "ADMIN_SETUP_REQUIRED")
        {
            ShowStartupError("افتح إدارة مقطوب أولًا لإنشاء حساب المدير وحساب التاجر ثم أعد المحاولة.");
        }
        catch (InvalidOperationException ex) when (ex.Message == "DISK_SPACE_LOW")
        {
            ShowStartupError("مساحة التخزين المتاحة أقل من 512 ميجابايت. وفّر مساحة ثم أعد المحاولة.");
        }
        catch (InvalidOperationException ex) when (ex.Message == "MIGRATION_FAILED")
        {
            ShowStartupError("فشل ترحيل قاعدة البيانات المحلية. تحقّق من نسخة التشغيل دون حذف بياناتك.");
        }
        catch (FileNotFoundException)
        {
            ShowStartupError("تعذر العثور على ملفات التشغيل المحلي. ثبّت نسخة الإدارة التجريبية ثم أعد فتح التطبيق.");
        }
        catch (Exception)
        {
            ShowStartupError("تعذر تشغيل قاعدة البيانات المحلية. أغلق التطبيق وأعد تشغيله.");
        }
        finally
        {
            StartupProgress.Visibility = Visibility.Collapsed;
            Closed -= CancelOnClose;
        }
    }

    void RecenterInWorkArea()
    {
        var workArea = SystemParameters.WorkArea;
        if (ActualWidth > 0 && Left + ActualWidth > workArea.Right)
            Left = Math.Max(workArea.Left, workArea.Right - ActualWidth);
        if (ActualHeight > 0 && Top + ActualHeight > workArea.Bottom)
            Top = Math.Max(workArea.Top, workArea.Bottom - ActualHeight);
        if (ActualHeight > 0)
            Top = Math.Max(workArea.Top, workArea.Top + (workArea.Height - ActualHeight) / 2);
    }

    void ShowStartupError(string message)
    {
        Heading.Text = "تعذر تشغيل النسخة التجريبية";
        Description.Text = message;
    }

    async Task SubmitAsync(Func<string, string, Task<string?>> createAdmin)
    {
        if (creating || Form.Visibility != Visibility.Visible) return;
        var login = Account.Text.Trim().ToLowerInvariant();
        if (!Regex.IsMatch(login, @"\A[a-z0-9][a-z0-9._+@-]{2,79}\z"))
        {
            SetMessage("أدخل اسمًا صالحًا بحروف إنجليزية أو أرقام. يمكن استخدام النقطة والشرطة والشرطة السفلية وعلامتي + و@.");
            Account.Focus();
            return;
        }
        var secret = Password.Password;
        var count = 0;
        foreach (var _ in secret.EnumerateRunes()) count++;
        if (count is < 12 or > 128 || Encoding.UTF8.GetByteCount(secret) > 1024)
        {
            SetMessage("أدخل كلمة مرور من 12 إلى 128 محرفًا.");
            Password.Focus();
            return;
        }
        if (secret != Confirmation.Password)
        {
            SetMessage("كلمتا المرور غير متطابقتين.");
            Confirmation.Focus();
            return;
        }

        ClearPasswords();
        SetMessage(null);
        creating = true;
        Form.IsEnabled = CloseButton.IsEnabled = false;
        Submit.Content = "جارٍ إنشاء الحساب…";
        string? error;
        try { error = await createAdmin(login, secret); }
        catch (Exception) { error = "تعذر إنشاء الحساب. أدخل كلمة المرور وأعد المحاولة."; }
        finally
        {
            creating = false;
            Form.IsEnabled = CloseButton.IsEnabled = true;
            Submit.Content = "إنشاء حساب المدير";
        }
        if (error == null) DialogResult = true;
        else
        {
            SetMessage(error);
            Password.Focus();
        }
    }

    void ClearPasswords()
    {
        Password.Clear();
        Confirmation.Clear();
    }

    void SetMessage(string? message)
    {
        Message.Text = message;
        Message.Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
    }
}

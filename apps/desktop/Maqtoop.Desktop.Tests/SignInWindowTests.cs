using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.IO;
using Maqtoop.Admin;
using Maqtoop.Merchant;

namespace Maqtoop.Desktop.Tests;

internal static class SignInWindowTests
{
    static IEnumerable<T> Visible<T>(DependencyObject parent) where T : FrameworkElement
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var item = VisualTreeHelper.GetChild(parent, i);
            if (item is T control && control.IsVisible) yield return control;
            foreach (var child in Visible<T>(item)) yield return child;
        }
    }

    internal static async Task Run()
    {
        await Program.Test("local-demo-first-admin-confirms-password-before-creation", "native", () =>
        {
            var dialogType = typeof(Admin.App).Assembly.GetType("Maqtoop.Desktop.LocalDemoSetupWindow");
            Program.Step = "setup-window-available";
            Program.Check(dialogType != null);
            var requests = 0;
            string? loginReceived = null, passwordReceived = null;
            var dialog = (Window)Activator.CreateInstance(dialogType!, new FontFamily("Segoe UI"),
                (Func<CancellationToken, Task<bool>>)(_ => Task.FromResult(true)),
                (Func<string, string, Task<string?>>)((login, password) =>
                {
                    requests++;
                    loginReceived = login;
                    passwordReceived = password;
                    return Task.FromResult<string?>(null);
                }))!;
            Exception? interactionError = null;
            _ = dialog.Dispatcher.InvokeAsync(() =>
            {
                try
                {
                    var account = Visible<TextBox>(dialog).Single();
                    var passwords = Visible<PasswordBox>(dialog).ToArray();
                    var submit = Visible<Button>(dialog).Single(button => button.IsDefault);
                    account.Text = " DEMO.OWNER ";
                    passwords[0].Password = "  demo-only-secret  ";
                    passwords[1].Password = "different-secret";
                    Program.Step = "reject-mismatch";
                    submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Program.Check(requests == 0 && dialog.IsVisible);

                    Program.Step = "confirm-and-clear";
                    passwords[1].Password = "  demo-only-secret  ";
                    submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Program.Check(requests == 1 && loginReceived == "demo.owner" && passwordReceived == "  demo-only-secret  ");
                    Program.Check(passwords.All(password => password.Password.Length == 0));
                }
                catch (Exception error) { interactionError = error; }
                finally { if (dialog.IsVisible) dialog.Close(); }
            }, DispatcherPriority.ApplicationIdle);
            var completed = dialog.ShowDialog();
            if (interactionError != null) throw interactionError;
            Program.Check(completed == true);
        });
        foreach (var role in new[] { "admin", "merchant" })
        {
            await Program.Test(role + "-sign-in-layout-and-validation", "native", async () =>
            {
                var endpoint = new Uri("http://127.0.0.1:1");
                using var probe = role == "admin" ? (IDisposable)new AdminInterfaceProbe(endpoint) : new MerchantInterfaceProbe(endpoint);
                var window = probe is AdminInterfaceProbe admin ? admin.Window : ((MerchantInterfaceProbe)probe).Window;

                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Program.Check(window.WindowState == WindowState.Maximized);
                var evidence = Environment.GetEnvironmentVariable("MAQTOOP_SIGN_IN_EVIDENCE");
                if (!string.IsNullOrWhiteSpace(evidence) && role == "merchant")
                {
                    using var localMerchant = new MerchantInterfaceProbe(localDemo: true);
                    localMerchant.Window.Show();
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Directory.CreateDirectory(evidence);
                    HandoverCycleTests.CaptureDpis(localMerchant.Window, evidence, "merchant-local-login-maximized", 96);
                }
                window.WindowState = WindowState.Normal;
                foreach (var width in new[] { 1050, 570 })
                {
                    window.Width = width;
                    window.Height = 540;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    var submit = Visible<Button>(window).Single(b => AutomationProperties.GetName(b) == "دخول");
                    var account = Visible<TextBox>(window).Single();
                    var password = Visible<PasswordBox>(window).Single();
                    Program.Step = $"layout-{width}";
                    Program.Check(Visible<TextBlock>(window).Any(t => t.Name == "RoleTitle") == (role == "admin" || width >= 808));
                    if (!string.IsNullOrWhiteSpace(evidence))
                    {
                        Directory.CreateDirectory(evidence);
                        HandoverCycleTests.CaptureDpis(window, evidence, $"{role}-login-{width}", 96);
                    }
                    submit.BringIntoView();
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    var bounds = submit.TransformToAncestor(window).TransformBounds(new Rect(submit.RenderSize));
                    Program.Step = $"bounds-{width}-{bounds}-{submit.ActualHeight}-{window.ActualHeight}";
                    Program.Check(bounds.Left >= 0 && bounds.Top >= 0 && bounds.Right <= window.ActualWidth && bounds.Bottom <= window.ActualHeight);
                    Program.Step = "account-required"; account.Clear();
                    submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Program.Check(Visible<TextBlock>(window).Any(t => t.Text == "أدخل اسم الحساب."));
                    Program.Step = "password-required"; account.Text = "layout-check";
                    submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Program.Check(Visible<TextBlock>(window).Any(t => t.Text == "أدخل كلمة المرور."));
                    Program.Check(password.Password.Length == 0);

                    Program.Step = "password-mask-and-reveal";
                    password.Password = "test-mask";
                    var reveal = Visible<Button>(window).Single(b => AutomationProperties.GetName(b) == "إظهار كلمة المرور");
                    Program.Check(password.PasswordChar == '●');
                    Program.Check(!Visible<TextBlock>(window).Any(t => t.Text == "test-mask"));
                    reveal.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Program.Check(Visible<TextBlock>(window).Any(t => t.Text == "test-mask"));
                    Program.Check(AutomationProperties.GetName(reveal) == "إخفاء كلمة المرور");
                    reveal.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Program.Check(!Visible<TextBlock>(window).Any(t => t.Text == "test-mask"));
                    Program.Check(password.Password == "test-mask");
                    password.Clear();
                    account.Clear();
                }

                Program.Step = "connection-dialog";
                var config = Visible<Button>(window).Single(b => Equals(b.Content, "إعداد الاتصال بالخادم"));
                var opened = new TaskCompletionSource<bool>();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
                timer.Tick += (_, _) =>
                {
                    var dialog = window.OwnedWindows.OfType<Window>().SingleOrDefault(w => w.IsVisible);
                    if (dialog == null) return;
                    timer.Stop();
                    try
                    {
                        Program.Check(dialog.Title == "إعداد الاتصال بالخادم");
                        Program.Check(Visible<Button>(dialog).Any(b => AutomationProperties.GetName(b) == "إغلاق النافذة"));
                        Program.Check(Visible<TextBox>(dialog).Single().Text == endpoint.AbsoluteUri);
                        var evidence = Environment.GetEnvironmentVariable("MAQTOOP_SIGN_IN_EVIDENCE");
                        if (!string.IsNullOrWhiteSpace(evidence))
                            HandoverCycleTests.CaptureDpis(dialog, evidence, $"{role}-connection", 96);
                        opened.SetResult(true);
                    }
                    catch (Exception error) { opened.SetException(error); }
                    finally { dialog.Close(); }
                };
                timer.Start();
                try
                {
                    config.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await opened.Task.WaitAsync(TimeSpan.FromSeconds(15));
                }
                finally { timer.Stop(); }
            });
        }
        await Program.Test("invalid-startup-address-keeps-sign-in-available", "native", async () =>
        {
            var previous = Environment.GetEnvironmentVariable("MAQTOOP_API_URL");
            try
            {
                Environment.SetEnvironmentVariable("MAQTOOP_API_URL", "http://invalid.example");
                using var admin = new AdminInterfaceProbe();
                using var merchant = new MerchantInterfaceProbe();
                foreach (var window in new[] { admin.Window, merchant.Window })
                {
                    window.Show();
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Program.Check(Visible<TextBlock>(window).Any(t => t.Text == "تحقق من عنوان الخادم من إعداد الاتصال."));
                    Program.Check(Visible<Button>(window).Any(b => Equals(b.Content, "إعداد الاتصال بالخادم")));
                }
            }
            finally { Environment.SetEnvironmentVariable("MAQTOOP_API_URL", previous); }
        });
    }
}

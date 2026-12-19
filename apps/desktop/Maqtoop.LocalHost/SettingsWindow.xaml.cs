using System.Windows;
using Microsoft.Win32;

namespace Maqtoop.LocalHost;

public partial class SettingsWindow : Window
{
    const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunValueName = "MaqtoopLocalHost";

    public SettingsWindow()
    {
        InitializeComponent();
        FontFamily = App.ReferenceFont;
        AutoStartCheck.IsChecked = IsAutoStartEnabled();
        SaveButton.Click += (_, _) => Save();
        CloseButton.Click += (_, _) => Close();
    }

    static bool IsAutoStartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var value = key?.GetValue(RunValueName) as string;
            return !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    void Save()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (AutoStartCheck.IsChecked == true)
            {
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exe))
                {
                    key.SetValue(RunValueName, $"\"{exe}\" --minimized", RegistryValueKind.String);
                }
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
            DialogResult = true;
            Close();
        }
        catch
        {
            ErrorText.Text = "تعذر تحديث إعداد بدء التشغيل لهذا المستخدم.";
            ErrorText.Visibility = Visibility.Visible;
        }
    }
}

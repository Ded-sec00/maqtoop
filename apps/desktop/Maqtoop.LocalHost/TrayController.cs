using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Maqtoop.LocalHost;

internal sealed class TrayController : IDisposable
{
    readonly NotifyIcon notifyIcon;
    readonly Icon? loadedIcon;
    bool disposed;
    bool tipShownOnce;

    internal TrayController(
        Action onShow,
        Action onOpenAdmin,
        Action onOpenMerchant,
        Action onCheckStatus,
        Action onSafeStop,
        Action onExit)
    {
        var iconPath = Path.Combine(AppContext.BaseDirectory, "assets", "brand.ico");
        if (File.Exists(iconPath))
        {
            try { loadedIcon = new Icon(iconPath); } catch { }
        }

        var menu = new ContextMenuStrip { RightToLeft = RightToLeft.Yes };
        var showItem = new ToolStripMenuItem("إظهار مركز اتصال مقطوب", null, (_, _) => onShow())
        {
            Font = new Font(menu.Font, FontStyle.Bold)
        };
        menu.Items.Add(showItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("فتح الإدارة", null, (_, _) => onOpenAdmin()));
        menu.Items.Add(new ToolStripMenuItem("فتح التاجر", null, (_, _) => onOpenMerchant()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("فحص الاتصال", null, (_, _) => onCheckStatus()));
        menu.Items.Add(new ToolStripMenuItem("إيقاف آمن", null, (_, _) => onSafeStop()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("إنهاء المركز", null, (_, _) => onExit()));

        notifyIcon = new NotifyIcon
        {
            Text = "مركز اتصال مقطوب",
            Icon = loadedIcon ?? SystemIcons.Application,
            ContextMenuStrip = menu,
            Visible = true
        };
        notifyIcon.DoubleClick += (_, _) => onShow();
    }

    internal void UpdateTooltip(string statusText)
    {
        if (disposed) return;
        var text = $"مركز اتصال مقطوب — {statusText}";
        notifyIcon.Text = text.Length > 63 ? text[..63] : text;
    }

    internal void ShowMinimizedHintOnce()
    {
        if (disposed || tipShownOnce) return;
        tipShownOnce = true;
        notifyIcon.ShowBalloonTip(
            3500,
            "مركز اتصال مقطوب",
            "يعمل المركز الآن بجوار الساعة للحفاظ على حالة الخادم المحلي.",
            ToolTipIcon.Info);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        notifyIcon.Visible = false;
        notifyIcon.Dispose();
        loadedIcon?.Dispose();
    }
}

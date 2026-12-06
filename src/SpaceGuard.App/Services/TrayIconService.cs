using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using SpaceGuard.Core;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Drives;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.Core.Utilities;
using SpaceGuard.ViewModels.Abstractions;
using Forms = System.Windows.Forms;

namespace SpaceGuard.App.Services;

/// <summary>
/// System tray icon: a shield whose ring shows how full the system drive is, a tooltip with the
/// free space, a quick-action menu and balloon notifications. Also the app's INotificationService.
/// </summary>
public sealed class TrayIconService : INotificationService, IDisposable
{
    private readonly IDriveService _drives;
    private readonly ISettingsService _settings;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;
    private Forms.NotifyIcon? _icon;
    private Icon? _currentIcon;
    private int _lastBucket = -1;

    public event EventHandler? OpenRequested;
    public event EventHandler? QuickScanRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? ExitRequested;

    private static string AppVersion => typeof(TrayIconService).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    private static void OpenLink(string uri)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // No browser or mail client registered: nothing useful to do from the tray.
        }
    }

    public TrayIconService(IDriveService drives, ISettingsService settings)
    {
        _drives = drives;
        _settings = settings;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _timer.Tick += (_, _) => Refresh();
        _settings.Changed += (_, s) => _dispatcher.BeginInvoke(new Action(() => SetVisible(s.ShowTrayIcon)));
    }

    public void Initialize()
    {
        if (_icon is not null) return;
        var menu = new Forms.ContextMenuStrip { ShowImageMargin = false };
        menu.Items.Add("Open SpaceGuard", null, (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty)).Font = new Font(menu.Font, System.Drawing.FontStyle.Bold);
        menu.Items.Add("Quick Safe Scan", null, (_, _) => QuickScanRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add("Settings", null, (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Email support…", null, (_, _) => OpenLink(Brand.SupportMailto(AppVersion)));
        menu.Items.Add("Visit helao2.com", null, (_, _) => OpenLink(Brand.Website));
        menu.Items.Add(new Forms.ToolStripLabel($"SpaceGuard {AppVersion} · by {Brand.Company}") { ForeColor = System.Drawing.Color.Gray });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty));

        _icon = new Forms.NotifyIcon { ContextMenuStrip = menu, Text = "SpaceGuard" };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) OpenRequested?.Invoke(this, EventArgs.Empty);
        };
        _icon.BalloonTipClicked += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);
        Refresh();
        SetVisible(_settings.Current.ShowTrayIcon);
        _timer.Start();
    }

    public void SetVisible(bool visible)
    {
        if (_icon is not null) _icon.Visible = visible;
    }

    public bool IsVisible => _icon?.Visible == true;

    public void Refresh()
    {
        if (_icon is null) return;
        DriveModel? drive = null;
        try { drive = _drives.GetSystemDrive(); }
        catch (Exception) { /* drive info unavailable */ }

        var usedRatio = drive is null || drive.TotalBytes <= 0 ? 0 : 1 - (double)drive.FreeBytes / drive.TotalBytes;
        var low = drive is not null && drive.FreePercent < _settings.Current.Notifications.LowSpaceThresholdPercent;
        var bucket = (int)Math.Round(usedRatio * 24) + (low ? 100 : 0);

        var tip = drive is null ? "SpaceGuard" : $"SpaceGuard — {drive.Name} {ByteSize.Format(drive.FreeBytes)} free";
        _icon.Text = tip.Length > 63 ? tip[..63] : tip;

        if (bucket == _lastBucket) return;
        _lastBucket = bucket;
        var old = _currentIcon;
        _currentIcon = CreateIcon(usedRatio, low);
        _icon.Icon = _currentIcon;
        old?.Dispose();
    }

    /// <summary>Classic balloon (the fallback when Windows toasts are off or unavailable). Buttons aren't supported here.</summary>
    public void Notify(string title, string message, NotificationKind kind = NotificationKind.Info, NotificationButton? button = null)
    {
        _dispatcher.BeginInvoke(new Action(() =>
        {
            if (_icon is null) return;
            var wasVisible = _icon.Visible;
            _icon.Visible = true; // balloons need a visible icon
            _icon.ShowBalloonTip(5000, title, message, kind switch
            {
                NotificationKind.Warning => Forms.ToolTipIcon.Warning,
                NotificationKind.Error => Forms.ToolTipIcon.Error,
                _ => Forms.ToolTipIcon.Info,
            });
            if (!wasVisible)
            {
                var hide = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
                hide.Tick += (_, _) => { hide.Stop(); SetVisible(_settings.Current.ShowTrayIcon); };
                hide.Start();
            }
        }));
    }

    /// <summary>Draws a 32px icon: a usage ring around a small shield.</summary>
    private static Icon CreateIcon(double usedRatio, bool low)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(System.Drawing.Color.Transparent);

            var ringColor = low ? System.Drawing.Color.FromArgb(239, 68, 68) : System.Drawing.Color.FromArgb(59, 130, 246);
            using (var track = new Pen(System.Drawing.Color.FromArgb(90, 148, 163, 184), 3.5f))
                g.DrawEllipse(track, 2.5f, 2.5f, 27, 27);
            using (var ring = new Pen(ringColor, 3.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                var sweep = (float)Math.Clamp(usedRatio * 360, 6, 360);
                g.DrawArc(ring, 2.5f, 2.5f, 27, 27, -90, sweep);
            }

            using var shield = new GraphicsPath();
            shield.AddLines(new[]
            {
                new PointF(16, 8), new PointF(23, 10.5f), new PointF(22.5f, 17), new PointF(16, 24),
                new PointF(9.5f, 17), new PointF(9, 10.5f),
            });
            shield.CloseFigure();
            using var fill = new SolidBrush(System.Drawing.Color.White);
            g.FillPath(fill, shield);
        }

        var handle = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(handle);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);

    public void Dispose()
    {
        _timer.Stop();
        if (_icon is not null)
        {
            _icon.Visible = false;
            _icon.Dispose();
            _icon = null;
        }
        _currentIcon?.Dispose();
    }
}

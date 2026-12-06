using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace SpaceGuard.App.Controls;

/// <summary>
/// Loads small thumbnails off the UI thread. Files are opened with full sharing and fully
/// read into memory (CacheOption.OnLoad), so previews never keep a file locked.
/// </summary>
public static class ImageLoader
{
    private static readonly SemaphoreSlim Gate = new(3);

    public static readonly DependencyProperty PathProperty = DependencyProperty.RegisterAttached(
        "Path", typeof(string), typeof(ImageLoader), new PropertyMetadata(null, OnPathChanged));

    public static string? GetPath(DependencyObject d) => (string?)d.GetValue(PathProperty);
    public static void SetPath(DependencyObject d, string? value) => d.SetValue(PathProperty, value);

    private static async void OnPathChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image) return;
        image.Source = null;
        if (e.NewValue is not string path || string.IsNullOrEmpty(path)) return;

        var bitmap = await Task.Run(() => Load(path));
        if (bitmap is not null && Equals(GetPath(image), path)) image.Source = bitmap;
    }

    private static BitmapImage? Load(string path)
    {
        Gate.Wait();
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > 60 * 1024 * 1024) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bitmap.DecodePixelWidth = 96;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
        finally
        {
            Gate.Release();
        }
    }
}

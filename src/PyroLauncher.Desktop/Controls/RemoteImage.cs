using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using PyroLauncher.Core;

namespace PyroLauncher.Desktop.Controls;

/// <summary>
/// Loads an image from a URL asynchronously (disk + memory cache):
/// <c>c:RemoteImage.Url="{Binding IconUrl}" c:RemoteImage.DecodeWidth="64"</c> on an Image.
/// </summary>
public class RemoteImage : AvaloniaObject
{
    // Recent icons stay decoded (lists reopen without flicker); browsing many Discover pages no longer keeps every icon forever.
    private static readonly ImageCache<IImage> Memory = new(600);
    private static readonly SemaphoreSlim Throttle = new(8);

    public static readonly AttachedProperty<string?> UrlProperty =
        AvaloniaProperty.RegisterAttached<RemoteImage, Image, string?>("Url");

    public static readonly AttachedProperty<int> DecodeWidthProperty =
        AvaloniaProperty.RegisterAttached<RemoteImage, Image, int>("DecodeWidth", 96);

    public static string? GetUrl(Image d) => d.GetValue(UrlProperty);
    public static void SetUrl(Image d, string? v) => d.SetValue(UrlProperty, v);
    public static int GetDecodeWidth(Image d) => d.GetValue(DecodeWidthProperty);
    public static void SetDecodeWidth(Image d, int v) => d.SetValue(DecodeWidthProperty, v);

    static RemoteImage()
    {
        UrlProperty.Changed.AddClassHandler<Image>((img, e) => _ = OnUrlChanged(img, e.NewValue as string));
    }

    private static async Task OnUrlChanged(Image img, string? url)
    {
        img.Source = null;
        if (string.IsNullOrWhiteSpace(url)) return;
        var width = GetDecodeWidth(img);
        var key = $"{width}|{url}";
        if (Memory.TryGet(key, out var cached)) { img.Source = cached; return; }
        var src = await LoadAsync(url, width);
        if (src == null) return;
        // Icons are small: keep recent ones strongly. Big images and animations (many frames) are only cached weakly.
        if (width <= 160 && src is not AnimatedBitmap) Memory.Set(key, src);
        else Memory.SetWeak(key, src);
        if (GetUrl(img) == url) img.Source = src;
    }

    public static async Task<IImage?> LoadAsync(string url, int decodeWidth)
    {
        try
        {
            var name = Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(url)));
            var file = Path.Combine(AppPaths.ImageCache, name);
            byte[] bytes;
            if (File.Exists(file)) bytes = await File.ReadAllBytesAsync(file);
            else
            {
                await Throttle.WaitAsync();
                try { bytes = await Http.GetBytesAsync(url); }
                finally { Throttle.Release(); }
                try { await File.WriteAllBytesAsync(file, bytes); } catch { }
            }
            return await Task.Run(() => Ui.DecodeImage(bytes, decodeWidth) as IImage);
        }
        catch (Exception ex)
        {
            Log.Warn($"Image load failed {url}: {ex.Message}");
            return null;
        }
    }
}

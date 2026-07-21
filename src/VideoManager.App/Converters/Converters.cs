using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using VideoManager.Core.Constants;
using Windows.UI;

namespace VideoManager.App.Converters;

/// <summary>布尔值转可见性：true → Visible，false → Collapsed。</summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => value is bool b && b ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => value is Visibility v && v == Visibility.Visible;
}

/// <summary>反向布尔值转可见性：false → Visible，true → Collapsed。</summary>
public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => value is bool b && b ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => value is Visibility v && v == Visibility.Collapsed;
}

/// <summary>空值转可见性：null → Collapsed，非空 → Visible。</summary>
public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => value is null ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}

/// <summary>反向空值转可见性：null → Visible，非空 → Collapsed。</summary>
public sealed class InverseNullToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => value is null ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}

/// <summary>字节数转可读字符串：12.3 MB / 4.5 GB 等。</summary>
public sealed class BytesToReadableConverter : IValueConverter
{
    private static readonly string[] Units = { "B", "KB", "MB", "GB", "TB", "PB" };

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not long bytes)
        {
            if (value is int i) bytes = i;
            else return "--";
        }

        if (bytes == 0)
        {
            return "0 B";
        }

        double size = Math.Abs(bytes);
        int unitIndex = 0;
        while (size >= 1024 && unitIndex < Units.Length - 1)
        {
            size /= 1024;
            unitIndex++;
        }

        return $"{size:0.##} {Units[unitIndex]}";
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}

/// <summary>
/// TimeSpan 或秒数（double/int/long）转可读时间字符串：HH:MM:SS（≥1小时）或 MM:SS。
/// </summary>
public sealed class TimeSpanToStringConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        TimeSpan ts;
        switch (value)
        {
            case TimeSpan span:
                ts = span;
                break;
            case double d when d >= 0:
                ts = TimeSpan.FromSeconds(d);
                break;
            case int i when i >= 0:
                ts = TimeSpan.FromSeconds(i);
                break;
            case long l when l >= 0:
                ts = TimeSpan.FromSeconds(l);
                break;
            default:
                return "--:--";
        }

        return ts.TotalHours >= 1
            ? ts.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture)
            : ts.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}

/// <summary>
/// 枚举转布尔：当绑定值等于 ConverterParameter 字符串（枚举名）时返回 true，
/// 适用于 RadioButton 绑定到枚举的场景。
/// </summary>
public sealed class EnumToBooleanConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is null || parameter is null)
        {
            return false;
        }

        return string.Equals(
            value.ToString(),
            parameter.ToString(),
            StringComparison.OrdinalIgnoreCase);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        if (value is bool b && b && parameter is not null && targetType is { } type)
        {
            try
            {
                return Enum.Parse(type, parameter.ToString()!, ignoreCase: true);
            }
            catch
            {
                return DependencyProperty.UnsetValue;
            }
        }

        return DependencyProperty.UnsetValue;
    }
}

/// <summary>
/// 缩略图路径转 BitmapImage：路径无效时返回空 BitmapImage。
/// 关键修复：使用 SetSource(IRandomAccessStream) 同步加载文件流，
/// 完全绕过 WinUI ImageCache 和文件级缓存，确保自定义缩略图被覆盖后立即显示新内容。
/// 同时支持 GIF 动图自动循环播放（BitmapImage 原生支持 Animated GIF）。
/// 性能优化：对 GIF 文件设置 DecodePixelWidth，避免大尺寸 GIF 全分辨率解码导致列表卡顿。
/// </summary>
public sealed class ThumbnailPathToImageConverter : IValueConverter
{
    /// <summary>列表缩略图默认解码宽度上限（节省内存）。</summary>
    private const int DefaultDecodePixelWidth = 240;

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is string path && !string.IsNullOrWhiteSpace(path))
        {
            try
            {
                if (File.Exists(path))
                {
                    // 防御性检查：超大 GIF（动图）拒绝加载，避免在 GridView 中
                    // 同时解码多个大 GIF 触发 OOM 与 STATUS_STOWED_EXCEPTION 闪退
                    var isGif = path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);
                    if (isGif)
                    {
                        try
                        {
                            var fi = new FileInfo(path);
                            if (fi.Length > AppConstants.GifDisplayMaxSize)
                            {
                                // 超大 GIF：返回空 BitmapImage（占位），不抛异常
                                return new BitmapImage();
                            }
                        }
                        catch
                        {
                            // 文件信息读取失败时继续尝试加载
                        }
                    }

                    var bitmap = new BitmapImage
                    {
                        // 双重保险：同时设置 IgnoreImageCache 防止异步加载时命中缓存
                        CreateOptions = BitmapCreateOptions.IgnoreImageCache
                    };

                    // 性能优化：限制解码宽度，避免大图（尤其是 GIF 动图）占满内存
                    // - JPEG/PNG：原本就 200×112，设置无副作用
                    // - GIF 动图：限制每帧解码尺寸，动画照常播放，内存占用显著降低
                    int decodeWidth = DefaultDecodePixelWidth;
                    if (parameter is string paramStr
                        && int.TryParse(paramStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var customWidth)
                        && customWidth > 0)
                    {
                        decodeWidth = customWidth;
                    }
                    bitmap.DecodePixelWidth = decodeWidth;

                    // 关键：通过文件流加载，绕过 URI 缓存层
                    // 对于 GIF 文件，BitmapImage 会自动检测并启用动画播放
                    using var fileStream = File.OpenRead(path);
                    using var randomStream = fileStream.AsRandomAccessStream();
                    bitmap.SetSource(randomStream);
                    return bitmap;
                }
            }
            catch
            {
                // 忽略异常，返回占位
            }
        }

        return new BitmapImage();
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}

/// <summary>
/// 标签颜色字符串（如 "#FF8800"）转 SolidColorBrush。
/// 无效时返回灰色画刷。
/// </summary>
public sealed class TagColorToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush Fallback =
        new(Color.FromArgb(255, 120, 120, 120));

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is string color && !string.IsNullOrWhiteSpace(color))
        {
            var parsed = TryParseHexColor(color);
            if (parsed.HasValue)
            {
                return new SolidColorBrush(parsed.Value);
            }
        }

        return Fallback;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();

    private static Color? TryParseHexColor(string hex)
    {
        try
        {
            string h = hex.StartsWith("#", StringComparison.OrdinalIgnoreCase)
                ? hex.Substring(1)
                : hex;

            byte a, r, g, b;
            if (h.Length == 6)
            {
                a = 255;
                r = byte.Parse(h.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                g = byte.Parse(h.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                b = byte.Parse(h.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            }
            else if (h.Length == 8)
            {
                a = byte.Parse(h.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                r = byte.Parse(h.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                g = byte.Parse(h.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                b = byte.Parse(h.AsSpan(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            }
            else
            {
                return null;
            }

            return Color.FromArgb(a, r, g, b);
        }
        catch
        {
            return null;
        }
    }
}

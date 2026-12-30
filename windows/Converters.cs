using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Onda;

/// <summary>Caminho do arquivo -> miniatura (160 px de largura; ConverterParameter=320 para cartões e capas), com cache simples.</summary>
public sealed class PathToImageConverter : IValueConverter
{
    static readonly Dictionary<string, BitmapImage> Cache = new();

    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not string path || path.Length == 0) return null;
        int width = parameter is string p && int.TryParse(p, out var n) ? n : 160;
        var key = width + "|" + path;
        if (Cache.TryGetValue(key, out var hit)) return hit;
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bi.DecodePixelWidth = width;
            bi.UriSource = new Uri(path);
            bi.EndInit();
            bi.Freeze();
            if (Cache.Count > 160)
            {
                var keys = new List<string>(Cache.Keys);
                for (int i = 0; i < keys.Count / 2; i++) Cache.Remove(keys[i]);
            }
            Cache[key] = bi;
            return bi;
        }
        catch { return null; }
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();

    public static void Clear() => Cache.Clear();
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is bool b && !b;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is bool b && !b;
}

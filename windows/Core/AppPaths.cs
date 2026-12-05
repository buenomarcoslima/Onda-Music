using System;
using System.IO;

namespace Onda.Core;

/// <summary>Todos os dados do app ficam em %LOCALAPPDATA%\Onda (nada de conta, nada na nuvem).</summary>
public static class AppPaths
{
    /// <summary>%LOCALAPPDATA%\Onda. Só para testes: a variável ONDA_DATA_DIR troca a pasta.</summary>
    public static readonly string Root = Environment.GetEnvironmentVariable("ONDA_DATA_DIR") is { Length: > 0 } test
        ? test : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Onda");

    public static string Bin => Path.Combine(Root, "bin");
    public static string Cache => Path.Combine(Root, "cache");
    public static string Thumbs => Path.Combine(Root, "thumbs");
    public static string Logs => Path.Combine(Root, "logs");
    public static string LibraryFile => Path.Combine(Root, "library.json");
    public static string SettingsFile => Path.Combine(Root, "settings.json");

    public static void EnsureDirs()
    {
        foreach (var d in new[] { Root, Bin, Cache, Thumbs, Logs })
            Directory.CreateDirectory(d);
    }

    public static void Log(string text)
    {
        try
        {
            Directory.CreateDirectory(Logs);
            var f = Path.Combine(Logs, "onda.log");
            if (File.Exists(f) && new FileInfo(f).Length > 512 * 1024)
                File.Move(f, f + ".old", true);
            File.AppendAllText(f, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}{Environment.NewLine}");
        }
        catch { /* log nunca pode derrubar o app */ }
    }
}

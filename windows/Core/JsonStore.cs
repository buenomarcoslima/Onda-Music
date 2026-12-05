using System;
using System.IO;
using System.Text.Json;

namespace Onda.Core;

public static class JsonStore
{
    static readonly JsonSerializerOptions Opt = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static T? Load<T>(string path) where T : class
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var fs = File.OpenRead(path);
            return JsonSerializer.Deserialize<T>(fs, Opt);
        }
        catch (Exception ex)
        {
            AppPaths.Log("JsonStore.Load falhou: " + path + " -> " + ex.Message);
            try { File.Copy(path, path + ".corrompido", true); } catch { }
            return null;
        }
    }

    /// <summary>Escrita atômica: grava em .tmp e troca, para nunca deixar o arquivo pela metade.</summary>
    public static void Save<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            using (var fs = File.Create(tmp))
                JsonSerializer.Serialize(fs, value, Opt);
            File.Move(tmp, path, true);
        }
        catch (Exception ex)
        {
            AppPaths.Log("JsonStore.Save falhou: " + path + " -> " + ex.Message);
        }
    }
}

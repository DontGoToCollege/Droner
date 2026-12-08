using System.Text.Json;
using System.Text.Json.Serialization;

namespace Droner.Core;

/// <summary>The user's recordings, hotkeys and menus live in Droner-Data\library.json next to the exe.</summary>
public static class Store
{
    public static readonly string DataDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory, "Droner-Data");
    static string FilePath => Path.Combine(DataDir, "library.json");

    static readonly JsonSerializerOptions json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public static Library Lib { get; set; } = new();
    public static event Action? Changed;

    public static void Load()
    {
        Directory.CreateDirectory(DataDir);
        if (!File.Exists(FilePath)) { Lib = new Library(); return; }
        try { Lib = JsonSerializer.Deserialize<Library>(File.ReadAllText(FilePath), json) ?? new Library(); }
        catch (Exception ex)
        {
            // Never overwrite a file we couldn't read: keep it aside so nothing is lost
            var aside = FilePath + $".unreadable-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Copy(FilePath, aside, true);
            Log.Error($"library.json couldn't be read, kept as {aside}", ex);
            Lib = new Library();
        }
    }

    public static void Save()
    {
        Directory.CreateDirectory(DataDir);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(Lib, json));
        if (File.Exists(FilePath)) File.Replace(tmp, FilePath, Path.Combine(DataDir, "library.bak.json"));
        else File.Move(tmp, FilePath);
        Changed?.Invoke();
    }

    public static T Clone<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, json), json)!;
}

public static class Log
{
    static readonly object gate = new();
    static string FilePath => Path.Combine(Store.DataDir, "droner.log");

    public static void Info(string msg) => Write(msg);
    public static void Error(string what, Exception ex) => Write($"ERROR {what}: {ex}");

    static void Write(string msg)
    {
        try
        {
            lock (gate)
            {
                Directory.CreateDirectory(Store.DataDir);
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 1_000_000) File.Move(FilePath, FilePath + ".old", true);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {msg}{Environment.NewLine}");
            }
        }
        catch { /* logging must never break anything */ }
    }
}

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Droner.Core;

/// <summary>The user's recordings, hotkeys and menus live in Droner-Data\library.json next to the exe.</summary>
public static class Store
{
    public static readonly string DataDir = PickDataDir();
    static string BakPath => Path.Combine(DataDir, "library.bak.json");

    /// <summary>Set when library.json was unreadable and the backup was used; shown to the user once at startup.</summary>
    public static string? LoadNotice { get; private set; }

    // Next to the exe (portable) unless that folder can't be written (e.g. Program Files)
    static string PickDataDir()
    {
        var home = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory, "Droner-Data");
        try
        {
            Directory.CreateDirectory(home);
            var probe = Path.Combine(home, $".probe-{Environment.ProcessId}");
            File.WriteAllText(probe, "x"); File.Delete(probe);
            return home;
        }
        catch { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Droner", "Droner-Data"); }
    }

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
        if (!File.Exists(FilePath) && !File.Exists(BakPath)) { Lib = new Library(); return; }
        Exception? err = null;
        if (File.Exists(FilePath))
        {
            try { Lib = Read(FilePath); Log.Info("Loaded library.json"); return; }
            catch (Exception ex) { err = ex; }
            // Move (not copy) the broken file away, or the next Save's File.Replace would overwrite the good .bak with it
            var aside = FilePath + $".unreadable-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Move(FilePath, aside, true);
            Log.Error($"library.json couldn't be read, kept as {aside}", err);
        }
        if (File.Exists(BakPath))
        {
            try
            {
                Lib = Read(BakPath);
                Log.Info("Loaded library.bak.json");
                LoadNotice = "Your library file was damaged, so Droner loaded the last backup. The damaged file was kept in the Droner-Data folder.";
                return;
            }
            catch (Exception ex)
            {
                var aside = BakPath + $".unreadable-{DateTime.Now:yyyyMMdd-HHmmss}";
                File.Copy(BakPath, aside, true);
                Log.Error($"library.bak.json couldn't be read either, kept as {aside}", ex);
            }
        }
        Lib = new Library();
        LoadNotice = "Your library file couldn't be read and there was no usable backup, so Droner started empty. The old files were kept in the Droner-Data folder.";
    }

    static Library Read(string path)
    {
        string text = "";
        Retry(() => text = File.ReadAllText(path)); // a briefly locked file isn't a damaged one
        return JsonSerializer.Deserialize<Library>(text, json) ?? throw new InvalidDataException("empty library");
    }

    // Antivirus or OneDrive can briefly lock the file
    static void Retry(Action a)
    {
        for (int i = 0; ; i++)
            try { a(); return; }
            catch (Exception e) when (i < 4 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(150); }
    }

    public static void Save()
    {
        Directory.CreateDirectory(DataDir);
        var tmp = FilePath + ".tmp";
        var text = JsonSerializer.Serialize(Lib, json);
        Retry(() => File.WriteAllText(tmp, text));
        Retry(() =>
        {
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, BakPath);
            else File.Move(tmp, FilePath);
        });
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

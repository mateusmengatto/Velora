using System.IO;
using System.Text.Json;

namespace Velora.Core;

public sealed class NoteItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Text { get; set; } = "";
    public bool Done { get; set; }
}

public static class NotesStore
{
    private static string NotesPath => Path.Combine(AppConfig.AppDir, "notes.json");
    public static event Action? Changed;

    private static List<NoteItem> _items = new();
    public static IReadOnlyList<NoteItem> Items => _items;

    public static void Load()
    {
        try
        {
            Directory.CreateDirectory(AppConfig.AppDir);
            if (File.Exists(NotesPath))
            {
                var loaded = JsonSerializer.Deserialize<List<NoteItem>>(File.ReadAllText(NotesPath));
                if (loaded != null) { _items = loaded; return; }
            }
        }
        catch { }

        _items = new List<NoteItem>
        {
            new() { Text = "Personalizar tema e widgets no Velora", Done = false },
            new() { Text = "Testar efeitos vivos & visualizador", Done = false },
            new() { Text = "Arrastar widgets para organizar o desktop", Done = true }
        };
        Save();
    }

    public static void Add(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        _items.Insert(0, new NoteItem { Text = text.Trim() });
        Save();
        Changed?.Invoke();
    }

    public static void Toggle(string id)
    {
        var item = _items.FirstOrDefault(x => x.Id == id);
        if (item == null) return;
        item.Done = !item.Done;
        Save();
        Changed?.Invoke();
    }

    public static void Remove(string id)
    {
        _items.RemoveAll(x => x.Id == id);
        Save();
        Changed?.Invoke();
    }

    public static void ClearCompleted()
    {
        _items.RemoveAll(x => x.Done);
        Save();
        Changed?.Invoke();
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(AppConfig.AppDir);
            File.WriteAllText(NotesPath, JsonSerializer.Serialize(_items, AppConfig.JsonOpts));
        }
        catch { }
    }
}

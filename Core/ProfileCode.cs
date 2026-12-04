using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace Velora.Core;

/// <summary>
/// Shareable desktop setup profile codec (Gzip + Crockford Base32),
/// producing compact VELORA1-XXXXX-XXXXX-... codes and .velora ZIP files.
/// </summary>
public static class ProfileCode
{
    private const string Prefix = "VELORA1";
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public static string ExportCode(AppConfig cfg)
    {
        var json = JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = false });
        var raw = Encoding.UTF8.GetBytes(json);
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            gz.Write(raw, 0, raw.Length);
        var b32 = ToCrockfordBase32(ms.ToArray());
        var sb = new StringBuilder(Prefix);
        for (int i = 0; i < b32.Length; i += 5)
        {
            sb.Append('-');
            sb.Append(b32, i, Math.Min(5, b32.Length - i));
        }
        return sb.ToString();
    }

    public static bool TryImportCode(string code, out AppConfig? config, out string error)
    {
        config = null;
        error = "";
        try
        {
            if (string.IsNullOrWhiteSpace(code)) { error = "Código vazio."; return false; }
            code = code.Trim().TrimStart('\uFEFF');
            int dash = code.IndexOf('-');
            if (dash < 0) { error = "Formato de código inválido."; return false; }
            string prefix = code[..dash].ToUpperInvariant();
            if (prefix != Prefix)
            {
                error = $"Prefixo não suportado ({prefix}). Esperado: {Prefix}.";
                return false;
            }
            string payload = code[(dash + 1)..];
            byte[] compressed = FromCrockfordBase32(payload);
            using var input = new MemoryStream(compressed);
            using var gz = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            gz.CopyTo(output);
            var json = Encoding.UTF8.GetString(output.ToArray());
            config = JsonSerializer.Deserialize<AppConfig>(json, AppConfig.JsonOpts);
            if (config == null) { error = "JSON de perfil inválido."; return false; }
            config.EnsureDefaults();
            return true;
        }
        catch (Exception ex)
        {
            error = $"Falha ao decodificar perfil: {ex.Message}";
            return false;
        }
    }

    public static void SaveToFile(string path, AppConfig cfg, string profileName)
    {
        string code = ExportCode(cfg);
        if (File.Exists(path)) File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        var entry = zip.CreateEntry("setup");
        using var sw = new StreamWriter(entry.Open(), Encoding.UTF8);
        sw.Write(code);
        var meta = zip.CreateEntry("meta.json");
        using var mw = new StreamWriter(meta.Open(), Encoding.UTF8);
        mw.Write(JsonSerializer.Serialize(new { name = profileName, createdAt = DateTime.UtcNow, version = 1 }));
    }

    public static bool TryLoadFromFile(string path, out AppConfig? config, out string error)
    {
        config = null;
        error = "";
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var entry = zip.GetEntry("setup");
            if (entry == null) { error = "Arquivo .velora sem entrada 'setup'."; return false; }
            using var sr = new StreamReader(entry.Open(), Encoding.UTF8);
            string code = sr.ReadToEnd();
            return TryImportCode(code, out config, out error);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static string ToCrockfordBase32(byte[] data)
    {
        var sb = new StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = 0, bits = 0;
        foreach (byte b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                bits -= 5;
                sb.Append(Alphabet[(buffer >> bits) & 31]);
            }
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    private static byte[] FromCrockfordBase32(string s)
    {
        var outBytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (char raw in s.ToUpperInvariant())
        {
            char ch = raw switch { 'O' => '0', 'I' or 'L' => '1', _ => raw };
            int idx = Alphabet.IndexOf(ch);
            if (idx < 0) continue;
            buffer = (buffer << 5) | idx;
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                outBytes.Add((byte)((buffer >> bits) & 0xFF));
            }
        }
        return outBytes.ToArray();
    }
}

public static class BuiltinPresets
{
    public sealed record PresetItem(string Name, string Description, string AccentHex, Action<AppConfig> Apply);

    public static readonly IReadOnlyList<PresetItem> All = new[]
    {
        new PresetItem("Midnight Focus", "Glass escuro roxo + Relógio Grand + Monitor + Chuva leve", "#A878FF", cfg =>
        {
            cfg.ThemeName = "Midnight"; cfg.SurfaceStyle = "glass";
            cfg.ClockEnabled = true; cfg.ClockStyle = "grand"; cfg.ClockScale = 1.15;
            cfg.SysEnabled = true; cfg.SysStyle = "card";
            cfg.WeatherEnabled = true; cfg.WeatherStyle = "sky";
            cfg.NotesEnabled = true; cfg.PlayerEnabled = true; cfg.PlayerStyle = "vinyl";
            cfg.FxEffect = "rain"; cfg.FxDensity = 0.45; cfg.FxVhsEnabled = false; cfg.FxGlitchEnabled = false;
            cfg.VisEnabled = true; cfg.VisMode = "wave"; cfg.VisColorMode = "theme";
        }),
        new PresetItem("Aurora Zen", "Esmeralda suave + Neve flutuante + Calendário + Clima", "#38E0C8", cfg =>
        {
            cfg.ThemeName = "Aurora"; cfg.SurfaceStyle = "glass";
            cfg.ClockEnabled = true; cfg.ClockStyle = "minimal"; cfg.ClockScale = 1.1;
            cfg.SysEnabled = true; cfg.SysStyle = "line";
            cfg.WeatherEnabled = true; cfg.WeatherStyle = "sky";
            cfg.CalendarEnabled = true; cfg.NotesEnabled = true;
            cfg.FxEffect = "snow"; cfg.FxDensity = 0.5; cfg.FxVhsEnabled = false; cfg.FxGlitchEnabled = false;
            cfg.VisEnabled = true; cfg.VisMode = "bars"; cfg.VisColorMode = "duo";
        }),
        new PresetItem("Cyber Sunset", "Neon + VHS + Visualizador Ring + Faíscas", "#FF6F9C", cfg =>
        {
            cfg.ThemeName = "Sunset"; cfg.SurfaceStyle = "neon";
            cfg.ClockEnabled = true; cfg.ClockStyle = "split"; cfg.ClockScale = 1.1;
            cfg.SysEnabled = true; cfg.SysStyle = "bars";
            cfg.PlayerEnabled = true; cfg.PlayerStyle = "vinyl";
            cfg.FxEffect = "sparks"; cfg.FxDensity = 0.55; cfg.FxVhsEnabled = true; cfg.FxVhsStrength = 0.35;
            cfg.VisEnabled = true; cfg.VisMode = "ring"; cfg.VisColorMode = "rainbow";
        }),
        new PresetItem("Sakura Minimal", "Cherry delicado + Pétalas Sakura + Relógio Vertical", "#FF6B7A", cfg =>
        {
            cfg.ThemeName = "Cherry"; cfg.SurfaceStyle = "glass";
            cfg.ClockEnabled = true; cfg.ClockStyle = "vertical"; cfg.ClockScale = 1.0;
            cfg.WeatherEnabled = true; cfg.WeatherStyle = "minimal";
            cfg.NotesEnabled = true; cfg.CalendarEnabled = false;
            cfg.FxEffect = "sakura"; cfg.FxDensity = 0.5; cfg.FxVhsEnabled = false; cfg.FxGlitchEnabled = false;
            cfg.VisEnabled = false;
        }),
        new PresetItem("Carbon Studio", "Preto fosco + Âmbar + Pasta do Desktop + Monitor completo", "#FFB454", cfg =>
        {
            cfg.ThemeName = "Carbon"; cfg.SurfaceStyle = "solid";
            cfg.ClockEnabled = true; cfg.ClockStyle = "grand"; cfg.ClockScale = 1.0;
            cfg.SysEnabled = true; cfg.SysStyle = "card";
            cfg.FolderEnabled = true; cfg.NotesEnabled = true; cfg.CalendarEnabled = true;
            cfg.FxEffect = "none"; cfg.FxVhsEnabled = false; cfg.FxGlitchEnabled = false;
            cfg.VisEnabled = true; cfg.VisMode = "mirror"; cfg.VisColorMode = "theme";
        }),
    };
}

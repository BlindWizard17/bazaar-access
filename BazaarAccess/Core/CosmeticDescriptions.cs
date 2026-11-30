using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace BazaarAccess.Core;

/// <summary>
/// How each cosmetic looks (hero skins, boards, carpets, card backs, banks, stashes, albums), written by hand from the
/// game's own store pictures: descriptions/cosmetics.&lt;language&gt;.tsv, one line per cosmetic,
/// &lt;collection item id&gt; TAB &lt;name&gt; TAB &lt;short&gt; TAB &lt;full&gt;. The files ship inside the DLL; a file of the same name
/// in BazaarAccess-lang overrides it line by line. A language with no file of its own falls back to English.
/// </summary>
public static class CosmeticDescriptions
{
    private const string ResourcePrefix = "BazaarAccess.Descriptions.cosmetics.";
    private const string FallbackLanguage = "en-US";

    private static Dictionary<string, Entry> _entries;
    // Name -> entry, for the default cosmetics the game gives its own ids (the default "The Grand" board is not the
    // store's); a name shared by two cosmetics (two "Clamshell Cache") is ambiguous and left out.
    private static Dictionary<string, Entry> _byName;
    private static HashSet<string> _ambiguousNames;
    private static string _loadedLanguage;

    private class Entry
    {
        public string Short;
        public string Full;
    }

    /// <summary>The one-sentence look, or null when the cosmetic has none.</summary>
    public static string Short(string collectionItemId, string name = null) => Get(collectionItemId, name)?.Short;

    /// <summary>The full description, or null when the cosmetic has none.</summary>
    public static string Full(string collectionItemId, string name = null) => Get(collectionItemId, name)?.Full;

    private static Entry Get(string id, string name)
    {
        EnsureLoaded();
        if (!string.IsNullOrEmpty(id) && _entries.TryGetValue(Normalize(id), out var entry)) return entry;
        if (!string.IsNullOrEmpty(name) && _byName.TryGetValue(NormalizeName(name), out var named)) return named;
        return null;
    }

    private static string NormalizeName(string name) => name.Trim().ToLowerInvariant();

    // The game writes ids with or without hyphens depending on where they come from.
    private static string Normalize(string id) => id.Replace("-", "").ToLowerInvariant();

    private static void EnsureLoaded()
    {
        string language = Loc.CurrentLanguage;
        if (_entries != null && _loadedLanguage == language) return;

        _entries = new Dictionary<string, Entry>();
        _byName = new Dictionary<string, Entry>();
        _ambiguousNames = new HashSet<string>();
        _loadedLanguage = language;

        // English first, so a partial translation still describes everything.
        Load(ReadEmbedded(FallbackLanguage));
        Load(ReadFromDisk(FallbackLanguage));
        if (language != FallbackLanguage)
        {
            Load(ReadEmbedded(language));
            Load(ReadFromDisk(language));
        }
        Plugin.Logger.LogInfo($"Cosmetic descriptions: {_entries.Count} loaded ({language})");
    }

    private static void Load(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Length == 0 || line.StartsWith("#")) continue;
            var fields = line.Split('\t');
            if (fields.Length < 4) continue;
            var entry = new Entry { Short = fields[2].Trim(), Full = fields[3].Trim() };
            string id = Normalize(fields[0]);
            bool replacing = _entries.ContainsKey(id); // a translation or an override of a line already read
            _entries[id] = entry;

            string name = NormalizeName(fields[1]);
            if (name.Length == 0 || _ambiguousNames.Contains(name)) continue;
            if (_byName.ContainsKey(name) && !replacing)
            {
                _byName.Remove(name);
                _ambiguousNames.Add(name);
            }
            else
            {
                _byName[name] = entry;
            }
        }
    }

    private static string ReadEmbedded(string language)
    {
        try
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourcePrefix + language + ".tsv"))
            {
                if (stream == null) return null;
                using (var reader = new StreamReader(stream))
                    return reader.ReadToEnd();
            }
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogWarning($"Could not read embedded cosmetic descriptions for {language}: {ex.Message}");
            return null;
        }
    }

    private static string ReadFromDisk(string language)
    {
        try
        {
            string folder = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "", "BazaarAccess-lang");
            string path = Path.Combine(folder, "cosmetics." + language + ".tsv");
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogWarning($"Could not read cosmetic descriptions from disk for {language}: {ex.Message}");
            return null;
        }
    }
}

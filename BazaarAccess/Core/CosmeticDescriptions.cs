using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace BazaarAccess.Core;

/// <summary>
/// How each cosmetic looks (hero skins, boards, carpets, card backs, banks, stashes, albums), written by hand from the
/// game's own store pictures: descriptions/cosmetics.&lt;language&gt;.tsv, keyed by collection item id, with the
/// collection type as a fifth column so a name is only matched within its own kind (a default album and a board are
/// both called "The Grand").
/// </summary>
public static class CosmeticDescriptions
{
    private static readonly DescriptionTable Table = new DescriptionTable("cosmetics");

    /// <summary>The one-sentence look, or null when the cosmetic has none.</summary>
    public static string Short(string collectionItemId, string name = null, string collectionType = null)
        => Table.Short(collectionItemId, name, collectionType);

    /// <summary>The full description, or null when the cosmetic has none.</summary>
    public static string Full(string collectionItemId, string name = null, string collectionType = null)
        => Table.Full(collectionItemId, name, collectionType);
}

/// <summary>
/// How each merchant and event host looks, written by hand from the game's own portraits:
/// descriptions/encounters.&lt;language&gt;.tsv, keyed by the encounter card's art key, so every version of a merchant
/// that shares a picture shares its description.
/// </summary>
public static class EncounterDescriptions
{
    private static readonly DescriptionTable Table = new DescriptionTable("encounters");

    public static string Short(string artKey, string name = null) => Table.Short(artKey, name);

    public static string Full(string artKey, string name = null) => Table.Full(artKey, name);
}

/// <summary>
/// One descriptions file: descriptions/&lt;stem&gt;.&lt;language&gt;.tsv, one line per thing described,
/// &lt;key&gt; TAB &lt;name&gt; TAB &lt;short&gt; TAB &lt;full&gt; [TAB &lt;kind&gt;]. The files ship inside the DLL; a file of the same name in
/// BazaarAccess-lang overrides it line by line. A language with no file of its own falls back to English.
/// </summary>
public class DescriptionTable
{
    private const string FallbackLanguage = "en-US";

    private readonly string _stem;
    private Dictionary<string, Entry> _entries;
    // Name -> entry, for things the game gives an id we don't know (the default "The Grand" board is not the store's);
    // a name shared by two entries (two "Clamshell Cache") is ambiguous and left out.
    private Dictionary<string, Entry> _byName;
    private HashSet<string> _ambiguousNames;
    private string _loadedLanguage;

    private class Entry
    {
        public string Short;
        public string Full;
    }

    public DescriptionTable(string stem)
    {
        _stem = stem;
    }

    /// <summary>The one-sentence look, or null when there is none.</summary>
    public string Short(string key, string name = null, string kind = null) => Get(key, name, kind)?.Short;

    /// <summary>The full description, or null when there is none.</summary>
    public string Full(string key, string name = null, string kind = null) => Get(key, name, kind)?.Full;

    private Entry Get(string key, string name, string kind)
    {
        EnsureLoaded();
        if (!string.IsNullOrEmpty(key) && _entries.TryGetValue(Normalize(key), out var entry)) return entry;
        if (!string.IsNullOrEmpty(name) && _byName.TryGetValue(NameKey(kind, name), out var named)) return named;
        return null;
    }

    // A name is only matched within its kind (the fifth column; files without one share a single kind).
    private static string NameKey(string kind, string name) => (kind ?? "").ToLowerInvariant() + "|" + name.Trim().ToLowerInvariant();

    // The game writes ids with or without hyphens depending on where they come from.
    private static string Normalize(string key) => key.Replace("-", "").ToLowerInvariant();

    private void EnsureLoaded()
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
        Plugin.Logger.LogInfo($"Descriptions ({_stem}): {_entries.Count} loaded ({language})");
    }

    private void Load(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Length == 0 || line.StartsWith("#")) continue;
            var fields = line.Split('\t');
            if (fields.Length < 4) continue;
            var entry = new Entry { Short = fields[2].Trim(), Full = fields[3].Trim() };
            string key = Normalize(fields[0]);
            bool replacing = _entries.ContainsKey(key); // a translation or an override of a line already read
            _entries[key] = entry;

            if (fields[1].Trim().Length == 0) continue;
            string name = NameKey(fields.Length > 4 ? fields[4].Trim() : null, fields[1]);
            if (_ambiguousNames.Contains(name)) continue;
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

    private string ReadEmbedded(string language)
    {
        try
        {
            string resource = $"BazaarAccess.Descriptions.{_stem}.{language}.tsv";
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
            {
                if (stream == null) return null;
                using (var reader = new StreamReader(stream))
                    return reader.ReadToEnd();
            }
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogWarning($"Could not read embedded {_stem} descriptions for {language}: {ex.Message}");
            return null;
        }
    }

    private string ReadFromDisk(string language)
    {
        try
        {
            string folder = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "", "BazaarAccess-lang");
            string path = Path.Combine(folder, $"{_stem}.{language}.tsv");
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogWarning($"Could not read {_stem} descriptions from disk for {language}: {ex.Message}");
            return null;
        }
    }
}

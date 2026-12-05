using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace Lair;

// The real save file (Box 13). SessionProgress is what he keeps —
// every purchase, his souls, his experience, his levels and trait
// points. Bones are never written: the Pile does not survive a
// fall, and it does not survive closing the game either. The file
// lives in the game's user folder (user://), which is the app's
// own sandbox on desktop and Android alike.
//
// The run controller only loads and saves when the game scene is
// the one actually running (not when a test scene hosts it), so
// the acceptance suites never see each other's saves.
public static class SaveStore
{
    private const string DefaultPath = "user://lair_save.json";

    // Test seam: point the store at a throwaway file.
    public static string? SavePathOverride { get; set; }

    private static bool _loaded;

    public static string SavePath => SavePathOverride ?? DefaultPath;

    private sealed class SaveData
    {
        public int Version { get; set; } = 1;
        public Dictionary<string, int> Purchases { get; set; } = new();
        public bool HasEconomy { get; set; }
        public int Souls { get; set; }
        public int Experience { get; set; }
        public int Level { get; set; }
        public int TraitPoints { get; set; }
    }

    public static void LoadIfNeeded()
    {
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        string path = SavePath;
        if (!FileAccess.FileExists(path))
        {
            return;
        }

        try
        {
            using FileAccess file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
            string json = file.GetAsText();
            SaveData? data = JsonSerializer.Deserialize<SaveData>(json);
            if (data is not null)
            {
                SessionProgress.Import(data.Purchases, data.HasEconomy, data.Souls,
                    data.Experience, data.Level, data.TraitPoints);
            }
        }
        catch (Exception exception)
        {
            // A damaged save must never stop the game from starting;
            // he wakes with what the session still holds.
            GD.PushWarning($"Save file could not be read ({exception.Message}); starting from session progress.");
        }
    }

    public static void SaveNow()
    {
        SaveData data = new()
        {
            Purchases = new Dictionary<string, int>(SessionProgress.Purchases),
            HasEconomy = SessionProgress.HasEconomySnapshot,
            Souls = SessionProgress.Souls,
            Experience = SessionProgress.Experience,
            Level = SessionProgress.Level,
            TraitPoints = SessionProgress.TraitPoints
        };
        string json = JsonSerializer.Serialize(data);
        using FileAccess file = FileAccess.Open(SavePath, FileAccess.ModeFlags.Write);
        file.StoreString(json);
    }

    // Test seam: forget that a load already happened this process.
    public static void ResetLoadState() => _loaded = false;
}

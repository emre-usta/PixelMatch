// AUDIT P1: dokular icin yalnizca Android platform override'i (Max Size kurala gore, ASTC 6x6).
// Default / iOS / diger platform bloklarina, Mip Maps ve Filter Mode'a dokunmaz.
// Tam ekran arka planlar bilincli olarak listede yok.
// Once "Dry run" ile kontrol edin, sonra "Uygula".
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class CardTextureAndroidOverride
{
    const string Log = "[CardTextureAndroidOverride]";

    sealed class Rule
    {
        public string Name;
        public int MaxSize;
        public string[] Folders = new string[0];
        public string[] Files = new string[0];
    }

    static readonly Rule[] Rules =
    {
        // Kart yuzleri ve arkaliklari: ekranda en fazla ~450x616 px (4x4, QHD/tablet).
        new Rule
        {
            Name = "Kartlar",
            MaxSize = 512,
            Folders = new[] { "Assets/Art/Sprites/StagingCards" },
            Files = new[]
            {
                "Assets/Art/Sprites/UI/card_timethief.png",
                "Assets/Art/Sprites/UI/CardBackThief.png",
            },
        },
        // LevelSelect zorluk onizlemeleri (previewSprite) + Lock: Img_Art 400x220 canvas birimi.
        new Rule
        {
            Name = "LevelCards",
            MaxSize = 512,
            Folders = new[] { "Assets/Art/Sprites/LevelCards" },
        },
        // TutorialManager.tutorialSprites: Img_TutorialIcon 600x340 canvas birimi (tablette ~974 px).
        new Rule
        {
            Name = "Tutorial",
            MaxSize = 1024,
            Files = new[]
            {
                "Assets/Art/Sprites/UI/KartCevirme.png",
                "Assets/Art/Sprites/UI/Eslestirme.png",
                "Assets/Art/Sprites/UI/Combo 1.png",
                "Assets/Art/Sprites/UI/PowerUp (2).png",
                "Assets/Art/Sprites/UI/TimeThief.png",
                "Assets/Art/Sprites/UI/Stars (2).png",
                "Assets/Art/Sprites/UI/MoveSelect.png",
                "Assets/Art/Sprites/UI/Start (2).png",
            },
        },
        // Level1 ikonlari: Thief (Img_ThiefIcon ~340 canvas birimi),
        // Freeze/Hint/Peek (WinPanel odul ikonlari, 80x80 canvas birimi).
        new Rule
        {
            Name = "Level1 ikonlari",
            MaxSize = 512,
            Files = new[]
            {
                "Assets/Art/Sprites/UI/Freeze.png",
                "Assets/Art/Sprites/UI/Hint.png",
                "Assets/Art/Sprites/UI/Peek.png",
                "Assets/Art/Sprites/UI/Thief.png",
            },
        },
    };

    [MenuItem("Tools/PixelMatch/Kart Android override - Dry run")]
    static void Dry() => Apply(false);

    [MenuItem("Tools/PixelMatch/Kart Android override - Uygula")]
    static void Run() => Apply(true);

    static List<string> Collect(Rule rule)
    {
        var paths = new List<string>();
        if (rule.Folders.Length > 0)
            paths.AddRange(AssetDatabase.FindAssets("t:Texture2D", rule.Folders).Select(AssetDatabase.GUIDToAssetPath));
        paths.AddRange(rule.Files);
        return paths.Distinct().ToList();
    }

    static void Apply(bool write)
    {
        // Ayni dosya iki kurala girerse ilk kural gecerli olur ve uyari verilir.
        var owner = new Dictionary<string, Rule>();
        var plan = new List<(Rule rule, string path)>();
        foreach (var rule in Rules)
        {
            foreach (var p in Collect(rule))
            {
                if (owner.TryGetValue(p, out var prev))
                {
                    Debug.LogWarning($"{Log} ! '{p}' hem '{prev.Name}' hem '{rule.Name}' kuralinda; '{prev.Name}' gecerli.");
                    continue;
                }
                owner[p] = rule;
                plan.Add((rule, p));
            }
        }

        var stats = Rules.ToDictionary(r => r, r => new int[4]); // 0: degisecek/degisti, 1: ayni, 2: atlandi, 3: toplam

        if (write) AssetDatabase.StartAssetEditing();
        try
        {
            foreach (var (rule, p) in plan)
            {
                var s = stats[rule];
                s[3]++;

                if (!(AssetImporter.GetAtPath(p) is TextureImporter ti))
                {
                    Debug.LogWarning($"{Log} ! [{rule.Name}] TextureImporter yok, atlandi: {p}");
                    s[2]++;
                    continue;
                }

                var ps = ti.GetPlatformTextureSettings("Android");
                bool ok = ps.overridden && ps.maxTextureSize == rule.MaxSize && ps.format == TextureImporterFormat.ASTC_6x6;
                Debug.Log($"{Log} {(ok ? "=" : "→")} [{rule.Name}] {p} (ov={ps.overridden}, max={ps.maxTextureSize}, fmt={ps.format}) hedef={rule.MaxSize}");

                if (ok) { s[1]++; continue; }
                s[0]++;
                if (!write) continue;

                ps.overridden = true;
                ps.maxTextureSize = rule.MaxSize;
                ps.format = TextureImporterFormat.ASTC_6x6;
                ps.compressionQuality = 50;
                ps.resizeAlgorithm = TextureResizeAlgorithm.Mitchell;
                ti.SetPlatformTextureSettings(ps);
                ti.SaveAndReimport();
            }
        }
        finally
        {
            if (write) AssetDatabase.StopAssetEditing();
        }

        string verb = write ? "degisti" : "degisecek";
        foreach (var rule in Rules)
        {
            var s = stats[rule];
            Debug.Log($"{Log} Ozet [{rule.Name}, {rule.MaxSize}]: {s[0]} {verb} (→), {s[1]} zaten uygun (=), {s[2]} atlandi, toplam {s[3]}");
        }
        int tot = stats.Values.Sum(v => v[3]), chg = stats.Values.Sum(v => v[0]), same = stats.Values.Sum(v => v[1]), skip = stats.Values.Sum(v => v[2]);
        Debug.Log($"{Log} {(write ? "Bitti" : "Dry run")}: {chg} {verb} (→), {same} zaten uygun (=), {skip} atlandi (toplam {tot})");
    }
}

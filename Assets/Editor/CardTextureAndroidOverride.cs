// AUDIT P1: kart dokulari icin yalnizca Android platform override'i (Max Size 512, ASTC 6x6).
// Default / iOS / diger platform bloklarina, Mip Maps ve Filter Mode'a dokunmaz.
// Once "Dry run" ile kontrol edin, sonra "Uygula".
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class CardTextureAndroidOverride
{
    const string Root = "Assets/Art/Sprites/StagingCards";
    const int MaxSize = 512;

    static readonly string[] Extra =
    {
        "Assets/Art/Sprites/UI/card_timethief.png",
        "Assets/Art/Sprites/UI/CardBackThief.png",
    };

    [MenuItem("Tools/PixelMatch/Kart Android override - Dry run")]
    static void Dry() => Apply(false);

    [MenuItem("Tools/PixelMatch/Kart Android override - Uygula")]
    static void Run() => Apply(true);

    static void Apply(bool write)
    {
        var paths = AssetDatabase.FindAssets("t:Texture2D", new[] { Root })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Concat(Extra)
            .Distinct()
            .ToList();

        int changed = 0, same = 0, pending = 0, skipped = 0;

        if (write) AssetDatabase.StartAssetEditing();
        try
        {
            foreach (var p in paths)
            {
                if (!(AssetImporter.GetAtPath(p) is TextureImporter ti))
                {
                    Debug.LogWarning($"[CardTextureAndroidOverride] ! TextureImporter yok, atlandi: {p}");
                    skipped++;
                    continue;
                }

                var s = ti.GetPlatformTextureSettings("Android");
                bool ok = s.overridden && s.maxTextureSize == MaxSize && s.format == TextureImporterFormat.ASTC_6x6;
                Debug.Log($"[CardTextureAndroidOverride] {(ok ? "=" : "→")} {p} (ov={s.overridden}, max={s.maxTextureSize}, fmt={s.format})");

                if (ok) { same++; continue; }
                if (!write) { pending++; continue; }

                s.overridden = true;
                s.maxTextureSize = MaxSize;
                s.format = TextureImporterFormat.ASTC_6x6;
                s.compressionQuality = 50;
                s.resizeAlgorithm = TextureResizeAlgorithm.Mitchell;
                ti.SetPlatformTextureSettings(s);
                ti.SaveAndReimport();
                changed++;
            }
        }
        finally
        {
            if (write) AssetDatabase.StopAssetEditing();
        }

        Debug.Log(write
            ? $"[CardTextureAndroidOverride] Bitti: {changed} degisti, {same} zaten uygun, {skipped} atlandi (toplam {paths.Count})"
            : $"[CardTextureAndroidOverride] Dry run: {pending} degisecek (→), {same} zaten uygun (=), {skipped} atlandi (toplam {paths.Count})");
    }
}

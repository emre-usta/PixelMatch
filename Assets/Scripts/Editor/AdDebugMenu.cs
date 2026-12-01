#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

// Yalnızca editör: reklam akışlarını gerçek reklam olmadan test etmek için menü komutları.
public static class AdDebugMenu
{
    [MenuItem("PixelMatch/Debug Ads/Next rewarded: close without reward")]
    private static void NextRewardedCloseWithoutReward()
    {
        // SessionState, Play moduna girerken yapılan domain reload'dan etkilenmez.
        SessionState.SetBool(AdManager.DebugRewardedNoRewardKey, true);
        Debug.Log("[AdDebugMenu] Bir sonraki ShowRewarded çağrısı 'ödülsüz kapandı' olarak simüle edilecek (tek seferlik).");
    }

    [MenuItem("PixelMatch/Debug Ads/Reset UMP consent")]
    private static void ResetUmpConsent()
    {
        if (!EditorApplication.isPlaying)
        {
            Debug.LogWarning("[AdDebugMenu] UMP rızası yalnızca Play modunda sıfırlanabilir.");
            return;
        }

        GoogleMobileAds.Ump.Api.ConsentInformation.Reset();
        Debug.Log("[AdDebugMenu] UMP consent reset. Akışı tekrar görmek için Play modunu yeniden başlat.");
    }

    // Arka plana alınmayı taklit eder (AUDIT 1.19): Level1'de GameStateManager.OnApplicationPause(true).
    [MenuItem("PixelMatch/Debug/Simulate app pause (Level1)")]
    private static void SimulateAppPause()
    {
        if (!EditorApplication.isPlaying)
        {
            Debug.LogWarning("[AdDebugMenu] Yalnızca Play modunda kullanılabilir.");
            return;
        }

        if (GameStateManager.Instance == null)
        {
            Debug.LogWarning("[AdDebugMenu] GameStateManager yok (Level1 açık değil).");
            return;
        }

        GameStateManager.Instance.SendMessage("OnApplicationPause", true);
        Debug.Log($"[AdDebugMenu] OnApplicationPause(true) gönderildi, state={GameStateManager.Instance.CurrentState}");
    }
}
#endif

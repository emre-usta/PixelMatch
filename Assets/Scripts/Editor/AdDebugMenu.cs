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
}
#endif

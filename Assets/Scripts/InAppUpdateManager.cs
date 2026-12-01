using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

#if UNITY_ANDROID
using Google.Play.AppUpdate;
using Google.Play.Common;
#endif

// Flexible in-app update (AUDIT 0-h).
// İndirilen güncelleme ön planda oyun sırasında asla yüklenmez:
//  - Bu oturumda indirildiyse: uygulama arka plana alınınca CompleteUpdate (Play sessiz yükler).
//  - Önceki oturumda indirildiyse: açılışta, MainMenu sahnesinde CompleteUpdate.
public class InAppUpdateManager : MonoBehaviour
{
    public static InAppUpdateManager Instance { get; private set; }

    private const string MAIN_MENU_SCENE = "MainMenu";

#if UNITY_ANDROID
    private AppUpdateManager _appUpdateManager;
#endif

    private bool updateDownloaded = false;          // İndirme tamamlandı, yükleme bekliyor
    private bool completeOnNextMainMenu = false;    // Önceki oturumdan indirilmiş; MainMenu'de tamamlanacak
    private bool completeRequested = false;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    private void Start()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        StartCoroutine(CheckForUpdate());
#else
        Debug.Log("[InAppUpdate] Skipped in Editor.");
#endif
    }

    private void OnDestroy()
    {
        if (Instance == this)
            SceneManager.sceneLoaded -= OnSceneLoaded;
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    // Uygulama arka plana alınırken indirilmiş güncelleme tamamlanır (Google: arka planda sessiz yüklenir).
    private void OnApplicationPause(bool paused)
    {
        if (Instance != this) return;
        if (!paused || !updateDownloaded || completeRequested) return;

        Debug.Log("[InAppUpdate] app going to background with downloaded update");
        CompleteUpdateNow("background");
    }
#endif

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (!completeOnNextMainMenu || scene.name != MAIN_MENU_SCENE) return;

        SceneManager.sceneLoaded -= OnSceneLoaded;
        completeOnNextMainMenu = false;
        CompleteUpdateNow("MainMenu loaded (downloaded in previous session)");
    }

    // ─── GÜNCELLEME KONTROL ───────────────────────────────────────

#if UNITY_ANDROID
    private IEnumerator CheckForUpdate()
    {
        try
        {
            using (var launcher = new AndroidJavaClass("androidx.activity.result.ActivityResultLauncher")) { }
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("[InAppUpdate] androidx.activity bulunamadı, güncelleme kontrolü atlandı: " + e.Message);
            yield break;
        }

        _appUpdateManager = new AppUpdateManager();

        Debug.Log("[InAppUpdate] update info requested");
        PlayAsyncOperation<AppUpdateInfo, AppUpdateErrorCode> appUpdateInfoOperation =
            _appUpdateManager.GetAppUpdateInfo();

        yield return appUpdateInfoOperation;

        if (appUpdateInfoOperation.Error != AppUpdateErrorCode.NoError)
        {
            Debug.LogWarning($"[InAppUpdate] update info request failed: {appUpdateInfoOperation.Error}");
            yield break;
        }

        AppUpdateInfo appUpdateInfo = appUpdateInfoOperation.GetResult();

        Debug.Log($"[InAppUpdate] availability={appUpdateInfo.UpdateAvailability}, status={appUpdateInfo.AppUpdateStatus}");

        // Önceki oturumda indirilmiş, yüklenmeyi bekleyen güncelleme: onay diyaloğu tekrar açılmaz.
        if (appUpdateInfo.AppUpdateStatus == AppUpdateStatus.Downloaded)
        {
            updateDownloaded = true;
            Debug.Log("[InAppUpdate] update downloaded in previous session");

            if (SceneManager.GetActiveScene().name == MAIN_MENU_SCENE)
            {
                CompleteUpdateNow("startup in MainMenu (downloaded in previous session)");
            }
            else
            {
                // Bilgi geldiğinde oyuncu MainMenu'den çıkmışsa: ön planda oyun sırasında yükleme yapılmaz.
                Debug.Log("[InAppUpdate] not in MainMenu, will complete on next MainMenu load or background");
                completeOnNextMainMenu = true;
                SceneManager.sceneLoaded -= OnSceneLoaded;
                SceneManager.sceneLoaded += OnSceneLoaded;
            }
            yield break;
        }

        if (appUpdateInfo.UpdateAvailability == UpdateAvailability.UpdateAvailable)
        {
            Debug.Log("[InAppUpdate] update available, launching flexible update");
            StartCoroutine(StartFlexibleUpdate(appUpdateInfo));
        }
        else
        {
            Debug.Log("[InAppUpdate] no update available");
        }
    }

    // ─── FLEXIBLE UPDATE ──────────────────────────────────────────

    private IEnumerator StartFlexibleUpdate(AppUpdateInfo appUpdateInfo)
    {
        var startUpdateRequest = _appUpdateManager.StartUpdate(
            appUpdateInfo,
            AppUpdateOptions.FlexibleAppUpdateOptions()
        );

        // İstek; indirme bitince, kullanıcı reddedince ya da hata olunca tamamlanır.
        yield return startUpdateRequest;

        if (startUpdateRequest.Error != AppUpdateErrorCode.NoError)
        {
            Debug.LogWarning($"[InAppUpdate] start update failed: {startUpdateRequest.Error} (status={startUpdateRequest.Status})");
            yield break;
        }

        switch (startUpdateRequest.Status)
        {
            case AppUpdateStatus.Downloaded:
                updateDownloaded = true;
                Debug.Log("[InAppUpdate] update downloaded, will complete when app goes to background or on next launch in MainMenu");
                break;

            case AppUpdateStatus.Canceled:
                Debug.Log("[InAppUpdate] update canceled by user");
                break;

            case AppUpdateStatus.Failed:
                Debug.LogWarning("[InAppUpdate] update failed");
                break;

            default:
                Debug.Log($"[InAppUpdate] update request finished with status={startUpdateRequest.Status}");
                break;
        }
    }
#endif

    // ─── TAMAMLAMA ────────────────────────────────────────────────

    private void CompleteUpdateNow(string reason)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (completeRequested || _appUpdateManager == null) return;
        completeRequested = true;

        Debug.Log($"[InAppUpdate] complete update requested ({reason})");
        StartCoroutine(CompleteUpdateRoutine());
#endif
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    private IEnumerator CompleteUpdateRoutine()
    {
        var completeOperation = _appUpdateManager.CompleteUpdate();
        yield return completeOperation;

        // Başarılı olursa uygulama yeniden başlatılır ve buraya gelinmez.
        Debug.LogWarning($"[InAppUpdate] complete update returned: {completeOperation.Error}");
        completeRequested = false;
    }
#endif
}

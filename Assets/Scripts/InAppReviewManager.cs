using System.Collections;
using UnityEngine;
using Google.Play.Review;

// In-app review (AUDIT 0-h): story galibiyet sayısı >= 5 VE bu galibiyet 3 yıldız ise, kazanma panelinde
// 1,5 sn sonra, reklam gösterilmiyorken. Akış verisi gösterimden hemen önce alınır.
// Tek başarılı denemeden sonra bir daha denenmez (review_shown).
public class InAppReviewManager : MonoBehaviour
{
    public static InAppReviewManager Instance { get; private set; }

    private ReviewManager _reviewManager;

    private const string KEY_LEVELS_COMPLETED = "review_levels_completed";
    private const string KEY_REVIEW_SHOWN = "review_shown";
    private const int LEVELS_BEFORE_REVIEW = 5;
    private const int REQUIRED_STARS = 3;
    private const float LAUNCH_DELAY = 1.5f;

    private bool reviewAttemptRunning = false;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    // ─── LEVEL TAMAMLANDI ─────────────────────────────────────────

    public void OnLevelCompleted(int stars)
    {
        // Free Mode ve Daily Challenge'da tetikleme
        if (GameSession.IsSource(SessionSource.FreeMode)) return;
        if (GameSession.IsSource(SessionSource.DailyChallenge)) return;

        // Daha önce gösterildiyse tekrar gösterme
        if (PlayerPrefs.GetInt(KEY_REVIEW_SHOWN, 0) == 1) return;

        int levelsCompleted = PlayerPrefs.GetInt(KEY_LEVELS_COMPLETED, 0) + 1;
        PlayerPrefs.SetInt(KEY_LEVELS_COMPLETED, levelsCompleted);
        PlayerPrefs.Save();

        Debug.Log($"[InAppReview] levels completed: {levelsCompleted}, stars: {stars}");

        if (levelsCompleted >= LEVELS_BEFORE_REVIEW && stars == REQUIRED_STARS && !reviewAttemptRunning)
            StartCoroutine(LaunchReviewWhenSafe());
    }

    // ─── GÖSTERİM ─────────────────────────────────────────────────

    // Kazanma paneli açıkken (state Win) ve tam ekran reklam yokken mi?
    private static bool IsSafeMoment()
    {
        if (GameStateManager.Instance == null) return false;
        if (GameStateManager.Instance.CurrentState != GameState.Win) return false;
        if (AdManager.Instance != null && AdManager.Instance.IsShowingFullScreenAd) return false;
        return true;
    }

    private IEnumerator LaunchReviewWhenSafe()
    {
        reviewAttemptRunning = true;

        yield return new WaitForSecondsRealtime(LAUNCH_DELAY);

        if (!IsSafeMoment())
        {
            Debug.Log("[InAppReview] not a safe moment (scene changed or ad showing), will retry on a later win");
            reviewAttemptRunning = false;
            yield break;
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        if (_reviewManager == null)
            _reviewManager = new ReviewManager();

        // Akış verisi gösterimden hemen önce alınır (sınırlı süre geçerli).
        var requestFlowOperation = _reviewManager.RequestReviewFlow();
        yield return requestFlowOperation;

        if (requestFlowOperation.Error != ReviewErrorCode.NoError)
        {
            Debug.LogWarning($"[InAppReview] review flow request failed: {requestFlowOperation.Error}");
            reviewAttemptRunning = false;
            yield break;
        }

        // İstek sürerken oyuncu panelden çıkmış olabilir.
        if (!IsSafeMoment())
        {
            Debug.Log("[InAppReview] moment passed while requesting flow, will retry on a later win");
            reviewAttemptRunning = false;
            yield break;
        }

        PlayReviewInfo playReviewInfo = requestFlowOperation.GetResult();
        var launchFlowOperation = _reviewManager.LaunchReviewFlow(playReviewInfo);
        yield return launchFlowOperation;

        if (launchFlowOperation.Error != ReviewErrorCode.NoError)
        {
            Debug.LogWarning($"[InAppReview] launch failed: {launchFlowOperation.Error}");
            reviewAttemptRunning = false;
            yield break;
        }

        // Gösterildi olarak işaretle
        PlayerPrefs.SetInt(KEY_REVIEW_SHOWN, 1);
        PlayerPrefs.Save();
        Debug.Log("[InAppReview] review flow completed");
#else
        Debug.Log("[InAppReview] skipped in Editor (would launch review flow now)");
#endif

        reviewAttemptRunning = false;
    }

    // ─── DEBUG ────────────────────────────────────────────────────
    [ContextMenu("Reset Review State")]
    public void ResetReviewState()
    {
        PlayerPrefs.DeleteKey(KEY_LEVELS_COMPLETED);
        PlayerPrefs.DeleteKey(KEY_REVIEW_SHOWN);
        PlayerPrefs.Save();
        Debug.Log("[InAppReview] Review state reset.");
    }
}

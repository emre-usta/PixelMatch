using UnityEngine;
using GoogleMobileAds.Api;
using GoogleMobileAds.Common;
using GoogleMobileAds.Ump.Api;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;

public class AdManager : MonoBehaviour
{
    public static AdManager Instance { get; private set; }

#if UNITY_ANDROID
  #if UNITY_EDITOR || DEVELOPMENT_BUILD
    // Google'ın herkese açık Android test reklam birimleri (yalnızca editör / development build).
    private const string REWARDED_ID = "ca-app-pub-3940256099942544/5224354917";
    private const string INTERSTITIAL_ID = "ca-app-pub-3940256099942544/1033173712";
    private const string REWARDED_INTERSTITIAL_ID = "ca-app-pub-3940256099942544/5354046379";
  #else
    private const string REWARDED_ID = "ca-app-pub-6613024242187744/7789293047";
    private const string INTERSTITIAL_ID = "ca-app-pub-6613024242187744/2545089668";
    private const string REWARDED_INTERSTITIAL_ID = "ca-app-pub-6613024242187744/8771707777";
  #endif
#else
    private const string REWARDED_ID              = "unused";
    private const string INTERSTITIAL_ID          = "unused";
    private const string REWARDED_INTERSTITIAL_ID = "unused";
#endif

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    // Test cihazı ID'leri (AdMob TestDeviceIds ve UMP TestDeviceHashedIds için ortak liste).
    // Cihaz ID'si, logcat'te UMP'nin yazdığı "addTestDeviceHashedId(...)" satırından alınır.
    private static readonly List<string> TEST_DEVICE_IDS = new List<string>
    {
        "F1D85DFFB8274A043BD81E04E9FD25F6",
    };
#endif

#if DEVELOPMENT_BUILD
    // true: UMP rıza akışı cihaz AB'deymiş (EEA) gibi test edilir. Yalnızca development build'de derlenir.
    private static readonly bool DEBUG_FORCE_EEA = false;
    // true: uygulama açılışında (Update'ten önce) kaydedilmiş UMP rızası sıfırlanır. Yalnızca development build.
    private static readonly bool DEBUG_RESET_CONSENT_ON_START = false;
#endif

    private RewardedAd rewardedAd;
    private InterstitialAd interstitialAd;
    private RewardedInterstitialAd rewardedInterstitialAd;
    private bool isInitialized = false;

    // ─── INTERSTITIAL SIKILIK ─────────────────────────────────────
    private const string KEY_LEVEL_COUNT = "ad_level_count";
    private const int INTERSTITIAL_EVERY = 3;
    private const float MIN_INTERSTITIAL_INTERVAL = 180f;
    private float lastInterstitialTime = -999f;

    // ─── REWARDED INTERSTITIAL SIKILIK ────────────────────────────
    private const string KEY_LAST_REWARDED_INT = "last_rewarded_int_time";
    private const int REWARDED_INT_EVERY = 3;
    private const float MIN_REWARDED_INT_INTERVAL = 180f;

    // ─── GÖSTERİM DURUMU ──────────────────────────────────────────
    // Gösterim başladıktan sonra SDK'dan hiç sonuç gelmezse bu süre sonunda gösterim bitmiş sayılır.
    private const float AD_RESULT_TIMEOUT = 90f;
    // Reklam ödülsüz kapandıysa, geç gelebilecek ödül callback'i için en fazla bu kadar beklenir.
    private const float LATE_REWARD_GRACE = 1f;

    private bool isShowingRewarded = false;
    private bool isShowingInterstitial = false;
    private bool isShowingRewardedInterstitial = false;

    // Tam ekran reklam gösteriliyor (Show() öncesinden kapanış/geç ödül beklemesi sonuna kadar).
    // Reklam açılırken gelen uygulama pause/focus olayları oyunu otomatik duraklatmamalı (AUDIT 1.19).
    public bool IsShowingFullScreenAd =>
        isShowingRewarded || isShowingInterstitial || isShowingRewardedInterstitial;

    public bool IsRewardedReady => rewardedAd != null && rewardedAd.CanShowAd();
    public bool IsInterstitialReady => interstitialAd != null && interstitialAd.CanShowAd();
    public bool IsRewardedInterstitialReady => rewardedInterstitialAd != null && rewardedInterstitialAd.CanShowAd();

    // ─── YÜKLEME DURUMU ───────────────────────────────────────────

    public enum AdFormat { Rewarded, Interstitial, RewardedInterstitial }

    private class AdLoadState
    {
        public bool isLoading;
        public int failedAttempts;
        public Coroutine retryRoutine;
    }

    // Başarısız yüklemeden sonra bekleme süreleri (sn); son değer üst sınırdır.
    private static readonly float[] LOAD_RETRY_DELAYS = { 5f, 15f, 30f, 60f, 120f };
    private const float INIT_CALLBACK_WARN_AFTER = 30f;

    private readonly AdLoadState rewardedLoad = new AdLoadState();
    private readonly AdLoadState interstitialLoad = new AdLoadState();
    private readonly AdLoadState rewardedInterstitialLoad = new AdLoadState();

    private bool adsInitialized = false;          // MobileAds.Initialize callback'i geldi
    private float initializeCalledAt = -1f;       // MobileAds.Initialize çağrıldığı an (realtime)

#if UNITY_EDITOR
    // Editör test menüsü: bir sonraki ShowRewarded "ödülsüz kapandı" yolunu simüle eder (tek seferlik).
    public const string DebugRewardedNoRewardKey = "PixelMatch.DebugAds.NextRewardedNoReward";
#endif

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);

        // UMP callback'leri Android UI thread'inden gelir; işleri Unity ana thread'ine aktarmak için.
        mainThreadContext = SynchronizationContext.Current;
        mainThreadId = Thread.CurrentThread.ManagedThreadId;
    }

    // ─── ANA THREAD ───────────────────────────────────────────────
    // MobileAdsEventExecutor.ExecuteInUpdate burada kullanılamaz: kuyruğu işleyen obje ancak
    // MobileAds.Instance oluşturulunca yaratılıyor. Unity'nin SynchronizationContext'i her zaman hazır.

    private SynchronizationContext mainThreadContext;
    private int mainThreadId;

    private void RunOnMainThread(Action action)
    {
        if (mainThreadContext == null || Thread.CurrentThread.ManagedThreadId == mainThreadId)
        {
            action();
            return;
        }

        mainThreadContext.Post(_ => action(), null);
    }

    private void Start()
    {
        initialConsentFlowStarted = true;
        RequestConsentInfoUpdate();
    }

    private void OnApplicationPause(bool paused)
    {
        if (paused) return;

        // Rıza alınamadığı için reklamlar başlatılamadıysa (ör. offline açılış) akış yeniden denenir.
        RetryConsentFlowIfNeeded();

        // Arka plandan dönüş: yüklenmemiş reklamlar için yükleme (hazır / yükleniyor / gösteriliyor ise atlanır).
        StartLoad(AdFormat.Rewarded);
        StartLoad(AdFormat.Interstitial);
        StartLoad(AdFormat.RewardedInterstitial);
    }

    // ─── UMP / GDPR ───────────────────────────────────────────────

    // AUDIT 1.21 — Google'ın önerdiği sıra: Update → (gerekirse) rıza formu → CanRequestAds ise MobileAds.Initialize.
    // Önceki oturumdan rıza varsa Update beklenmeden paralel başlatılır.

    // Rıza akışı bittiğinde (form kapandı ya da Update hata verdi) ana thread'de tetiklenir.
    public static event Action OnConsentFlowFinished;

    private const float CONSENT_RETRY_MIN_INTERVAL = 30f;
    private bool consentFlowRunning = false;
    // Android'de OnApplicationPause(false) açılışta Start'tan önce gelir; ilk akış Start'ta başlar.
    private bool initialConsentFlowStarted = false;
    private float lastConsentAttemptTime = -999f;
#if DEVELOPMENT_BUILD
    private bool consentResetDone = false;
#endif

    private void RequestConsentInfoUpdate()
    {
        // Aynı anda tek rıza akışı (iki akış formu iki kez açıyor ve GMA "dismiss callback is null" veriyor).
        if (consentFlowRunning)
        {
            Debug.Log("[AdManager] consent flow already running, skipped");
            return;
        }

        consentFlowRunning = true;
        lastConsentAttemptTime = Time.realtimeSinceStartup;

#if DEVELOPMENT_BUILD
        if (DEBUG_RESET_CONSENT_ON_START && !consentResetDone)
        {
            consentResetDone = true;
            ConsentInformation.Reset();
            Debug.Log("[AdManager] consent reset (DEBUG_RESET_CONSENT_ON_START)");
        }
#endif

        ConsentRequestParameters requestParameters = new ConsentRequestParameters();

#if DEVELOPMENT_BUILD
        if (DEBUG_FORCE_EEA)
        {
            requestParameters.ConsentDebugSettings = new ConsentDebugSettings
            {
                DebugGeography = DebugGeography.EEA,
                TestDeviceHashedIds = TEST_DEVICE_IDS
            };
        }
#endif

        Debug.Log("[AdManager] consent update requested");

        ConsentInformation.Update(requestParameters, (FormError updateError) => RunOnMainThread(() =>
        {
            if (updateError != null)
            {
                Debug.LogWarning("[AdManager] consent update fail: " + updateError.Message);
                FinishConsentFlow("update failed");
                return;
            }

            bool formRequired = ConsentInformation.ConsentStatus == ConsentStatus.Required;
            Debug.Log($"[AdManager] consent update ok, status={ConsentInformation.ConsentStatus}, " +
                      (formRequired ? "form shown" : "form not required"));

            ConsentForm.LoadAndShowConsentFormIfRequired((FormError showError) => RunOnMainThread(() =>
            {
                if (showError != null)
                    Debug.LogWarning("[AdManager] consent form error: " + showError.Message);
                else
                    Debug.Log($"[AdManager] consent form done, status={ConsentInformation.ConsentStatus}");

                FinishConsentFlow("form done");
            }));
        }));

        // Önceki oturumdan kalan rıza ile Update'i beklemeden paralel başlatma.
        InitializeIfConsentAllows("previous session");
    }

    private void FinishConsentFlow(string stage)
    {
        consentFlowRunning = false;
        InitializeIfConsentAllows(stage);
        OnConsentFlowFinished?.Invoke();
    }

    private void InitializeIfConsentAllows(string stage)
    {
        bool canRequestAds = ConsentInformation.CanRequestAds();
        Debug.Log($"[AdManager] canRequestAds={canRequestAds} ({stage})");

        if (!canRequestAds)
        {
            if (!isInitialized)
                Debug.Log($"[AdManager] initialize skipped: consent not obtained ({stage})");
            return;
        }

        Initialize();
    }

    // Reklamlar henüz başlatılamadıysa rıza akışını yeniden dener (en fazla 30 sn'de bir).
    private void RetryConsentFlowIfNeeded()
    {
        if (!initialConsentFlowStarted) return;
        if (isInitialized || consentFlowRunning) return;
        if (Time.realtimeSinceStartup - lastConsentAttemptTime < CONSENT_RETRY_MIN_INTERVAL) return;

        Debug.Log("[AdManager] consent retry");
        RequestConsentInfoUpdate();
    }

    public void ShowPrivacyOptionsForm()
    {
        ConsentForm.ShowPrivacyOptionsForm((FormError showError) =>
        {
            if (showError != null)
                Debug.LogError("Privacy form error: " + showError.Message);
        });
    }

    // ─── BAŞLATMA ─────────────────────────────────────────────────

    // Gövde her durumda Unity ana thread'inde çalışır (ana thread'den çağrılırsa gecikmesiz).
    private void Initialize() => RunOnMainThread(InitializeOnMainThread);

    private void InitializeOnMainThread()
    {
        if (isInitialized) return;
        isInitialized = true;

        Debug.Log("[AdManager] initialize started");

#if UNITY_EDITOR || DEVELOPMENT_BUILD
  #if DEVELOPMENT_BUILD
        Debug.Log(DEBUG_FORCE_EEA ? "[AdManager] TEST ADS ACTIVE (UMP debug: EEA)" : "[AdManager] TEST ADS ACTIVE");
  #else
        Debug.Log("[AdManager] TEST ADS ACTIVE");
  #endif
        MobileAds.SetRequestConfiguration(new RequestConfiguration
        {
            TestDeviceIds = TEST_DEVICE_IDS
        });
#endif

        initializeCalledAt = Time.realtimeSinceStartup;

        MobileAds.Initialize(initStatus =>
        {
            MobileAdsEventExecutor.ExecuteInUpdate(() =>
            {
                adsInitialized = true;
                Debug.Log("[AdManager] MobileAds initialized");

                LoadRewarded();
                LoadInterstitial();
                LoadRewardedInterstitial();
            });
        });
    }

    // ─── YÜKLEME ──────────────────────────────────────────────────

    // Reklam hazır değilse ve o an yükleme yoksa yüklemeyi hemen başlatır
    // (bekleyen yeniden deneme varsa iptal edilip öne alınır).
    public void RequestLoad(AdFormat format)
    {
        if (!adsInitialized)
        {
            RetryConsentFlowIfNeeded();
            LogInitDiagnostics(format);
            return;
        }

        StartLoad(format);
    }

    private void LogInitDiagnostics(AdFormat format)
    {
        if (!isInitialized)
        {
            Debug.LogWarning($"[AdManager] RequestLoad({format}): MobileAds.Initialize henüz çağrılmadı " +
                             $"(consentFlowRunning={consentFlowRunning}, canRequestAds={ConsentInformation.CanRequestAds()}, " +
                             $"status={ConsentInformation.ConsentStatus}).");
            return;
        }

        float elapsed = Time.realtimeSinceStartup - initializeCalledAt;
        if (elapsed > INIT_CALLBACK_WARN_AFTER)
            Debug.LogWarning($"[AdManager] RequestLoad({format}): MobileAds.Initialize {elapsed:0} sn önce çağrıldı, callback hâlâ gelmedi.");
    }

    private void LoadRewarded() => StartLoad(AdFormat.Rewarded);
    private void LoadInterstitial() => StartLoad(AdFormat.Interstitial);
    private void LoadRewardedInterstitial() => StartLoad(AdFormat.RewardedInterstitial);

    private AdLoadState GetLoadState(AdFormat format) => format switch
    {
        AdFormat.Rewarded => rewardedLoad,
        AdFormat.Interstitial => interstitialLoad,
        _ => rewardedInterstitialLoad
    };

    private bool IsReady(AdFormat format) => format switch
    {
        AdFormat.Rewarded => IsRewardedReady,
        AdFormat.Interstitial => IsInterstitialReady,
        _ => IsRewardedInterstitialReady
    };

    private bool IsShowing(AdFormat format) => format switch
    {
        AdFormat.Rewarded => isShowingRewarded,
        AdFormat.Interstitial => isShowingInterstitial,
        _ => isShowingRewardedInterstitial
    };

    // Tek giriş noktası: başlatma tamamlanmadıysa, reklam gösteriliyorsa, hazırsa ya da yükleniyorsa hiçbir şey yapmaz.
    private void StartLoad(AdFormat format)
    {
        if (!adsInitialized) return;
        if (IsShowing(format)) return;
        if (IsReady(format)) return;

        AdLoadState state = GetLoadState(format);
        if (state.isLoading) return;

        if (state.retryRoutine != null)
        {
            StopCoroutine(state.retryRoutine);
            state.retryRoutine = null;
        }

        state.isLoading = true;

        switch (format)
        {
            case AdFormat.Rewarded:
                if (rewardedAd != null) { rewardedAd.Destroy(); rewardedAd = null; }
                RewardedAd.Load(REWARDED_ID, new AdRequest(), (ad, error) => RunOnMainThread(() =>
                {
                    if (HandleLoadResult(format, ad != null, error)) rewardedAd = ad;
                    else ad?.Destroy();
                }));
                break;

            case AdFormat.Interstitial:
                if (interstitialAd != null) { interstitialAd.Destroy(); interstitialAd = null; }
                InterstitialAd.Load(INTERSTITIAL_ID, new AdRequest(), (ad, error) => RunOnMainThread(() =>
                {
                    if (HandleLoadResult(format, ad != null, error)) interstitialAd = ad;
                    else ad?.Destroy();
                }));
                break;

            default:
                if (rewardedInterstitialAd != null) { rewardedInterstitialAd.Destroy(); rewardedInterstitialAd = null; }
                RewardedInterstitialAd.Load(REWARDED_INTERSTITIAL_ID, new AdRequest(), (ad, error) => RunOnMainThread(() =>
                {
                    if (HandleLoadResult(format, ad != null, error)) rewardedInterstitialAd = ad;
                    else ad?.Destroy();
                }));
                break;
        }
    }

    // Ana thread'de çalışır. true: reklam kullanılabilir. false: yeniden deneme planlandı.
    private bool HandleLoadResult(AdFormat format, bool hasAd, LoadAdError error)
    {
        AdLoadState state = GetLoadState(format);
        state.isLoading = false;

        if (error != null || !hasAd)
        {
            int index = Mathf.Min(state.failedAttempts, LOAD_RETRY_DELAYS.Length - 1);
            float delay = LOAD_RETRY_DELAYS[index];
            state.failedAttempts++;

            Debug.LogWarning($"[AdManager] {format} load failed ({error?.GetMessage() ?? "no ad"}), retry #{state.failedAttempts} in {delay:0} s");
            state.retryRoutine = StartCoroutine(RetryLoadAfter(format, delay));
            return false;
        }

        state.failedAttempts = 0;
        Debug.Log($"[AdManager] {format} loaded");
        return true;
    }

    private IEnumerator RetryLoadAfter(AdFormat format, float delay)
    {
        yield return new WaitForSecondsRealtime(delay);
        GetLoadState(format).retryRoutine = null;
        StartLoad(format);
    }

    // ─── REWARDED ─────────────────────────────────────────────────

    // Her gösterimde onSuccess ya da onFail'den tam olarak biri, bir kez çağrılır.
    public void ShowRewarded(Action onSuccess, Action onFail = null, string adPlacement = "powerup")
    {
        // Gösterim sürerken gelen ikinci istek reddedilir; ilk isteğin sonucu etkilenmez.
        if (isShowingRewarded)
        {
            onFail?.Invoke();
            return;
        }

        if (!IsRewardedReady)
        {
            onFail?.Invoke();
            RequestLoad(AdFormat.Rewarded);
            return;
        }

        isShowingRewarded = true;

        RewardedAd ad = rewardedAd;
        bool settled = false;
        bool finished = false;
        bool rewardEarned = false;
        Coroutine timeoutRoutine = null;

        void Succeed()
        {
            if (settled) return;
            settled = true;
            onSuccess?.Invoke();
        }

        void Fail()
        {
            if (settled) return;
            settled = true;
            onFail?.Invoke();
        }

        // Gösterimi kapatır: zaman aşımını durdurur, abonelikleri kaldırır, bayrağı temizler, yeni reklam yükler.
        void Finish()
        {
            if (finished) return;
            finished = true;
            if (timeoutRoutine != null) { StopCoroutine(timeoutRoutine); timeoutRoutine = null; }
            ad.OnAdFullScreenContentClosed -= OnClosed;
            ad.OnAdFullScreenContentFailed -= OnFailed;
            isShowingRewarded = false;
            LoadRewarded();
        }

        void OnReward()
        {
            if (rewardEarned) return;
            rewardEarned = true;
            FirebaseManager.Instance?.LogAdWatched(
                "rewarded",
                adPlacement,
                LevelSelectManager.SelectedLevel?.levelID ?? 0);
            Succeed();
        }

        void OnClosed()
        {
            MobileAdsEventExecutor.ExecuteInUpdate(() =>
            {
                if (finished) return;
                if (rewardEarned) { Finish(); return; }
                StartCoroutine(WaitForLateReward());
            });
        }

        void OnFailed(AdError error)
        {
            MobileAdsEventExecutor.ExecuteInUpdate(() =>
            {
                if (finished) return;
                Finish();
                Fail();
            });
        }

        IEnumerator WaitForLateReward()
        {
            float end = Time.realtimeSinceStartup + LATE_REWARD_GRACE;
            while (!rewardEarned && Time.realtimeSinceStartup < end)
                yield return null;

            if (finished) yield break;
            Finish();
            if (!rewardEarned) Fail();
        }

        IEnumerator Timeout()
        {
            yield return new WaitForSecondsRealtime(AD_RESULT_TIMEOUT);
            timeoutRoutine = null;
            if (finished) yield break;
            Finish();
            Fail();
        }

        ad.OnAdFullScreenContentClosed += OnClosed;
        ad.OnAdFullScreenContentFailed += OnFailed;
        timeoutRoutine = StartCoroutine(Timeout());

        try
        {
#if UNITY_EDITOR
            if (UnityEditor.SessionState.GetBool(DebugRewardedNoRewardKey, false))
            {
                UnityEditor.SessionState.EraseBool(DebugRewardedNoRewardKey);
                Debug.Log("[AdManager] DEBUG: rewarded reklam gösterilmedi, 'ödülsüz kapandı' yolu simüle ediliyor (tek seferlik).");
                OnClosed();
                return;
            }
#endif
            ad.Show(reward => MobileAdsEventExecutor.ExecuteInUpdate(OnReward));
        }
        catch (Exception e)
        {
            Debug.LogError("Rewarded show error: " + e.Message);
            Finish();
            Fail();
        }
    }

    // ─── INTERSTITIAL ─────────────────────────────────────────────

    public void ShowInterstitialIfReady(Action onClosed = null)
    {
        // Gösterim sürerken gelen istek yok sayılır; ilk isteğin kapanış callback'i korunur.
        if (isShowingInterstitial) return;

        int count = PlayerPrefs.GetInt(KEY_LEVEL_COUNT, 0) + 1;
        PlayerPrefs.SetInt(KEY_LEVEL_COUNT, count);
        PlayerPrefs.Save();

        bool countReady = count % INTERSTITIAL_EVERY == 0;
        bool timeReady = Time.realtimeSinceStartup - lastInterstitialTime > MIN_INTERSTITIAL_INTERVAL;

        if (!countReady || !timeReady || !IsInterstitialReady)
        {
            // Gösterim koşulları sağlandı ama reklam hazır değil: yüklemeyi tetikle.
            if (countReady && timeReady)
                RequestLoad(AdFormat.Interstitial);

            onClosed?.Invoke();
            return;
        }

        isShowingInterstitial = true;

        InterstitialAd ad = interstitialAd;
        bool finished = false;
        Coroutine timeoutRoutine = null;

        // Gösterimi kapatır (kapandı / gösterilemedi / zaman aşımı) ve kapanış callback'ini bir kez çağırır.
        void Finish()
        {
            if (finished) return;
            finished = true;
            if (timeoutRoutine != null) { StopCoroutine(timeoutRoutine); timeoutRoutine = null; }
            ad.OnAdFullScreenContentClosed -= OnClosed;
            ad.OnAdFullScreenContentFailed -= OnFailed;
            isShowingInterstitial = false;
            onClosed?.Invoke();
            LoadInterstitial();
        }

        void OnClosed() => MobileAdsEventExecutor.ExecuteInUpdate(Finish);

        void OnFailed(AdError error) => MobileAdsEventExecutor.ExecuteInUpdate(Finish);

        IEnumerator Timeout()
        {
            yield return new WaitForSecondsRealtime(AD_RESULT_TIMEOUT);
            timeoutRoutine = null;
            Finish();
        }

        ad.OnAdFullScreenContentClosed += OnClosed;
        ad.OnAdFullScreenContentFailed += OnFailed;
        timeoutRoutine = StartCoroutine(Timeout());

        lastInterstitialTime = Time.realtimeSinceStartup;
        FirebaseManager.Instance?.LogAdWatched(
            "interstitial",
            "level_transition",
            LevelSelectManager.SelectedLevel?.levelID ?? 0);

        try
        {
            ad.Show();
        }
        catch (Exception e)
        {
            Debug.LogError("Interstitial show error: " + e.Message);
            Finish();
        }
    }

    // ─── REWARDED INTERSTITIAL ────────────────────────────────────

    public void ShowRewardedInterstitialIfReady(Action onSuccess = null, Action onSkipped = null, string adPlacement = "dc_start")
    {
        // Gösterim sürerken gelen istek yok sayılır; ilk isteğin callback'i korunur.
        if (isShowingRewardedInterstitial) return;

        int count = PlayerPrefs.GetInt(KEY_LEVEL_COUNT, 0);
        float lastTime = PlayerPrefs.GetFloat(KEY_LAST_REWARDED_INT, -999f);

        bool countReady = count % REWARDED_INT_EVERY == 0;
        bool timeReady = Time.realtimeSinceStartup - lastTime > MIN_REWARDED_INT_INTERVAL;

        if (!countReady || !timeReady || !IsRewardedInterstitialReady)
        {
            // Gösterim koşulları sağlandı ama reklam hazır değil: yüklemeyi tetikle.
            if (countReady && timeReady)
                RequestLoad(AdFormat.RewardedInterstitial);

            onSkipped?.Invoke();
            return;
        }

        PlayerPrefs.SetFloat(KEY_LAST_REWARDED_INT, Time.realtimeSinceStartup);
        PlayerPrefs.Save();

        isShowingRewardedInterstitial = true;

        RewardedInterstitialAd ad = rewardedInterstitialAd;
        bool settled = false;
        bool finished = false;
        bool rewardEarned = false;
        Coroutine timeoutRoutine = null;

        void Succeed()
        {
            if (settled) return;
            settled = true;
            onSuccess?.Invoke();
        }

        void Fail()
        {
            if (settled) return;
            settled = true;
            onSkipped?.Invoke();
        }

        // Gösterimi kapatır: zaman aşımını durdurur, abonelikleri kaldırır, bayrağı temizler, yeni reklam yükler.
        void Finish()
        {
            if (finished) return;
            finished = true;
            if (timeoutRoutine != null) { StopCoroutine(timeoutRoutine); timeoutRoutine = null; }
            ad.OnAdFullScreenContentClosed -= OnClosed;
            ad.OnAdFullScreenContentFailed -= OnFailed;
            isShowingRewardedInterstitial = false;
            LoadRewardedInterstitial();
        }

        void OnReward()
        {
            rewardEarned = true;
            FirebaseManager.Instance?.LogAdWatched(
                "rewarded_interstitial",
                adPlacement,
                LevelSelectManager.SelectedLevel?.levelID ?? 0);
        }

        void OnClosed()
        {
            MobileAdsEventExecutor.ExecuteInUpdate(() =>
            {
                if (finished) return;
                if (rewardEarned) { Finish(); Succeed(); return; }
                StartCoroutine(WaitForLateReward());
            });
        }

        void OnFailed(AdError error)
        {
            MobileAdsEventExecutor.ExecuteInUpdate(() =>
            {
                if (finished) return;
                Finish();
                Fail();
            });
        }

        IEnumerator WaitForLateReward()
        {
            float end = Time.realtimeSinceStartup + LATE_REWARD_GRACE;
            while (!rewardEarned && Time.realtimeSinceStartup < end)
                yield return null;

            if (finished) yield break;
            Finish();
            if (rewardEarned) Succeed(); else Fail();
        }

        IEnumerator Timeout()
        {
            yield return new WaitForSecondsRealtime(AD_RESULT_TIMEOUT);
            timeoutRoutine = null;
            if (finished) yield break;
            Finish();
            Fail();
        }

        ad.OnAdFullScreenContentClosed += OnClosed;
        ad.OnAdFullScreenContentFailed += OnFailed;
        timeoutRoutine = StartCoroutine(Timeout());

        try
        {
            ad.Show(reward => MobileAdsEventExecutor.ExecuteInUpdate(OnReward));
        }
        catch (Exception e)
        {
            Debug.LogError("Rewarded interstitial show error: " + e.Message);
            Finish();
            Fail();
        }
    }
}
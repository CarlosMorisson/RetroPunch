using System.Collections;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using DG.Tweening;
using NUnit.Framework.Constraints; // Importante para o DOTween funcionar

public class FreezeEffect : MonoBehaviour
{
    public static FreezeEffect Instance { get; private set; }

    [Header("Time Scale")]
    [SerializeField] private float defaultTimeScale = 1f;
    [SerializeField] private float freezeTimeScale = 0.05f;

    [Header("Timing")]
    [SerializeField] private float slowDownDuration = 1f;
    [SerializeField] private float freezeDuration = 7f;
    [SerializeField] private float restoreDuration = 0.5f;

    [Header("UI")]
    [SerializeField] private GameObject FreezeTimeObject;
    [SerializeField] private Image FreezeClookImage; 

    public UnityEvent OnStartFreezeTime;
    public UnityEvent OnFinishFreezeTime;

    public static bool IsFrozen { get; private set; }
    /// <summary>true durante toda a rotina (slow down, freeze e restore) — o time scale está sob controle do freeze.</summary>
    public static bool IsActive { get; private set; }
    /// <summary>true ao iniciar o freeze, false ao terminar.</summary>
    public static event System.Action<bool> OnFreezeChanged;

    private Coroutine freezeRoutine;
    private bool routineWithAudio;
    private Tween objectScaleTween;
    private Tween clockFillTween;

    private const string TRANSITION_AUDIO = "TransitionEffect";

    private void Awake()
    {
        if (Instance == null)
            Instance = this;
    }

    private void Start()
    {
        Time.timeScale = defaultTimeScale;

        if (FreezeTimeObject != null)
        {
            FreezeTimeObject.transform.localScale = Vector3.zero;
        }
        if (FreezeClookImage != null)
        {
            FreezeClookImage.fillAmount = 0f;
        }
    }

    [ContextMenu("teste")]
    public void TriggerFreeze() => StartFreeze(true);

    /// <summary>Freeze sem sons e sem preset de audio (usado no tutorial, antes da musica tocar).</summary>
    public void TriggerFreezeSilent() => StartFreeze(false);

    private void OnEnable() => GameState.OnGameStateChanged += HandleGameStateChanged;
    private void OnDisable() => GameState.OnGameStateChanged -= HandleGameStateChanged;

    // Fim de jogo ou volta ao menu: encerra o freeze e volta tudo ao normal
    private void HandleGameStateChanged(State state)
    {
        if (state == State.End || state == State.Menu)
            CancelFreeze();
    }

    private static bool IsGameOver =>
        GameState.Instance != null && GameState.Instance.CurrentState == State.End;

    private void StartFreeze(bool playAudio)
    {
        if (IsGameOver)
            return;

        if (freezeRoutine != null)
            StopCoroutine(freezeRoutine);

        objectScaleTween?.Kill();
        clockFillTween?.Kill();

        routineWithAudio = playAudio;
        freezeRoutine = StartCoroutine(FreezeRoutine(playAudio));
    }

    /// <summary>Interrompe o freeze na hora e volta o time scale ao normal (ex: restart do step do tutorial).</summary>
    public void CancelFreeze()
    {
        if (freezeRoutine == null) return;

        StopCoroutine(freezeRoutine);
        freezeRoutine = null;

        objectScaleTween?.Kill();
        clockFillTween?.Kill();

        Time.timeScale = defaultTimeScale;

        if (FreezeTimeObject != null)
        {
            FreezeTimeObject.transform.localScale = Vector3.zero;
            FreezeTimeObject.SetActive(false);
        }
        if (FreezeClookImage != null)
            FreezeClookImage.fillAmount = 0f;

        if (routineWithAudio && AudioEffect.Instance != null)
            AudioEffect.Instance.ChangeAudioPreset(AudioEffect.EffectType.Normal);

        bool wasActive = IsActive;
        IsFrozen = false;
        IsActive = false;

        if (wasActive)
        {
            OnFreezeChanged?.Invoke(false);
            OnFinishFreezeTime?.Invoke();
        }
    }

    private IEnumerator FreezeRoutine(bool playAudio)
    {
        // Se o Power Time estiver ativo, o freeze fica na fila até ele acabar.
        yield return new WaitUntil(() => !PowerEffect.IsRunning);

        IsActive = true;
        yield return LerpTimeScale(defaultTimeScale, freezeTimeScale, slowDownDuration);
        if (playAudio)
        {
            if (AudioController.Instance != null)
                AudioController.Instance.Play(TRANSITION_AUDIO);
            if (AudioEffect.Instance != null)
                AudioEffect.Instance.ChangeAudioPreset(AudioEffect.EffectType.DistortedSlow);
        }

        if (FreezeTimeObject != null)
        {
            FreezeTimeObject.SetActive(true);
            objectScaleTween = FreezeTimeObject.transform.DOScale(Vector3.one, 0.3f)
                .SetUpdate(true)
                .SetEase(Ease.OutBack);
        }

        if (FreezeClookImage != null)
        {
            FreezeClookImage.fillAmount = 0f;
            clockFillTween = FreezeClookImage.DOFillAmount(1f, freezeDuration)
                .SetUpdate(true) 
                .SetEase(Ease.Linear); 
        }

        IsFrozen = true;
        OnFreezeChanged?.Invoke(true);
        OnStartFreezeTime?.Invoke();

        yield return new WaitForSecondsRealtime(freezeDuration);

        if (FreezeTimeObject != null)
        {
            objectScaleTween = FreezeTimeObject.transform.DOScale(Vector3.zero, restoreDuration)
                .SetUpdate(true)
                .SetEase(Ease.InBack)
                .OnComplete(() => FreezeTimeObject.SetActive(false));
        }

        if (playAudio && AudioEffect.Instance != null)
        {
            AudioEffect.Instance.ChangeAudioPreset(AudioEffect.EffectType.Normal);
        }

        yield return LerpTimeScale(freezeTimeScale, defaultTimeScale, restoreDuration);

        IsFrozen = false;
        IsActive = false;
        OnFreezeChanged?.Invoke(false);
        OnFinishFreezeTime?.Invoke();
        if (playAudio && AudioController.Instance != null)
            AudioController.Instance.Play(TRANSITION_AUDIO);
        freezeRoutine = null;
    }

    private IEnumerator LerpTimeScale(float from, float to, float duration)
    {
        float time = 0f;

        while (time < duration)
        {
            time += Time.unscaledDeltaTime;

            float t = time / duration;
            t = t * t * (3f - 2f * t);

            Time.timeScale = Mathf.Lerp(from, to, t);

            yield return null;
        }

        Time.timeScale = to;
    }

    private void OnDestroy()
    {
        // Estáticos sobrevivem à troca de cena
        if (Instance == this)
            Instance = null;

        // Saiu da cena no meio do freeze: restaura time scale e audio (AudioEffect persiste entre cenas)
        if (freezeRoutine != null)
        {
            Time.timeScale = defaultTimeScale;
            if (routineWithAudio && AudioEffect.Instance != null)
                AudioEffect.Instance.ChangeAudioPreset(AudioEffect.EffectType.Normal);
        }

        IsActive = false;
        IsFrozen = false;

        objectScaleTween?.Kill();
        clockFillTween?.Kill();
    }
}
using System.Collections;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using DG.Tweening;
using System;

public class PowerEffect : MonoBehaviour
{
    public static PowerEffect Instance { get; private set; }

    [Header("Timing")]
    public float PowerDuration = 7f;
    [SerializeField] private float restoreDuration = 0.5f;

    [Header("UI")]
    [SerializeField] private GameObject FreezeTimeObject;
    [SerializeField] private Image FreezeClookImage;

    [HideInInspector] public bool isPowered = false;
    /// <summary>true enquanto o Power Time estiver ativo (não conta o tempo esperando na fila).</summary>
    public static bool IsRunning => Instance != null && Instance.isPowered;

    [Header("Events")]
    public UnityEvent OnStartPowerTime;
    public UnityEvent OnFinishPowerTime;

    private Coroutine powerRoutine;
    private bool routineWithAudio;
    private Tween objectScaleTween;
    private Tween clockFillTween;

    private const string TRANSITION_AUDIO = "TransitionEffect";

    public static event Action OnPowerStarted;
    /// <summary>true ao iniciar o power, false ao terminar.</summary>
    public static event Action<bool> OnPowerChanged;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else
        {
            Destroy(gameObject);
        }
    }

    private void Start()
    {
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
    public void TriggerPower() => StartPower(true);

    /// <summary>Power sem sons e sem preset de audio (usado no tutorial, antes da musica tocar).</summary>
    public void TriggerPowerSilent() => StartPower(false);

    private void OnEnable() => GameState.OnGameStateChanged += HandleGameStateChanged;
    private void OnDisable() => GameState.OnGameStateChanged -= HandleGameStateChanged;

    // Fim de jogo ou volta ao menu: encerra o power e volta tudo ao normal
    private void HandleGameStateChanged(State state)
    {
        if (state == State.End || state == State.Menu)
            CancelPower();
    }

    private static bool IsGameOver =>
        GameState.Instance != null && GameState.Instance.CurrentState == State.End;

    private void StartPower(bool playAudio)
    {
        if (IsGameOver)
            return;

        if (powerRoutine != null)
            StopCoroutine(powerRoutine);

        objectScaleTween?.Kill();
        clockFillTween?.Kill();

        routineWithAudio = playAudio;
        powerRoutine = StartCoroutine(FreezeRoutine(playAudio));
    }

    /// <summary>Interrompe o Power Time na hora (ex: restart do step do tutorial).</summary>
    public void CancelPower()
    {
        if (powerRoutine == null) return;

        StopCoroutine(powerRoutine);
        powerRoutine = null;

        objectScaleTween?.Kill();
        clockFillTween?.Kill();

        if (FreezeTimeObject != null)
        {
            FreezeTimeObject.transform.localScale = Vector3.zero;
            FreezeTimeObject.SetActive(false);
        }
        if (FreezeClookImage != null)
            FreezeClookImage.fillAmount = 0f;

        if (routineWithAudio && AudioEffect.Instance != null)
            AudioEffect.Instance.ChangeAudioPreset(AudioEffect.EffectType.Normal);

        bool wasPowered = isPowered;
        isPowered = false;

        if (wasPowered)
        {
            OnFinishPowerTime?.Invoke();
            OnPowerChanged?.Invoke(false);
        }
    }
    [ContextMenu("Teste Explosion")]
    public void Explosion()
    {
        OnPowerStarted?.Invoke();
    }
    private IEnumerator FreezeRoutine(bool playAudio)
    {
        // Se o Freeze Time estiver ativo, o power fica na fila até ele acabar.
        yield return new WaitUntil(() => !FreezeEffect.IsActive);

        isPowered = true;
        OnPowerChanged?.Invoke(true);

        if (playAudio && AudioController.Instance != null)
        {
            AudioController.Instance.Play(TRANSITION_AUDIO);
        }

        if (playAudio && AudioEffect.Instance != null)
        {
            AudioEffect.Instance.ChangeAudioPreset(AudioEffect.EffectType.DarkSpace);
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
            clockFillTween = FreezeClookImage.DOFillAmount(1f, PowerDuration)
                .SetUpdate(true)
                .SetEase(Ease.Linear);
        }

        OnStartPowerTime?.Invoke();

        yield return new WaitForSecondsRealtime(PowerDuration);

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

        OnFinishPowerTime?.Invoke();

        if (playAudio && AudioController.Instance != null)
        {
            AudioController.Instance.Play(TRANSITION_AUDIO);
        }

        powerRoutine = null;
        isPowered = false;
        OnPowerChanged?.Invoke(false);
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;

        // Saiu da cena no meio do power: restaura o audio (AudioEffect persiste entre cenas)
        if (powerRoutine != null && routineWithAudio && AudioEffect.Instance != null)
            AudioEffect.Instance.ChangeAudioPreset(AudioEffect.EffectType.Normal);

        objectScaleTween?.Kill();
        clockFillTween?.Kill();
    }
}
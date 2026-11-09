using UnityEngine;
using DG.Tweening;
using UnityEngine.SceneManagement;
using UnityEngine.Events;

public class FadeIEffect : MonoBehaviour
{
    public GameObject RetroCanvas;
    [Tooltip("Arraste o material original aqui")]
    public Material SourceMaterial;

    [Header("Config")]
    public float punchScale = 0.3f;
    public float punchDuration = 0.2f;
    public float scaleDuration = 0.3f;
    public float fadeDuration = 0.5f;

    private Material _instancedMaterial;

    private const string GAME_SCENE= "GameScene";
    private const string MENU_SCENE = "MenuScene";
    public UnityEvent OnGameStart;
    private void Awake()
    {
        if (SourceMaterial != null)
        {
            _instancedMaterial = new Material(SourceMaterial);
            GetComponent<Renderer>().material = _instancedMaterial;
        }
    }

    private void Start()
    {
        RetroCanvas.transform.localScale = Vector3.one;
        FadeOut();
    }

    [ContextMenu("FadeOut")]
    public void FadeOut()
    {
        Sequence seq = DOTween.Sequence();

        RetroCanvas.transform.localScale = Vector3.one;

        seq.Append(
            RetroCanvas.transform
                .DOPunchScale(Vector3.one * punchScale, punchDuration, 10, 1)
        );

        seq.Append(
            RetroCanvas.transform
                .DOScale(Vector3.zero, scaleDuration)
                .SetEase(Ease.InBack)
        );

        seq.OnComplete(() =>
        {
            _instancedMaterial.DOFade(0f, fadeDuration).OnComplete(() =>
            {
                OnGameStart.Invoke();
            });
        });
    }

    [ContextMenu("FadeInGame")]
    public void FadeIn()
    {
        StopGameEffects();
        Sequence seq = DOTween.Sequence();

        seq.Append(_instancedMaterial.DOFade(1f, fadeDuration));

        RetroCanvas.transform.localScale = Vector3.zero;

        seq.Append(
            RetroCanvas.transform
                .DOScale(Vector3.one, scaleDuration)
                .SetEase(Ease.OutBack)
        );
        seq.OnComplete(() =>
        {
            RestartScene();
        });
    }
    [ContextMenu("FadeInMenu")]
    public void FadeInMenu()
    {
        StopGameEffects();
        Sequence seq = DOTween.Sequence();

        seq.Append(_instancedMaterial.DOFade(1f, fadeDuration));

        RetroCanvas.transform.localScale = Vector3.zero;

        seq.Append(
            RetroCanvas.transform
                .DOScale(Vector3.one, scaleDuration)
                .SetEase(Ease.OutBack)
        );
        seq.OnComplete(() =>
        {
            SceneManager.LoadScene(MENU_SCENE);
        });
    }


    // Ao tentar sair da cena (menu ou restart), encerra Freeze/Power e volta o jogo ao normal
    private static void StopGameEffects()
    {
        if (FreezeEffect.Instance != null) FreezeEffect.Instance.CancelFreeze();
        if (PowerEffect.Instance != null) PowerEffect.Instance.CancelPower();
        Time.timeScale = 1f;
    }

    private void SetAlpha(float value)
    {
        if (_instancedMaterial == null) return;
        Color c = _instancedMaterial.color;
        c.a = value;
        _instancedMaterial.color = c;
    }
    public void RestartScene() => SceneManager.LoadScene(GAME_SCENE);

    private void OnDestroy()
    {
        if (_instancedMaterial != null)
        {
            Destroy(_instancedMaterial);
        }
    }
}
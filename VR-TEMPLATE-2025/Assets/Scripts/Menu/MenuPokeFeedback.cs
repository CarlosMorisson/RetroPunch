using DG.Tweening;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.UI;

/// <summary>
/// Feedback completo de um botão de poke do menu. Não muda nenhuma ação do botão: só escuta o mesmo
/// PointerEnter que o EventTrigger usa e anima por cima. O "feel" vem do MenuButtonStyle (asset compartilhado).
///
/// - Área de toque maior que o visual (raycastPadding), sem invadir os vizinhos: mais fácil de acertar.
/// - Aproximação: cresce, sobe, acende e faz um tique (som + vibração leve) quando o dedo chega perto.
/// - Pressão: afunda, achata e volta elástico, flash, onda e faíscas no ponto do toque, vibração forte.
/// - Selecionado (Toggle ligado): contorno pulsando na cor de destaque + pulo ao ser escolhido.
/// - Entrada: aparece em cascata quando o painel/pasta é ativado.
/// </summary>
[DisallowMultipleComponent]
public class MenuPokeFeedback : MonoBehaviour, IPointerEnterHandler
{
    [SerializeField] private MenuButtonStyle style;

    [Tooltip("Objeto animado (escala/posição). Vazio = este.")]
    [SerializeField] private Transform target;

    [Tooltip("Aumenta a área de toque sem mudar o visual (unidades do RectTransform: esquerda, baixo, direita, cima).")]
    [SerializeField] private Vector4 hitAreaExpand;

    [Tooltip("Toggle que diz se este botão está selecionado. Vazio = procura nos filhos.")]
    [SerializeField] private Toggle selectionToggle;

    [Tooltip("Cor de destaque deste botão. Alpha 0 = cor do modo escolhido ou a do estilo.")]
    [SerializeField] private Color accentColor = new Color(1f, 1f, 1f, 0f);

    [Tooltip("Contorno de brilho (desligue em botões com imagem transparente).")]
    [SerializeField] private bool useGlow = true;

    private MenuButtonStyle Style => style != null ? style : MenuButtonStyle.Fallback;
    private Transform Target => target != null ? target : transform;

    private RectTransform rect;
    private Graphic graphic;
    private Outline glow;
    private Image flash;
    private Image ripple;
    private Image[] sparkles;
    private bool fxBuilt;

    private Vector3 baseScale;
    private Vector3 basePosition;
    private bool baseCaptured;

    // Estado animado (tudo composto no LateUpdate, sem tweens brigando pelo mesmo transform)
    private float hover;
    private bool hoverLatched;
    private Vector3 pressScale = Vector3.one;
    private float pressDepth;
    private float flashAmount;
    private float entrance = 1f;
    private float selectPopAmount;
    private float selected;
    private bool wasSelected;
    private bool selectionInitialized;
    private float lastPressTime = -10f;
    private float breathPhase;

    // Foco: só o botão mais perto de cada dedo recebe o destaque total (o jogador sabe qual vai apertar)
    private static readonly System.Collections.Generic.List<MenuPokeFeedback> activeButtons = new System.Collections.Generic.List<MenuPokeFeedback>();
    private static int focusFrame = -1;
    private float tipDistance = float.MaxValue;
    private bool hasFocus;
    private XRPokeInteractor nearestInteractor;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        activeButtons.Clear();
        focusFrame = -1;
    }

    private Sequence pressSequence;
    private Tween entranceTween;
    private Tween selectTween;
    private Sequence fxSequence;

    #region Lifecycle

    private void Awake()
    {
        rect = transform as RectTransform;
        graphic = GetComponent<Graphic>();

        if (selectionToggle == null)
            selectionToggle = GetComponentInChildren<Toggle>(true);

        if (graphic != null)
            graphic.raycastPadding = -hitAreaExpand; // padding negativo = área maior

        CaptureBase();
        breathPhase = Random.value * Mathf.PI * 2f;
    }

    /// <summary>Configura um botão criado por código (mesmo efeito de preencher o Inspector).</summary>
    public void Configure(MenuButtonStyle buttonStyle, Vector4 hitExpand, Color accent, bool glowOutline = true, Toggle toggle = null)
    {
        style = buttonStyle;
        hitAreaExpand = hitExpand;
        accentColor = accent;
        useGlow = glowOutline;
        selectionToggle = toggle != null ? toggle : GetComponentInChildren<Toggle>(true);

        if (graphic == null) graphic = GetComponent<Graphic>();
        if (graphic != null) graphic.raycastPadding = -hitAreaExpand;
    }

    /// <summary>Muda a cor de destaque (glow, faíscas) em tempo de execução.</summary>
    public void SetAccent(Color accent) => accentColor = accent;

    private void CaptureBase()
    {
        if (baseCaptured) return;
        baseScale = Target.localScale;
        basePosition = Target.localPosition;
        baseCaptured = true;
    }

    private void OnEnable()
    {
        if (!activeButtons.Contains(this))
            activeButtons.Add(this);
        CaptureBase();
        selectionInitialized = false;

        MenuButtonStyle s = Style;
        if (s.entranceOnEnable && Application.isPlaying)
        {
            entranceTween?.Kill();
            entrance = 0f;
            float delay = transform.GetSiblingIndex() * s.entranceStagger;
            entranceTween = DOTween.To(() => entrance, v => entrance = v, 1f, s.entranceDuration)
                .SetDelay(delay).SetEase(Ease.OutBack, 1.6f).SetUpdate(true).SetLink(gameObject);
        }
    }

    private void OnDisable()
    {
        activeButtons.Remove(this);
        pressSequence?.Kill();
        entranceTween?.Kill();
        selectTween?.Kill();
        fxSequence?.Kill();

        hover = 0f;
        hoverLatched = false;
        pressScale = Vector3.one;
        pressDepth = 0f;
        flashAmount = 0f;
        entrance = 1f;
        selectPopAmount = 0f;

        if (baseCaptured && Target != null)
        {
            Target.localScale = baseScale;
            Target.localPosition = basePosition;
        }
        HideFx();
    }

    #endregion

    #region Update

    private void LateUpdate()
    {
        MenuButtonStyle s = Style;
        float dt = Time.unscaledDeltaTime;

        UpdateHover(s, dt);
        UpdateSelection(s, dt);
        Compose(s, dt);
    }

    private void UpdateHover(MenuButtonStyle s, float dt)
    {
        UpdateFocus();

        float t = 1f - Mathf.Clamp01((tipDistance - s.contactDistance) / Mathf.Max(0.001f, s.hoverRange - s.contactDistance));
        float raw = t * t * (3f - 2f * t); // smoothstep: suave longe, firme perto
        if (!hasFocus)
            raw *= s.neighborHover;

        hover = Mathf.Lerp(hover, raw, 1f - Mathf.Exp(-s.hoverSharpness * dt));

        if (!hoverLatched && hasFocus && raw >= s.hoverEnterThreshold)
        {
            hoverLatched = true;
            MenuPokeTracker.PlayHover(s.hoverClip, transform.position, s.hoverVolume, s.hoverPitch);
            MenuPokeTracker.Haptic(nearestInteractor, s.hoverHapticAmplitude, s.hoverHapticDuration);
        }
        else if (hoverLatched && raw < s.hoverEnterThreshold * 0.4f)
        {
            hoverLatched = false;
        }
    }

    /// <summary>Uma vez por frame: distância de cada botão até o dedo mais perto e qual botão é o foco de cada dedo.</summary>
    private static void UpdateFocus()
    {
        if (focusFrame == Time.frameCount)
            return;
        focusFrame = Time.frameCount;

        foreach (MenuPokeFeedback b in activeButtons)
        {
            b.tipDistance = float.MaxValue;
            b.hasFocus = false;
            b.nearestInteractor = null;
        }

        foreach (MenuPokeTracker.Tip tip in MenuPokeTracker.Tips)
        {
            MenuPokeFeedback best = null;
            float bestDistance = float.MaxValue;
            foreach (MenuPokeFeedback b in activeButtons)
            {
                float d = b.DistanceTo(tip.position);
                if (d < b.tipDistance)
                {
                    b.tipDistance = d;
                    b.nearestInteractor = tip.interactor;
                }
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = b;
                }
            }
            if (best != null)
                best.hasFocus = true;
        }
    }

    /// <summary>Distância 3D (m) de um ponto até o retângulo do botão (com a área de toque extra).</summary>
    private float DistanceTo(Vector3 worldPoint)
    {
        if (rect == null)
            return float.MaxValue;

        Rect r = rect.rect;
        float xMin = r.xMin - hitAreaExpand.x, yMin = r.yMin - hitAreaExpand.y;
        float xMax = r.xMax + hitAreaExpand.z, yMax = r.yMax + hitAreaExpand.w;
        Vector3 scale = rect.lossyScale;
        float sx = Mathf.Abs(scale.x), sy = Mathf.Abs(scale.y), sz = Mathf.Abs(scale.z);
        if (sz < 1e-6f) sz = sx;

        Vector3 l = rect.InverseTransformPoint(worldPoint);
        float dx = Mathf.Max(xMin - l.x, 0f, l.x - xMax) * sx;
        float dy = Mathf.Max(yMin - l.y, 0f, l.y - yMax) * sy;
        float dz = l.z * sz;
        return Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    private void UpdateSelection(MenuButtonStyle s, float dt)
    {
        bool isSelected = selectionToggle != null && selectionToggle.isOn;

        if (!selectionInitialized)
        {
            selectionInitialized = true;
            wasSelected = isSelected;
            selected = isSelected ? 1f : 0f;
        }
        else if (isSelected && !wasSelected)
        {
            PlaySelectPop(s);
        }
        wasSelected = isSelected;

        selected = Mathf.MoveTowards(selected, isSelected ? 1f : 0f, dt * 5f);
        breathPhase += dt * s.breathSpeed * Mathf.PI * 2f;
    }

    private void Compose(MenuButtonStyle s, float dt)
    {
        Transform t = Target;
        float breath = 0.5f + 0.5f * Mathf.Sin(breathPhase);

        float uniform = (1f + s.hoverScale * hover + s.selectedScale * selected * breath + selectPopAmount) * entrance;
        t.localScale = Vector3.Scale(baseScale * uniform, pressScale);

        // Sobe em direção ao jogador com o dedo perto, afunda no toque
        Vector3 towardPlayer = TowardPlayer(t);
        Vector3 worldOffset = towardPlayer * (s.hoverLift * hover - s.pressDepth * pressDepth);
        t.localPosition = basePosition + (t.parent != null ? t.parent.InverseTransformVector(worldOffset) : worldOffset);

        UpdateFx(s, breath);
    }

    private static Vector3 TowardPlayer(Transform t)
    {
        Camera cam = Camera.main;
        if (cam == null) return -t.forward;
        Vector3 forward = t.forward;
        return Vector3.Dot(forward, cam.transform.position - t.position) >= 0f ? forward : -forward;
    }

    #endregion

    #region Press

    public void OnPointerEnter(PointerEventData eventData)
    {
        MenuButtonStyle s = Style;
        if (Time.unscaledTime - lastPressTime < s.pressCooldown)
            return;
        lastPressTime = Time.unscaledTime;

        Vector3 contact = eventData.pointerCurrentRaycast.isValid ? eventData.pointerCurrentRaycast.worldPosition : transform.position;
        PlayPress(contact);

        if (eventData is TrackedDeviceEventData trackedData)
        {
            if (trackedData.interactor is XRBaseInputInteractor inputInteractor)
                inputInteractor.SendHapticImpulse(s.pressHapticAmplitude, s.pressHapticDuration);
            else if (trackedData.interactor is XRPokeInteractor poke)
                MenuPokeTracker.Haptic(poke, s.pressHapticAmplitude, s.pressHapticDuration);
        }
    }

    /// <summary>Toca a animação de pressão no ponto de contato (mundo).</summary>
    public void PlayPress(Vector3 worldContact)
    {
        MenuButtonStyle s = Style;

        pressSequence?.Kill();
        pressScale = Vector3.one;
        pressDepth = 0f;
        Vector3 squash = new Vector3(s.pressSquash.x, s.pressSquash.y, 1f);

        pressSequence = DOTween.Sequence().SetUpdate(true).SetLink(gameObject)
            .Append(DOTween.To(() => pressScale, v => pressScale = v, squash, s.pressInDuration).SetEase(Ease.OutQuad))
            .Join(DOTween.To(() => pressDepth, v => pressDepth = v, 1f, s.pressInDuration).SetEase(Ease.OutQuad))
            .Append(DOTween.To(() => pressScale, v => pressScale = v, Vector3.one, s.pressRecoverDuration).SetEase(Ease.OutElastic, 1.2f, 0.32f))
            .Join(DOTween.To(() => pressDepth, v => pressDepth = v, 0f, s.pressRecoverDuration * 0.6f).SetEase(Ease.OutBack));

        PlayBurst(s, worldContact);
    }

    public void PlayPress() => PlayPress(transform.position);

    private void PlaySelectPop(MenuButtonStyle s)
    {
        selectTween?.Kill();
        selectPopAmount = s.selectPop;
        selectTween = DOTween.To(() => selectPopAmount, v => selectPopAmount = v, 0f, 0.45f)
            .SetEase(Ease.OutElastic, 1f, 0.4f).SetUpdate(true).SetLink(gameObject);
    }

    #endregion

    #region FX

    private Color Accent(MenuButtonStyle s)
    {
        if (accentColor.a > 0f) return accentColor;
        if (s.useModeColor && MenuMainButton.SelectedButton != null)
        {
            Color c = MenuMainButton.SelectedButton.ButtonColor;
            c.a = 1f;
            return c;
        }
        return s.glowColor;
    }

    private void BuildFx(MenuButtonStyle s)
    {
        if (fxBuilt || rect == null)
            return;
        fxBuilt = true;

        Image sourceImage = graphic as Image;

        if (useGlow && graphic != null)
        {
            glow = gameObject.AddComponent<Outline>();
            glow.useGraphicAlpha = false;
            glow.effectColor = Color.clear;
        }

        flash = CreateFxImage("FX Flash", sourceImage != null ? sourceImage.sprite : null, sourceImage);
        StretchToParent(flash.rectTransform);
        flash.rectTransform.SetAsFirstSibling(); // por baixo do texto/ícones: clareia o fundo sem lavar o texto

        Sprite circle = s.circleSprite;
        ripple = CreateFxImage("FX Ripple", circle, null);
        ripple.preserveAspect = true;

        sparkles = new Image[Mathf.Max(0, s.sparkleCount)];
        for (int i = 0; i < sparkles.Length; i++)
            sparkles[i] = CreateFxImage("FX Sparkle", circle, null);

        HideFx();
    }

    private Image CreateFxImage(string fxName, Sprite sprite, Image copyFrom)
    {
        var go = new GameObject(fxName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.layer = gameObject.layer;
        go.hideFlags = HideFlags.DontSave;
        var rt = (RectTransform)go.transform;
        rt.SetParent(transform, false);
        rt.SetAsLastSibling();

        var image = go.GetComponent<Image>();
        image.raycastTarget = false;
        image.sprite = sprite;
        if (copyFrom != null)
        {
            image.type = copyFrom.type;
            image.pixelsPerUnitMultiplier = copyFrom.pixelsPerUnitMultiplier;
        }
        image.color = Color.clear;
        return image;
    }

    private static void StretchToParent(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    private void HideFx()
    {
        if (!fxBuilt) return;
        if (glow != null) glow.effectColor = Color.clear;
        if (flash != null) flash.color = Color.clear;
        if (ripple != null) ripple.gameObject.SetActive(false);
        if (sparkles != null)
            foreach (Image sp in sparkles)
                if (sp != null) sp.gameObject.SetActive(false);
    }

    private Color lastGlowColor;
    private Vector2 lastGlowDistance;
    private Color lastFlashColor;

    private void UpdateFx(MenuButtonStyle s, float breath)
    {
        // Só cria os objetos de efeito quando o botão é usado/selecionado pela primeira vez
        if (!fxBuilt && (hover > 0.01f || selected > 0f || flashAmount > 0f))
            BuildFx(s);
        if (!fxBuilt)
            return;

        Color accent = Accent(s);

        if (glow != null)
        {
            float selectedGlow = selected * Mathf.Lerp(s.selectedGlowMin, s.selectedGlowMax, breath);
            float alpha = Mathf.Max(hover * s.hoverGlowAlpha, selectedGlow, selectPopAmount > 0f ? 1f : 0f);
            Color c = accent;
            c.a = alpha;

            float scale = Mathf.Abs(rect.lossyScale.x);
            float size = scale > 1e-6f ? s.glowSize / scale : 0f;
            size *= 1f + 0.35f * hover + 0.25f * selected * breath;
            Vector2 distance = new Vector2(size, -size);

            if (!Approximately(c, lastGlowColor) || (distance - lastGlowDistance).sqrMagnitude > 1e-8f)
            {
                glow.effectColor = c;
                glow.effectDistance = distance;
                lastGlowColor = c;
                lastGlowDistance = distance;
            }
        }

        if (flash != null)
        {
            Color f = s.flashColor;
            f.a = Mathf.Max(flashAmount, hover * s.hoverTint);
            if (!Approximately(f, lastFlashColor))
            {
                flash.color = f;
                lastFlashColor = f;
            }
        }
    }

    private static bool Approximately(Color a, Color b)
    {
        return Mathf.Abs(a.r - b.r) < 0.004f && Mathf.Abs(a.g - b.g) < 0.004f
            && Mathf.Abs(a.b - b.b) < 0.004f && Mathf.Abs(a.a - b.a) < 0.004f;
    }

    private void PlayBurst(MenuButtonStyle s, Vector3 worldContact)
    {
        BuildFx(s);
        fxSequence?.Kill(true);

        Color accent = Accent(s);
        Vector2 local = rect.InverseTransformPoint(worldContact);
        Rect r = rect.rect;
        local.x = Mathf.Clamp(local.x, r.xMin, r.xMax);
        local.y = Mathf.Clamp(local.y, r.yMin, r.yMax);
        float height = Mathf.Min(r.height, r.width);

        fxSequence = DOTween.Sequence().SetUpdate(true).SetLink(gameObject);

        // Flash
        flashAmount = s.flashAlpha;
        fxSequence.Insert(0f, DOTween.To(() => flashAmount, v => flashAmount = v, 0f, s.flashDuration).SetEase(Ease.OutCubic));

        // Onda
        if (s.ripple && ripple != null && ripple.sprite != null)
        {
            RectTransform rt = ripple.rectTransform;
            ripple.gameObject.SetActive(true);
            rt.SetAsLastSibling();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = local - r.center;
            rt.sizeDelta = Vector2.one * height;
            rt.localScale = Vector3.one * 0.2f;
            Color c = accent; c.a = s.rippleAlpha;
            ripple.color = c;
            fxSequence.Insert(0f, rt.DOScale(s.rippleSize, s.rippleDuration).SetEase(Ease.OutCubic));
            fxSequence.Insert(0f, ripple.DOFade(0f, s.rippleDuration).SetEase(Ease.InQuad));
            fxSequence.InsertCallback(s.rippleDuration, () => { if (ripple != null) ripple.gameObject.SetActive(false); });
        }

        // Faíscas
        if (sparkles != null)
        {
            for (int i = 0; i < sparkles.Length; i++)
            {
                Image sp = sparkles[i];
                if (sp == null || sp.sprite == null) continue;
                RectTransform rt = sp.rectTransform;
                sp.gameObject.SetActive(true);
                rt.SetAsLastSibling();
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                Vector2 start = local - r.center;
                rt.anchoredPosition = start;
                rt.sizeDelta = Vector2.one * height * s.sparkleSize * Random.Range(0.7f, 1.3f);
                rt.localScale = Vector3.one;
                rt.localRotation = Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
                sp.color = i % 3 == 0 ? Color.white : accent;

                float angle = (i / (float)sparkles.Length) * Mathf.PI * 2f + Random.Range(-0.3f, 0.3f);
                Vector2 dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                float distance = height * s.sparkleDistance * Random.Range(0.6f, 1.2f);
                float duration = s.sparkleDuration * Random.Range(0.8f, 1.2f);

                fxSequence.Insert(0f, rt.DOAnchorPos(start + dir * distance, duration).SetEase(Ease.OutCubic));
                fxSequence.Insert(0f, rt.DOScale(0f, duration).SetEase(Ease.InCubic));
                fxSequence.Insert(duration * 0.4f, sp.DOFade(0f, duration * 0.6f));
                int index = i;
                fxSequence.InsertCallback(duration, () =>
                {
                    if (sparkles != null && sparkles[index] != null)
                        sparkles[index].gameObject.SetActive(false);
                });
            }
        }
    }

    #endregion
}

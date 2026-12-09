using System;
using System.Collections.Generic;
using System.Globalization;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Painel de Analytics do menu (abre pelo botão "ANALYTICS" abaixo do Adapter).
///
/// UX:
///  - Abas no topo (Geral / Puncher / Pusher / Adapter): filtro sempre visível, aba ativa preenchida na cor do modo.
///  - Hierarquia: o número mais importante (Total Score) grande, precisão em anel ao lado; detalhes em cards menores.
///  - Recordes do modo (melhor partida, melhor precisão) junto do score; ranking das melhores músicas embaixo.
///  - Trocar de aba anima os números do valor antigo para o novo (continuidade, o olho acompanha o que mudou).
///  - Sem dados: mensagem dizendo o que fazer em vez de uma tela de zeros.
///
/// O layout é criado por Build() (botão direito no componente > Build Layout) e fica salvo na cena;
/// os dados vêm do PlayerStats (PlayerPrefs).
/// </summary>
public class MenuAnalyticsPanel : MonoBehaviour
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    [Header("Painel")]
    [Tooltip("Objeto que abre/fecha (escala). Normalmente o painel 3D inteiro.")]
    [SerializeField] private Transform panelRoot;
    [Tooltip("Onde o layout é criado (RectTransform do fundo do painel).")]
    [SerializeField] private RectTransform contentRoot;
    [Tooltip("Toggle do botão ANALYTICS: ligado enquanto o painel está aberto (contorno de selecionado).")]
    [SerializeField] private Toggle openIndicator;
    [SerializeField] private TextMeshProUGUI headerTitle;
    [SerializeField] private string headerText = "ANALYTICS";

    [Header("Animação")]
    [SerializeField] private float openDuration = 0.4f;
    [SerializeField] private float closeDuration = 0.22f;
    [SerializeField] private float countDuration = 0.7f;
    [SerializeField] private float stagger = 0.05f;

    [Header("Estilo")]
    [SerializeField] private TMP_FontAsset font;
    [SerializeField] private MenuButtonStyle buttonStyle;
    [SerializeField] private Sprite roundedSprite;
    [SerializeField] private Sprite circleSprite;
    [SerializeField] private Sprite ringSprite;
    [Tooltip("Sprite branco liso (barras de progresso precisam de um sprite para o preenchimento funcionar).")]
    [SerializeField] private Sprite whiteSprite;
    [SerializeField] private AudioSource clickAudio;
    [SerializeField] private MenuMainButton modeSource;

    [Header("Ícones")]
    [SerializeField] private Sprite iconCalories;
    [SerializeField] private Sprite iconStreak;
    [SerializeField] private Sprite iconSessions;
    [SerializeField] private Sprite iconTime;
    [SerializeField] private Sprite iconTrophy;
    [SerializeField] private Sprite iconClose;

    [Header("Cores")]
    [SerializeField] private Color overallColor = new Color(0.35f, 0.95f, 1f, 1f);
    [SerializeField] private Color[] fallbackModeColors =
    {
        new Color(0.95f, 0.2f, 0.25f, 1f),
        new Color(0.98f, 0.9f, 0.2f, 1f),
        new Color(0.2f, 0.55f, 1f, 1f)
    };
    [SerializeField] private Color cardColor = new Color(0.03f, 0.03f, 0.05f, 0.94f);
    [SerializeField] private Color cardBorderColor = new Color(1f, 1f, 1f, 0.1f);
    [SerializeField] private Color tabIdleColor = new Color(0.13f, 0.13f, 0.17f, 1f);
    [SerializeField] private Color labelColor = new Color(0.62f, 0.65f, 0.74f, 1f);
    [SerializeField] private Color valueColor = Color.white;
    [SerializeField] private Color gold = new Color(1f, 0.8f, 0.25f, 1f);
    [SerializeField] private Color silver = new Color(0.82f, 0.85f, 0.92f, 1f);
    [SerializeField] private Color bronze = new Color(0.86f, 0.56f, 0.32f, 1f);

    [Serializable]
    private class TabRefs
    {
        public Image background;
        public TextMeshProUGUI label;
        public Toggle toggle;
        public EventTrigger trigger;
        public MenuPokeFeedback feedback;
    }

    [Serializable]
    private class KpiRefs
    {
        public RectTransform root;
        public Image badge;
        public Image icon;
        public TextMeshProUGUI value;
        public TextMeshProUGUI label;
    }

    [Serializable]
    private class RowRefs
    {
        public RectTransform root;
        public Image rankBadge;
        public TextMeshProUGUI rank;
        public TextMeshProUGUI name;
        public TextMeshProUGUI accuracy;
        public TextMeshProUGUI score;
        public Image barFill;
    }

    [Serializable]
    private class Refs
    {
        public bool built;
        public RectTransform root;
        public CanvasGroup group;
        public List<TabRefs> tabs = new List<TabRefs>();
        public RectTransform hero;
        public GameObject heroValues;
        public TextMeshProUGUI scoreValue;
        public TextMeshProUGUI recordsText;
        public Image ringFill;
        public TextMeshProUGUI ringValue;
        public GameObject heroEmpty;
        public TextMeshProUGUI heroEmptyText;
        public List<KpiRefs> kpis = new List<KpiRefs>();
        public RectTransform rankingHeader;
        public Image rankingIcon;
        public List<RowRefs> rows = new List<RowRefs>();
        public TextMeshProUGUI rankingEmpty;
        public EventTrigger closeTrigger;
    }

    [SerializeField, HideInInspector] private Refs refs = new Refs();

    private static readonly string[] TabNames = { "OVERALL", "PUNCHER", "PUSHER", "ADAPTER" };
    private static readonly string[] ModeNames = { "", "Puncher", "Pusher", "Shooter" };
    private const int RowCount = 5;

    private Vector3 panelBaseScale;
    private bool baseCaptured;
    private bool isOpen;
    private bool bound;
    private int scope;

    // Valores mostrados agora (para animar do valor antigo para o novo ao trocar de aba)
    private float shownScore, shownAccuracy, shownCalories, shownStreak, shownSessions, shownTime;
    private Sequence openSequence;
    private Sequence contentSequence;

    public bool IsOpen => isOpen;

    #region Lifecycle

    private void Awake()
    {
        CaptureBase();
        if (!refs.built || refs.root == null) Build();
        Bind();

        if (panelRoot != null)
        {
            panelRoot.localScale = Vector3.zero;
            panelRoot.gameObject.SetActive(false);
        }
        isOpen = false;
        SetIndicator(false);
    }

    private void OnEnable() => PlayerStats.OnChanged += HandleStatsChanged;
    private void OnDisable() => PlayerStats.OnChanged -= HandleStatsChanged;

    private void HandleStatsChanged()
    {
        if (isOpen) ShowScope(scope, false);
    }

    private void CaptureBase()
    {
        if (baseCaptured || panelRoot == null) return;
        panelBaseScale = panelRoot.localScale;
        if (panelBaseScale.sqrMagnitude < 0.0001f) panelBaseScale = Vector3.one;
        baseCaptured = true;
    }

    #endregion

    #region Abrir / Fechar

    public void Toggle()
    {
        if (isOpen) Close();
        else Open();
    }

    public void Open()
    {
        if (panelRoot == null) return;
        CaptureBase();
        isOpen = true;
        SetIndicator(true);

        panelRoot.gameObject.SetActive(true);
        openSequence?.Kill();
        openSequence = DOTween.Sequence().SetUpdate(true).SetLink(gameObject)
            .Append(panelRoot.DOScale(panelBaseScale, openDuration).SetEase(Ease.OutBack, 1.3f));

        // Abre sempre no Geral: visão completa primeiro, detalhe por modo depois
        ShowScope(PlayerStats.Overall, true);
    }

    public void Close()
    {
        if (panelRoot == null) return;
        isOpen = false;
        SetIndicator(false);

        openSequence?.Kill();
        openSequence = DOTween.Sequence().SetUpdate(true).SetLink(gameObject)
            .Append(panelRoot.DOScale(panelBaseScale * 0.001f, closeDuration).SetEase(Ease.InBack, 1.2f))
            .OnComplete(() => panelRoot.gameObject.SetActive(false));
    }

    private void SetIndicator(bool on)
    {
        if (openIndicator != null) openIndicator.SetIsOnWithoutNotify(on);
    }

    #endregion

    #region Dados

    /// <summary>0 = Geral, 1 = Puncher, 2 = Pusher, 3 = Adapter.</summary>
    public void ShowScope(int newScope) => ShowScope(newScope, true);

    private void ShowScope(int newScope, bool animateEntrance)
    {
        if (!refs.built) return;
        scope = Mathf.Clamp(newScope, 0, PlayerStats.ScopeCount - 1);
        ScopeStats stats = PlayerStats.Get(scope);
        Color accent = AccentFor(scope);

        UpdateTabs(accent);

        bool hasData = stats.HasData;
        refs.heroValues.SetActive(hasData);
        refs.heroEmpty.SetActive(!hasData);
        refs.heroEmptyText.text = scope == PlayerStats.Overall
            ? "NO STATS YET\n<size=60%><color=#" + Hex(labelColor) + ">Finish a song in any mode to see your progress here</color></size>"
            : "NO " + TabNames[scope] + " STATS YET\n<size=60%><color=#" + Hex(labelColor) + ">Play a song in " + TabNames[scope] + " mode to unlock them</color></size>";

        // Totais antigos (antes deste painel) nao tem partidas registradas: sem recorde ainda
        bool hasSessions = stats.sessions > 0;
        refs.recordsText.text = hasSessions
            ? "BEST RUN  <color=#" + Hex(valueColor) + ">" + FormatInt(stats.bestScore) + "</color>     "
              + "BEST ACCURACY  <color=#" + Hex(valueColor) + ">" + stats.bestAccuracy.ToString("0.#", Inv) + "%</color>"
            : "Records start with your next song";

        contentSequence?.Kill();
        contentSequence = DOTween.Sequence().SetUpdate(true).SetLink(gameObject);

        // Números: do valor mostrado para o novo
        TweenNumber(ref shownScore, stats.totalScore, v => refs.scoreValue.text = FormatInt(Mathf.RoundToInt(v)));
        TweenNumber(ref shownAccuracy, stats.Accuracy, v =>
        {
            refs.ringValue.text = Mathf.RoundToInt(v).ToString(Inv) + "<size=55%>%</size>";
            refs.ringFill.fillAmount = Mathf.Clamp01(v / 100f);
        });

        KpiValue(0, ref shownCalories, stats.calories, v => v.ToString("0.0", Inv) + "<size=55%><color=#" + Hex(labelColor) + "> kcal</color></size>", hasData);
        KpiValue(1, ref shownStreak, stats.bestStreak, v => FormatInt(Mathf.RoundToInt(v)), hasData);
        KpiValue(2, ref shownSessions, stats.sessions, v => FormatInt(Mathf.RoundToInt(v))
            + "<size=55%><color=#" + Hex(labelColor) + ">  " + stats.clears.ToString(Inv) + " cleared</color></size>", hasSessions);
        KpiValue(3, ref shownTime, stats.playSeconds, FormatTime, hasSessions);

        // Cores do escopo
        refs.ringFill.DOColor(accent, 0.25f).SetUpdate(true);
        refs.rankingIcon.DOColor(accent, 0.25f).SetUpdate(true);
        foreach (KpiRefs k in refs.kpis)
        {
            k.icon.DOColor(accent, 0.25f).SetUpdate(true);
            k.badge.DOColor(WithAlpha(accent, 0.16f), 0.25f).SetUpdate(true);
        }

        UpdateRanking(stats, accent);

        if (animateEntrance) PlayEntrance();
    }

    private void TweenNumber(ref float shown, float target, Action<float> apply)
    {
        float from = shown;
        shown = target;
        apply(from);
        contentSequence.Join(DOTween.To(() => from, v => { from = v; apply(v); }, target, countDuration).SetEase(Ease.OutCubic));
    }

    private void KpiValue(int index, ref float shown, float target, Func<float, string> format, bool hasData)
    {
        KpiRefs k = refs.kpis[index];
        if (!hasData)
        {
            shown = 0f;
            k.value.text = "<color=#" + Hex(labelColor) + ">-</color>";
            return;
        }
        TweenNumber(ref shown, target, v => k.value.text = format(v));
    }

    private void UpdateTabs(Color accent)
    {
        for (int i = 0; i < refs.tabs.Count; i++)
        {
            TabRefs tab = refs.tabs[i];
            bool active = i == scope;
            Color tabAccent = AccentFor(i);
            tab.background.DOKill();
            tab.label.DOKill();
            tab.background.DOColor(active ? tabAccent : tabIdleColor, 0.2f).SetUpdate(true);
            tab.label.DOColor(active ? ReadableOn(tabAccent) : labelColor, 0.2f).SetUpdate(true);
            if (tab.toggle != null) tab.toggle.SetIsOnWithoutNotify(active);
        }
    }

    private void UpdateRanking(ScopeStats stats, Color accent)
    {
        List<SongRecord> top = stats.TopSongs(RowCount);
        int best = top.Count > 0 ? Mathf.Max(1, top[0].bestScore) : 1;

        refs.rankingEmpty.gameObject.SetActive(top.Count == 0);
        refs.rankingEmpty.text = "Play songs to build your ranking";

        for (int i = 0; i < refs.rows.Count; i++)
        {
            RowRefs row = refs.rows[i];
            bool has = i < top.Count;
            row.root.gameObject.SetActive(has);
            if (!has) continue;

            SongRecord song = top[i];
            Color rankColor = i == 0 ? gold : i == 1 ? silver : i == 2 ? bronze : tabIdleColor;
            row.rankBadge.color = rankColor;
            row.rank.text = (i + 1).ToString(Inv);
            row.rank.color = i < 3 ? new Color(0.05f, 0.05f, 0.07f, 1f) : labelColor;
            row.name.text = song.song;
            row.accuracy.text = song.bestAccuracy.ToString("0", Inv) + "%";
            row.score.text = FormatInt(song.bestScore);
            row.barFill.color = WithAlpha(accent, 0.9f);

            float fill = Mathf.Clamp01((float)song.bestScore / best);
            row.barFill.fillAmount = 0f;
            contentSequence.Insert(0.15f + i * stagger, row.barFill.DOFillAmount(fill, countDuration).SetEase(Ease.OutCubic));
        }
    }

    private void PlayEntrance()
    {
        // Cascata: score, cards, ranking — o olhar segue a ordem de importância
        var items = new List<Transform> { refs.hero };
        foreach (KpiRefs k in refs.kpis) items.Add(k.root);
        items.Add(refs.rankingHeader);
        foreach (RowRefs r in refs.rows) if (r.root.gameObject.activeSelf) items.Add(r.root);

        for (int i = 0; i < items.Count; i++)
        {
            Transform t = items[i];
            t.DOKill();
            t.localScale = Vector3.one * 0.85f;
            contentSequence.Insert(i * stagger, t.DOScale(1f, 0.35f).SetEase(Ease.OutBack, 1.6f));
        }

        if (refs.group != null)
        {
            refs.group.alpha = 0.3f;
            contentSequence.Insert(0f, refs.group.DOFade(1f, 0.2f));
        }
    }

    private Color AccentFor(int scopeIndex)
    {
        if (scopeIndex <= 0) return overallColor;
        if (modeSource != null)
        {
            foreach (MainButton b in modeSource.mainButtons)
                if (b != null && string.Equals(b.name, ModeNames[scopeIndex], StringComparison.OrdinalIgnoreCase))
                    return WithAlpha(b.ButtonColor, 1f);
        }
        int i = scopeIndex - 1;
        return i < fallbackModeColors.Length ? fallbackModeColors[i] : overallColor;
    }

    #endregion

    #region Binding (eventos dos botões criados por código)

    private void Bind()
    {
        if (bound || !refs.built) return;
        bound = true;

        for (int i = 0; i < refs.tabs.Count; i++)
        {
            int index = i;
            TabRefs tab = refs.tabs[i];
            if (tab.feedback != null) tab.feedback.Configure(buttonStyle, new Vector4(0.06f, 0.15f, 0.06f, 0.15f), AccentFor(i), true, tab.toggle);
            AddPress(tab.trigger, () => ShowScope(index));
        }
        AddPress(refs.closeTrigger, Close);
    }

    private void AddPress(EventTrigger trigger, Action action)
    {
        if (trigger == null) return;
        var entry = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
        entry.callback.AddListener(_ =>
        {
            if (clickAudio != null) clickAudio.Play();
            action();
        });
        trigger.triggers.Add(entry);
    }

    #endregion

    #region Build (layout)

    [ContextMenu("Build Layout")]
    public void Build()
    {
        if (contentRoot == null) return;

        Transform old = contentRoot.Find("AnalyticsContent");
        if (old != null)
        {
            if (Application.isPlaying) Destroy(old.gameObject);
            else DestroyImmediate(old.gameObject);
        }

        refs = new Refs();
        RectTransform root = NewRect("AnalyticsContent", contentRoot, Vector2.zero, new Vector2(10f, 15f));
        refs.root = root;
        refs.group = root.gameObject.AddComponent<CanvasGroup>();

        if (headerTitle != null) headerTitle.text = headerText;

        BuildTabs(root);
        BuildHero(root);
        BuildKpis(root);
        BuildRanking(root);
        BuildClose(root);

        refs.built = true;
    }

    private void BuildTabs(RectTransform root)
    {
        const float width = 2.2f, height = 0.95f, gap = 0.18f;
        float total = width * 4f + gap * 3f;
        for (int i = 0; i < 4; i++)
        {
            float x = -total * 0.5f + width * 0.5f + i * (width + gap);
            RectTransform rt = NewRect("Tab_" + TabNames[i], root, new Vector2(x, 5.75f), new Vector2(width, height));
            Image bg = AddImage(rt, roundedSprite, tabIdleColor, true, 200f);
            bg.raycastTarget = true;
            TextMeshProUGUI label = NewText("Label", rt, TabNames[i], 0.27f, labelColor, TextAlignmentOptions.Center, true, Vector2.zero, new Vector2(width, height));

            var toggle = rt.gameObject.AddComponent<Toggle>();
            toggle.transition = Selectable.Transition.None;
            toggle.interactable = false; // estado visual apenas; o toque vem do EventTrigger

            var tab = new TabRefs
            {
                background = bg,
                label = label,
                toggle = toggle,
                trigger = rt.gameObject.AddComponent<EventTrigger>(),
                feedback = rt.gameObject.AddComponent<MenuPokeFeedback>()
            };
            refs.tabs.Add(tab);
        }
    }

    private void BuildHero(RectTransform root)
    {
        RectTransform hero = Card("Hero", root, new Vector2(0f, 3.25f), new Vector2(9.4f, 3.2f));
        refs.hero = hero;

        RectTransform values = NewRect("Values", hero, Vector2.zero, new Vector2(9.4f, 3.2f));
        refs.heroValues = values.gameObject;
        NewText("ScoreLabel", values, "TOTAL SCORE", 0.24f, labelColor, TextAlignmentOptions.Left, true, new Vector2(-1.75f, 0.95f), new Vector2(5f, 0.45f));
        refs.scoreValue = NewText("ScoreValue", values, "0", 1.0f, valueColor, TextAlignmentOptions.Left, true, new Vector2(-1.75f, 0.05f), new Vector2(5f, 1.2f));
        refs.recordsText = NewText("Records", values, "", 0.2f, labelColor, TextAlignmentOptions.Left, true, new Vector2(-1.75f, -0.95f), new Vector2(5f, 0.45f));

        // Anel de precisão
        RectTransform ring = NewRect("AccuracyRing", values, new Vector2(2.85f, 0.1f), new Vector2(2.55f, 2.55f));
        Image ringBg = AddImage(ring, ringSprite, new Color(1f, 1f, 1f, 0.1f), false, 1f);
        ringBg.raycastTarget = false;
        RectTransform fillRt = NewRect("Fill", ring, Vector2.zero, new Vector2(2.55f, 2.55f));
        Image fill = AddImage(fillRt, ringSprite, overallColor, false, 1f);
        fill.type = Image.Type.Filled;
        fill.fillMethod = Image.FillMethod.Radial360;
        fill.fillOrigin = (int)Image.Origin360.Top;
        fill.fillClockwise = true;
        fill.fillAmount = 0f;
        refs.ringFill = fill;
        refs.ringValue = NewText("Value", ring, "0%", 0.62f, valueColor, TextAlignmentOptions.Center, true, new Vector2(0f, 0.12f), new Vector2(2f, 0.8f));
        NewText("Label", ring, "ACCURACY", 0.17f, labelColor, TextAlignmentOptions.Center, true, new Vector2(0f, -0.45f), new Vector2(2f, 0.35f));

        RectTransform empty = NewRect("Empty", hero, Vector2.zero, new Vector2(9.4f, 3.2f));
        refs.heroEmpty = empty.gameObject;
        refs.heroEmptyText = NewText("Text", empty, "", 0.42f, valueColor, TextAlignmentOptions.Center, true, Vector2.zero, new Vector2(8.6f, 2.6f));
        refs.heroEmptyText.textWrappingMode = TextWrappingModes.Normal;
        empty.gameObject.SetActive(false);
    }

    private void BuildKpis(RectTransform root)
    {
        var defs = new (string name, Sprite icon, string label, Vector2 pos)[]
        {
            ("Calories", iconCalories, "CALORIES BURNED", new Vector2(-2.4f, 0.85f)),
            ("Streak", iconStreak, "BEST STREAK", new Vector2(2.4f, 0.85f)),
            ("Sessions", iconSessions, "SONGS PLAYED", new Vector2(-2.4f, -0.75f)),
            ("Time", iconTime, "PLAY TIME", new Vector2(2.4f, -0.75f)),
        };

        foreach (var d in defs)
        {
            RectTransform card = Card("Kpi_" + d.name, root, d.pos, new Vector2(4.6f, 1.45f));
            RectTransform badgeRt = NewRect("Badge", card, new Vector2(-1.65f, 0f), new Vector2(1f, 1f));
            Image badge = AddImage(badgeRt, circleSprite, WithAlpha(overallColor, 0.16f), false, 1f);
            RectTransform iconRt = NewRect("Icon", badgeRt, Vector2.zero, new Vector2(0.6f, 0.6f));
            Image icon = AddImage(iconRt, d.icon, overallColor, false, 1f);
            icon.preserveAspect = true;

            refs.kpis.Add(new KpiRefs
            {
                root = card,
                badge = badge,
                icon = icon,
                value = NewText("Value", card, "0", 0.5f, valueColor, TextAlignmentOptions.Left, true, new Vector2(0.4f, 0.18f), new Vector2(3.1f, 0.65f)),
                label = NewText("Label", card, d.label, 0.18f, labelColor, TextAlignmentOptions.Left, true, new Vector2(0.4f, -0.36f), new Vector2(3.1f, 0.4f)),
            });
        }
    }

    private void BuildRanking(RectTransform root)
    {
        RectTransform header = NewRect("RankingHeader", root, new Vector2(0f, -1.95f), new Vector2(9.4f, 0.6f));
        refs.rankingHeader = header;
        RectTransform iconRt = NewRect("Icon", header, new Vector2(-4.45f, 0f), new Vector2(0.5f, 0.5f));
        refs.rankingIcon = AddImage(iconRt, iconTrophy, overallColor, false, 1f);
        refs.rankingIcon.preserveAspect = true;
        NewText("Title", header, "TOP SONGS", 0.3f, valueColor, TextAlignmentOptions.Left, true, new Vector2(-1.65f, 0f), new Vector2(5f, 0.6f));
        NewText("Caption", header, "ACC     BEST SCORE", 0.16f, labelColor, TextAlignmentOptions.Right, true, new Vector2(2.95f, 0f), new Vector2(3.5f, 0.5f));

        for (int i = 0; i < RowCount; i++)
        {
            RectTransform row = Card("Row" + (i + 1), root, new Vector2(0f, -2.75f - i * 0.9f), new Vector2(9.4f, 0.8f), 0.6f);

            RectTransform badgeRt = NewRect("Rank", row, new Vector2(-4.25f, 0f), new Vector2(0.6f, 0.6f));
            Image badge = AddImage(badgeRt, circleSprite, gold, false, 1f);
            TextMeshProUGUI rank = NewText("Number", badgeRt, (i + 1).ToString(Inv), 0.28f, Color.black, TextAlignmentOptions.Center, true, Vector2.zero, new Vector2(0.6f, 0.6f));

            TextMeshProUGUI name = NewText("Name", row, "Song", 0.26f, valueColor, TextAlignmentOptions.Left, true, new Vector2(-1.4f, 0.06f), new Vector2(4.9f, 0.5f));
            name.overflowMode = TextOverflowModes.Ellipsis;

            RectTransform barBg = NewRect("Bar", row, new Vector2(-1.4f, -0.27f), new Vector2(4.9f, 0.07f));
            AddImage(barBg, roundedSprite, new Color(1f, 1f, 1f, 0.08f), true, 2000f);
            RectTransform barFillRt = NewRect("Fill", barBg, Vector2.zero, new Vector2(4.9f, 0.07f));
            Image barFill = AddImage(barFillRt, whiteSprite, overallColor, false, 1f);
            barFill.type = Image.Type.Filled;
            barFill.fillMethod = Image.FillMethod.Horizontal;
            barFill.fillOrigin = (int)Image.OriginHorizontal.Left;

            refs.rows.Add(new RowRefs
            {
                root = row,
                rankBadge = badge,
                rank = rank,
                name = name,
                barFill = barFill,
                accuracy = NewText("Accuracy", row, "0%", 0.22f, labelColor, TextAlignmentOptions.Right, true, new Vector2(1.95f, 0f), new Vector2(1.1f, 0.5f)),
                score = NewText("Score", row, "0", 0.3f, valueColor, TextAlignmentOptions.Right, true, new Vector2(3.65f, 0f), new Vector2(1.9f, 0.6f)),
            });
        }

        refs.rankingEmpty = NewText("Empty", root, "", 0.24f, labelColor, TextAlignmentOptions.Center, true, new Vector2(0f, -4.3f), new Vector2(8.6f, 1f));
    }

    private void BuildClose(RectTransform root)
    {
        RectTransform rt = NewRect("Close", root, new Vector2(4.45f, 6.98f), new Vector2(0.85f, 0.85f));
        Image bg = AddImage(rt, circleSprite, new Color(0.12f, 0.12f, 0.15f, 1f), false, 1f);
        bg.raycastTarget = true;
        RectTransform iconRt = NewRect("Icon", rt, Vector2.zero, new Vector2(0.45f, 0.45f));
        Image icon = AddImage(iconRt, iconClose, new Color(0.85f, 0.87f, 0.92f, 1f), false, 1f);
        icon.preserveAspect = true;
        refs.closeTrigger = rt.gameObject.AddComponent<EventTrigger>();
        var feedback = rt.gameObject.AddComponent<MenuPokeFeedback>();
        feedback.Configure(buttonStyle, new Vector4(0.15f, 0.15f, 0.15f, 0.15f), new Color(1f, 1f, 1f, 1f), true);
    }

    private RectTransform Card(string name, RectTransform parent, Vector2 pos, Vector2 size, float alpha = 1f)
    {
        RectTransform border = NewRect(name, parent, pos, size);
        AddImage(border, roundedSprite, WithAlpha(cardBorderColor, cardBorderColor.a * alpha), true, 150f);
        RectTransform fill = NewRect("Fill", border, Vector2.zero, size - new Vector2(0.08f, 0.08f));
        AddImage(fill, roundedSprite, WithAlpha(cardColor, cardColor.a * alpha), true, 150f);
        return border;
    }

    private static RectTransform NewRect(string name, Transform parent, Vector2 pos, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        rt.localScale = Vector3.one;
        rt.localRotation = Quaternion.identity;
        return rt;
    }

    private static Image AddImage(RectTransform rt, Sprite sprite, Color color, bool sliced, float ppuMultiplier)
    {
        Image img = rt.gameObject.AddComponent<Image>();
        img.sprite = sprite;
        img.color = color;
        img.raycastTarget = false;
        if (sliced && sprite != null)
        {
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = ppuMultiplier;
        }
        return img;
    }

    private TextMeshProUGUI NewText(string name, Transform parent, string text, float size, Color color,
        TextAlignmentOptions align, bool bold, Vector2 pos, Vector2 box)
    {
        RectTransform rt = NewRect(name, parent, pos, box);
        var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
        if (font != null) t.font = font;
        t.text = text;
        t.fontSize = size;
        t.color = color;
        t.alignment = align;
        t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.overflowMode = TextOverflowModes.Overflow;
        t.raycastTarget = false;
        t.richText = true;
        t.margin = Vector4.zero;
        return t;
    }

    #endregion

    #region Formatação

    private static string FormatInt(int value) => value.ToString("N0", Inv);

    private static string FormatTime(float seconds)
    {
        int s = Mathf.Max(0, Mathf.RoundToInt(seconds));
        if (s < 60) return s + "<size=55%>s</size>";
        if (s < 3600) return (s / 60) + "<size=55%>m</size> " + (s % 60).ToString("00", Inv) + "<size=55%>s</size>";
        return (s / 3600) + "<size=55%>h</size> " + (s % 3600 / 60).ToString("00", Inv) + "<size=55%>m</size>";
    }

    private static Color WithAlpha(Color c, float a) { c.a = a; return c; }

    // Texto escuro em cor clara, branco em cor escura (contraste da aba ativa)
    private static Color ReadableOn(Color background)
    {
        float luminance = 0.2126f * background.r + 0.7152f * background.g + 0.0722f * background.b;
        return luminance > 0.45f ? new Color(0.04f, 0.04f, 0.06f, 1f) : Color.white;
    }
    private static string Hex(Color c) => ColorUtility.ToHtmlStringRGBA(c);

    #endregion
}

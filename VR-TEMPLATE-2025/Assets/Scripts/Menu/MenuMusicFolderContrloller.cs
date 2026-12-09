using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

public class MenuMusicFolderContrloller : MonoBehaviour
{
    private const string OpenFolderKey = "OpenFolder";

    [SerializeField] private Transform foldersRoot;
    [SerializeField] private List<GameObject> folders = new List<GameObject>();

    [SerializeField] private int currentIndex = 0;

    // Quantidade de pastas liberadas (1 = apenas a primeira)
    [SerializeField] private int openFolder = 1;

    [Header("Indicadores")]
    [SerializeField] private Image indicatorPrefab;
    [SerializeField] private Transform indicatorsParent;
    [SerializeField] private Transform indicatorsStart;
    [SerializeField] private Transform indicatorsEnd;
    [SerializeField] private MenuMainButton menuMainButton;
    [SerializeField] private Color selectedColor = Color.white;
    [SerializeField] private Color unselectedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
    [SerializeField] private Color lockedColor = new Color(0.35f, 0.35f, 0.35f, 1f);
    [SerializeField] private float selectedScale = 1.2f;
    [SerializeField] private float unselectedScale = 0.8f;
    [SerializeField] private float tweenDuration = 0.25f;

    [Header("Setas (albuns)")]
    [Tooltip("Botao redondo de voltar album. Fica apagado quando so ha um album liberado.")]
    [SerializeField] private CanvasGroup previousArrow;
    [SerializeField] private CanvasGroup nextArrow;
    [SerializeField, Range(0f, 1f)] private float disabledArrowAlpha = 0.3f;

    private readonly List<Image> indicators = new List<Image>();

    public int CurrentIndex => currentIndex;
    public int OpenFolder => openFolder;

    void Awake()
    {
        CollectFolders();
        openFolder = Mathf.Clamp(PlayerPrefs.GetInt(OpenFolderKey, 1), 1, Mathf.Max(1, folders.Count));
        currentIndex = 0;
        CreateIndicators();
        RefreshFolders(false);
    }

    void OnEnable()
    {
        MenuMainButton.OnMainButtonChanged += HandleMainButtonChanged;

        if (menuMainButton != null && menuMainButton.CurrentButton != null)
        {
            selectedColor = menuMainButton.CurrentButton.ButtonColor;
            RefreshIndicators(false);
        }
    }

    void OnDisable()
    {
        MenuMainButton.OnMainButtonChanged -= HandleMainButtonChanged;
    }

    private void HandleMainButtonChanged(MainButton newActiveButton)
    {
        if (newActiveButton == null) return;

        selectedColor = newActiveButton.ButtonColor;
        RefreshIndicators(true);
    }

    private void CollectFolders()
    {
        folders.Clear();
        if (foldersRoot == null) return;

        foreach (Transform child in foldersRoot)
            folders.Add(child.gameObject);
    }

    private int AccessibleCount => Mathf.Min(openFolder, folders.Count);

    public void NextFolder()
    {
        if (AccessibleCount <= 1) { ShakeArrow(nextArrow); return; }

        currentIndex++;
        if (currentIndex >= AccessibleCount)
            currentIndex = 0;

        RefreshFolders();
    }

    public void PreviousFolder()
    {
        if (AccessibleCount <= 1) { ShakeArrow(previousArrow); return; }

        currentIndex--;
        if (currentIndex < 0)
            currentIndex = AccessibleCount - 1;

        RefreshFolders();
    }

    public void UnlockNextFolder()
    {
        if (openFolder >= folders.Count) return;

        openFolder++;
        PlayerPrefs.SetInt(OpenFolderKey, openFolder);
        PlayerPrefs.Save();

        RefreshIndicators(true);
        RefreshArrows();
    }

    // Chamado pelo MusicFolderProgress: define quantos folders estao liberados com base nas musicas concluidas
    public void SetOpenFolder(int count)
    {
        count = Mathf.Clamp(count, 1, Mathf.Max(1, folders.Count));
        if (count == openFolder) return;

        openFolder = count;
        PlayerPrefs.SetInt(OpenFolderKey, openFolder);
        PlayerPrefs.Save();

        if (currentIndex >= AccessibleCount)
            currentIndex = 0;

        RefreshFolders(false);
    }

    public void CreateIndicators()
    {
        foreach (Image indicator in indicators)
        {
            if (indicator != null)
            {
                indicator.transform.DOKill();
                indicator.DOKill();
                Destroy(indicator.gameObject);
            }
        }
        indicators.Clear();

        if (indicatorPrefab == null || indicatorsStart == null || indicatorsEnd == null) return;

        Transform parent = indicatorsParent != null ? indicatorsParent : indicatorsStart.parent;

        for (int i = 0; i < folders.Count; i++)
        {
            float t = folders.Count > 1 ? (float)i / (folders.Count - 1) : 0.5f;

            Image indicator = Instantiate(indicatorPrefab, parent);
            indicator.transform.position = Vector3.Lerp(indicatorsStart.position, indicatorsEnd.position, t);
            indicators.Add(indicator);
        }
    }

    private void RefreshFolders(bool animate = true)
    {
        for (int i = 0; i < folders.Count; i++)
        {
            if (folders[i] != null)
                folders[i].SetActive(i == currentIndex);
        }

        RefreshIndicators(animate);
        RefreshArrows();
    }

    // Sem outro album para ir: setas apagadas (o jogador ve que nao ha para onde ir)
    private void RefreshArrows()
    {
        float alpha = AccessibleCount > 1 ? 1f : disabledArrowAlpha;
        if (previousArrow != null) previousArrow.alpha = alpha;
        if (nextArrow != null) nextArrow.alpha = alpha;
    }

    // Toque numa seta sem destino: balanca de lado ("nao"), em vez de nao responder
    private void ShakeArrow(CanvasGroup arrow)
    {
        if (arrow == null) return;
        Transform icon = arrow.transform.childCount > 0 ? arrow.transform.GetChild(arrow.transform.childCount - 1) : arrow.transform;
        icon.DOKill(true);
        icon.DOPunchPosition(Vector3.right * 0.15f, 0.35f, 12, 0.6f).SetUpdate(true);
    }

    private void RefreshIndicators(bool animate)
    {
        for (int i = 0; i < indicators.Count; i++)
        {
            Image indicator = indicators[i];
            if (indicator == null) continue;

            bool selected = i == currentIndex;
            bool locked = i >= AccessibleCount;
            Color color = selected ? selectedColor : locked ? lockedColor : unselectedColor;
            Vector3 scale = Vector3.one * (selected ? selectedScale : unselectedScale);

            indicator.transform.DOKill();
            indicator.DOKill();

            if (animate)
            {
                indicator.transform.DOScale(scale, tweenDuration).SetEase(Ease.OutBack);
                indicator.DOColor(color, tweenDuration);
            }
            else
            {
                indicator.transform.localScale = scale;
                indicator.color = color;
            }
        }
    }
}

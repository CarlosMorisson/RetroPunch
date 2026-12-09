using System.Collections.Generic;
using UnityEngine;

// Guarda (PlayerPrefs) se o tutorial de cada game type ja foi concluido.
// Enquanto o tutorial do game type escolhido nao foi concluido, o StageLoadController fica com IsTutorial = true
// (a partida comeca pelo tutorial); depois de concluido, IsTutorial fica false.
//
// O tutorial so e marcado como concluido quando o jogador TERMINA o tutorial (TutorialController chama MarkCompleted).
// Se sair no meio, ele aparece de novo na proxima vez que escolher esse modo.
public class TutorialProgress : MonoBehaviour
{
    public static TutorialProgress Instance { get; private set; }

    // Mesmos nomes dos botoes do menu (MainButton.name) usados pelo StageLoadController.
    public const string PUNCHER_NAME = "puncher";
    public const string PUSHER_NAME = "pusher";
    public const string SHOOTER_NAME = "shooter";

    private const string PREFS_PREFIX = "TutorialCompleted_";

    [Tooltip("Toggle do tutorial no menu (opcional). Vazio = procura o MenuSetDifficulty da cena.")]
    [SerializeField] private MenuSetDifficulty tutorialToggleOwner;

    private void Awake()
    {
        Instance = this;
        if (tutorialToggleOwner == null)
            tutorialToggleOwner = FindFirstObjectByType<MenuSetDifficulty>(FindObjectsInactive.Include);
    }

    private void OnEnable()
    {
        MenuMainButton.OnMainButtonChanged += HandleModeChanged;
    }

    private void OnDisable()
    {
        MenuMainButton.OnMainButtonChanged -= HandleModeChanged;
    }

    private void Start()
    {
        UpdateStageTutorial();
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    #region API estatica (funciona em qualquer cena)

    public static bool IsTutorialCompleted(GameType gameType) => IsCompletedByName(GetName(gameType));

    private static bool IsCompletedByName(string gameTypeName) =>
        PlayerPrefs.GetInt(PREFS_PREFIX + gameTypeName, 0) == 1;

    /// <summary>Salva o tutorial deste game type como concluido.</summary>
    public static void MarkCompleted(GameType gameType)
    {
        string key = GetName(gameType);
        PlayerPrefs.SetInt(PREFS_PREFIX + key, 1);
        PlayerPrefs.Save();
        Debug.Log($"[TutorialProgress] Tutorial concluido: {key}");
    }

    /// <summary>Apaga o progresso dos tutoriais (todos os modos voltam a abrir com tutorial).</summary>
    [ContextMenu("Reset Tutorials")]
    public void ResetAll()
    {
        foreach (string key in new[] { PUNCHER_NAME, PUSHER_NAME, SHOOTER_NAME })
            PlayerPrefs.DeleteKey(PREFS_PREFIX + key);
        PlayerPrefs.Save();
        UpdateStageTutorial();
        Debug.Log("[TutorialProgress] Tutoriais resetados.");
    }

    #endregion

    #region Compatibilidade (UnityEvents antigos)

    public void CompletePuncher() => CompleteAndRefresh(GameType.Punch);
    public void CompletePusher() => CompleteAndRefresh(GameType.Push);
    public void CompleteShooter() => CompleteAndRefresh(GameType.Shoot);

    // Conclui o tutorial do game type selecionado no menu (ultimo MainButton escolhido).
    public void Complete()
    {
        MainButton selected = MenuMainButton.SelectedButton;
        if (selected == null)
        {
            Debug.LogWarning("[TutorialProgress] Nenhum MainButton selecionado no menu.");
            return;
        }

        if (TryGetGameType(selected.name, out GameType gameType))
            CompleteAndRefresh(gameType);
    }

    private void CompleteAndRefresh(GameType gameType)
    {
        MarkCompleted(gameType);
        UpdateStageTutorial();
    }

    public bool IsCompleted(string gameTypeName) => IsCompletedByName(gameTypeName.ToLowerInvariant());
    public bool IsCompleted(GameType gameType) => IsTutorialCompleted(gameType);

    #endregion

    private void HandleModeChanged(MainButton button)
    {
        if (button == null || !TryGetGameType(button.name, out GameType gameType))
            return;

        // Usa o modo do botao (nao depende da ordem em que o StageLoadController recebe o evento)
        ApplyTutorial(gameType);
    }

    /// <summary>Marca o IsTutorial do StageLoadController de acordo com o game type atual.</summary>
    public void UpdateStageTutorial()
    {
        if (StageLoadController.Instance == null) return;
        ApplyTutorial(StageLoadController.Instance.gameType);
    }

    private void ApplyTutorial(GameType gameType)
    {
        if (StageLoadController.Instance == null) return;

        bool needsTutorial = !IsTutorialCompleted(gameType);
        StageLoadController.Instance.IsTutorial = needsTutorial;

        // Mantem o toggle de tutorial do menu coerente (o jogador ainda pode ligar/desligar manualmente)
        if (tutorialToggleOwner != null && tutorialToggleOwner.TutorialToggle != null)
            tutorialToggleOwner.TutorialToggle.SetIsOnWithoutNotify(needsTutorial);
    }

    private static bool TryGetGameType(string buttonName, out GameType gameType)
    {
        switch (buttonName.ToLowerInvariant())
        {
            case PUNCHER_NAME: gameType = GameType.Punch; return true;
            case PUSHER_NAME: gameType = GameType.Push; return true;
            case SHOOTER_NAME: gameType = GameType.Shoot; return true;
            default: gameType = GameType.Punch; return false;
        }
    }

    private static string GetName(GameType gameType)
    {
        switch (gameType)
        {
            case GameType.Push: return PUSHER_NAME;
            case GameType.Shoot: return SHOOTER_NAME;
            case GameType.Punch:
            default: return PUNCHER_NAME;
        }
    }
}

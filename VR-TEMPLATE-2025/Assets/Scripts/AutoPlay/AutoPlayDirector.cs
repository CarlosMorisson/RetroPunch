using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Inputs;

/// <summary>
/// Prepara a AutoPlayScene: escolhe música/modo/dificuldade, tira o XR Origin do controle do headset
/// (o bot move cabeça e mãos) e força as mãos de controle (sem hand tracking).
/// Roda antes de tudo para que o StageLoadController já resolva o beatmap com essas escolhas.
/// </summary>
[DefaultExecutionOrder(-1000)]
public class AutoPlayDirector : MonoBehaviour
{
    [Header("Partida")]
    [Tooltip("Sobrescreve a música/modo/dificuldade do StageLoadController. Desligue para usar o que veio do menu.")]
    public bool overrideStage = true;
    public AudioClip music;
    public GameType gameType = GameType.Punch;
    public Difficulty difficulty = Difficulty.Normal;
    [Tooltip("Tutorial desligado: a partida começa direto.")]
    public bool forceNoTutorial = true;

    [Header("Rig")]
    public Transform xrOrigin;
    public Transform head;
    public Transform leftController;
    public Transform rightController;
    [Tooltip("Objetos de hand tracking que ficam desligados (o bot usa as mãos de controle).")]
    public List<GameObject> disableObjects = new List<GameObject>();

    [Header("Componentes")]
    public AutoPlayBot bot;
    public AutoPlayCamera recordingCamera;
    public AutoPlayAvatar avatar;

    private void Awake()
    {
        ApplyStage();
        TakeOverRig();
        WireComponents();
    }

    private void ApplyStage()
    {
        if (!overrideStage)
            return;

        // Se veio do menu já existe a instância (DontDestroyOnLoad); senão é a da própria cena, que ainda não rodou o Awake
        StageLoadController stage = StageLoadController.Instance != null
            ? StageLoadController.Instance
            : FindFirstObjectByType<StageLoadController>();

        if (stage == null)
        {
            Debug.LogWarning("[AutoPlay] Nenhum StageLoadController na cena.");
            return;
        }

        stage.gameType = gameType;
        stage.difficulty = difficulty;
        if (stage.Difficulties != null && stage.Difficulties.Count > (int)difficulty)
            stage.CurrentDifficulty = stage.Difficulties[(int)difficulty];
        if (forceNoTutorial)
            stage.IsTutorial = false;
        if (stage.CurrentColor == null && stage.RandomColors != null && stage.RandomColors.Count > 0)
            stage.SortRandomColors();

        if (music != null)
        {
            if (StageLoadController.Instance == stage)
                stage.HandleMusicButton(music); // já inicializado: resolve o beatmap agora
            else
                stage.ChooseMusic = music;      // o Awake dele resolve o beatmap
        }

        Debug.Log($"[AutoPlay] {gameType} | {difficulty} | {(music != null ? music.name : stage.ChooseMusic != null ? stage.ChooseMusic.name : "sem música")}");
    }

    private void TakeOverRig()
    {
        // Sem isso o headset/controles (se conectados) brigariam com o bot pelos transforms
        foreach (Transform t in new[] { head, leftController, rightController })
        {
            if (t == null) continue;
            foreach (Behaviour behaviour in t.GetComponents<Behaviour>())
            {
                if (behaviour != null && behaviour.GetType().Name.Contains("TrackedPoseDriver"))
                    behaviour.enabled = false;
            }
        }

        // O XRInputModalityManager liga/desliga mãos e controles conforme o que está rastreado
        foreach (XRInputModalityManager manager in FindObjectsByType<XRInputModalityManager>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            manager.enabled = false;

        foreach (GameObject go in disableObjects)
            if (go != null) go.SetActive(false);

        if (leftController != null) leftController.gameObject.SetActive(true);
        if (rightController != null) rightController.gameObject.SetActive(true);
    }

    private void WireComponents()
    {
        if (bot != null)
        {
            if (bot.head == null) bot.head = head;
            if (bot.leftHand == null) bot.leftHand = leftController;
            if (bot.rightHand == null) bot.rightHand = rightController;
        }

        if (recordingCamera != null)
        {
            if (recordingCamera.target == null) recordingCamera.target = head;
            if (recordingCamera.bot == null) recordingCamera.bot = bot;
        }

        if (avatar != null)
        {
            if (avatar.head == null) avatar.head = head;
            if (avatar.leftHand == null) avatar.leftHand = leftController;
            if (avatar.rightHand == null) avatar.rightHand = rightController;
            if (avatar.bot == null) avatar.bot = bot;
        }
    }
}

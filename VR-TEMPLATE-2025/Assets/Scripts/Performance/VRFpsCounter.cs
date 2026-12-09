using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.XR;

/// <summary>
/// Contador de FPS para ver dentro do VR: texto preso a camera, um pouco abaixo do centro da visao,
/// sempre desenhado por cima de tudo (shader TMP Overlay).
///
/// Se instala sozinho em qualquer cena (nao precisa colocar na cena) e se reconecta a camera
/// quando a cena muda. Para desligar, mude <see cref="Enabled"/> para false.
///
/// Mostra: FPS medio (janela de 0,5 s), tempo medio do frame, pior frame da janela e o refresh
/// alvo do headset. Cor: verde = no alvo, amarelo = ate 10% abaixo, vermelho = mais que isso.
/// Nao aloca memoria por frame (TMP SetText com argumentos numericos).
/// </summary>
public class VRFpsCounter : MonoBehaviour
{
    /// <summary>Desligue antes de publicar o jogo.</summary>
    public static bool Enabled = false;

    // Posicao em relacao a camera (metros): abaixo do centro, para nao atrapalhar o jogo.
    private static readonly Vector3 LocalOffset = new Vector3(0f, -0.24f, 0.7f);
    private const float FontSize = 0.26f;
    private const float SampleWindow = 0.5f;
    private const string OverlayShaderName = "TextMeshPro/Mobile/Distance Field Overlay";

    private TextMeshPro text;
    private Transform attachedCamera;

    private float windowTime;
    private int windowFrames;
    private float worstFrame;

    private float targetRate = 72f;
    private float nextRateCheck;
    private readonly List<XRDisplaySubsystem> displays = new List<XRDisplaySubsystem>();

    private static readonly Color Good = new Color(0.3f, 1f, 0.3f);
    private static readonly Color Warn = new Color(1f, 0.85f, 0.2f);
    private static readonly Color Bad = new Color(1f, 0.3f, 0.3f);

    private static VRFpsCounter instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Init()
    {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
        Install();
    }

    // Garantia extra: se o contador tiver sido destruido por algum motivo, recria ao carregar cena.
    private static void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        Install();
    }

    private static void Install()
    {
        if (!Enabled || instance != null)
            return;

        var go = new GameObject(nameof(VRFpsCounter));
        DontDestroyOnLoad(go);
        instance = go.AddComponent<VRFpsCounter>();
    }

    private void OnDestroy()
    {
        if (instance == this)
            instance = null;
    }

    private void Awake()
    {
        text = gameObject.AddComponent<TextMeshPro>();
        text.fontSize = FontSize;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.rectTransform.sizeDelta = new Vector2(0.6f, 0.15f);
        text.raycastTarget = false;

        // Overlay: ZTest Always, nunca fica escondido atras de cubos/predios.
        // (troca o shader antes de configurar o contorno, que fica no material)
        Shader overlay = Shader.Find(OverlayShaderName);
        if (overlay != null && text.fontSharedMaterial != null)
        {
            var mat = new Material(text.fontSharedMaterial) { shader = overlay };
            text.fontSharedMaterial = mat;
        }

        text.outlineWidth = 0.25f;
        text.outlineColor = Color.black;

        var r = GetComponent<MeshRenderer>();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;

        text.SetText("-- FPS");
    }

    private void LateUpdate()
    {
        if (!Enabled)
        {
            gameObject.SetActive(false);
            return;
        }

        FindCamera();
        FollowCamera();
        Sample();
    }

    // NAO vira filho da camera: se fosse, sairia do DontDestroyOnLoad e seria destruido junto com o
    // rig XR quando a cena troca (era o motivo de so aparecer no Menu). Em vez disso segue a camera.
    private void FindCamera()
    {
        if (attachedCamera != null && attachedCamera.gameObject.activeInHierarchy)
            return;

        Camera cam = Camera.main;
        if (cam == null)
            return;

        attachedCamera = cam.transform;
        gameObject.layer = cam.gameObject.layer;
    }

    private void FollowCamera()
    {
        if (attachedCamera == null)
            return;

        transform.SetPositionAndRotation(
            attachedCamera.TransformPoint(LocalOffset),
            attachedCamera.rotation);
    }

    // Reposiciona logo antes de renderizar a camera, depois da pose final do headset, para o texto
    // ficar travado na cabeca sem tremer/atrasar.
    private void OnEnable()
    {
        UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
    }

    private void OnDisable()
    {
        UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
    }

    private void OnBeginCameraRendering(UnityEngine.Rendering.ScriptableRenderContext context, Camera cam)
    {
        if (attachedCamera != null && cam.transform == attachedCamera)
            FollowCamera();
    }

    private void Sample()
    {
        float dt = Time.unscaledDeltaTime;
        windowTime += dt;
        windowFrames++;
        if (dt > worstFrame)
            worstFrame = dt;

        if (windowTime < SampleWindow)
            return;

        UpdateTargetRate();

        float fps = windowFrames / windowTime;
        float avgMs = windowTime * 1000f / windowFrames;
        float minFps = worstFrame > 0f ? 1f / worstFrame : fps;

        text.color = fps >= targetRate * 0.97f ? Good : fps >= targetRate * 0.9f ? Warn : Bad;
        text.SetText("{0:0} FPS  {1:1} ms\nmin {2:0}  alvo {3:0}", fps, avgMs, minFps, targetRate);

        windowTime = 0f;
        windowFrames = 0;
        worstFrame = 0f;
    }

    private void UpdateTargetRate()
    {
        if (Time.unscaledTime < nextRateCheck)
            return;
        nextRateCheck = Time.unscaledTime + 2f;

        SubsystemManager.GetSubsystems(displays);
        for (int i = 0; i < displays.Count; i++)
        {
            if (displays[i].running && displays[i].TryGetDisplayRefreshRate(out float rate) && rate > 1f)
            {
                targetRate = rate;
                return;
            }
        }

        // Sem headset (Editor sem Link): usa o refresh do monitor.
        double screenRate = Screen.currentResolution.refreshRateRatio.value;
        if (screenRate > 1.0)
            targetRate = (float)screenRate;
    }
}

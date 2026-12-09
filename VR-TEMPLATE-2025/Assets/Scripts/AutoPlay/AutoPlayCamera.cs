using System;
using System.Collections.Generic;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Câmera de gravação em terceira pessoa. Fica atrás/ao lado do jogador e alterna entre planos
/// com transição suave. Os planos são definidos no espaço do jogador (frente = de onde vêm os cubos).
///
/// Atalhos no Play Mode: 1-9 escolhem o plano, C liga/desliga a troca automática, H esconde o overlay.
/// </summary>
[RequireComponent(typeof(Camera))]
public class AutoPlayCamera : MonoBehaviour
{
    [Serializable]
    public class Shot
    {
        public string name = "Shot";
        [Tooltip("Posição da câmera relativa ao jogador (x = direita, y = cima, z = frente).")]
        public Vector3 offset = new Vector3(0.6f, 0.5f, -2.2f);
        [Tooltip("Ponto olhado relativo ao jogador.")]
        public Vector3 lookOffset = new Vector3(0f, -0.2f, 2f);
        public float fieldOfView = 55f;
        [Tooltip("Graus/s de órbita ao redor do jogador durante o plano (0 = parado).")]
        public float orbitSpeed;
    }

    [Header("Alvo")]
    [Tooltip("Cabeça do jogador (Main Camera do XR Origin).")]
    public Transform target;
    [Tooltip("Bot que define a frente do jogador e avisa os acertos (opcional).")]
    public AutoPlayBot bot;

    [Header("Planos")]
    public List<Shot> shots = new List<Shot>
    {
        new Shot { name = "Atrás (ombro)", offset = new Vector3(0.55f, 0.35f, -1.9f), lookOffset = new Vector3(0f, -0.25f, 2.5f), fieldOfView = 58f },
        new Shot { name = "Lateral", offset = new Vector3(2.4f, 0.1f, 0.6f), lookOffset = new Vector3(0f, -0.35f, 0.9f), fieldOfView = 50f },
        new Shot { name = "Aberto alto", offset = new Vector3(-1.2f, 1.6f, -3.2f), lookOffset = new Vector3(0f, -0.4f, 3f), fieldOfView = 60f },
        new Shot { name = "Órbita", offset = new Vector3(0f, 0.4f, -2.6f), lookOffset = new Vector3(0f, -0.3f, 1f), fieldOfView = 55f, orbitSpeed = 9f },
        new Shot { name = "Frontal baixo", offset = new Vector3(-0.9f, -0.6f, 3.2f), lookOffset = new Vector3(0f, -0.2f, 0f), fieldOfView = 50f },
    };
    public int startShot;

    [Header("Troca Automática")]
    public bool autoCycle = true;
    public float shotDuration = 9f;
    public bool randomOrder = false;

    [Header("Suavização")]
    public float positionSmoothTime = 0.6f;
    public float rotationSharpness = 4f;
    public float fovSmoothTime = 0.6f;
    [Tooltip("Ignora o balanço rápido da cabeça (segue só o corpo).")]
    public float targetSmoothTime = 0.35f;

    [Header("Impacto")]
    public bool shakeOnHit = true;
    public float shakeAmount = 0.035f;
    public float shakeDuration = 0.18f;

    [Header("Overlay")]
    public bool showOverlay = true;

    private Camera cam;
    private int current;
    private float shotTimer;
    private float orbitAngle;
    private Vector3 velocity;
    private float fovVelocity;
    private Vector3 smoothTarget, targetVelocity;
    private float shakeTime;

    private void Awake()
    {
        cam = GetComponent<Camera>();
        current = Mathf.Clamp(startShot, 0, Mathf.Max(0, shots.Count - 1));
    }

    private void OnEnable()
    {
        if (bot != null)
            bot.OnBotHit += HandleHit;
    }

    private void OnDisable()
    {
        if (bot != null)
            bot.OnBotHit -= HandleHit;
    }

    private void Start()
    {
        if (target != null)
            smoothTarget = target.position;
        SnapToShot();
    }

    private void HandleHit(Vector3 point)
    {
        if (shakeOnHit)
            shakeTime = shakeDuration;
    }

    public void SetShot(int index, bool snap = false)
    {
        if (shots.Count == 0) return;
        current = ((index % shots.Count) + shots.Count) % shots.Count;
        shotTimer = 0f;
        orbitAngle = 0f;
        if (snap) SnapToShot();
    }

    private Quaternion PlayerRotation
    {
        get
        {
            if (bot != null) return bot.PlayerRotation;
            if (target == null) return Quaternion.identity;
            Vector3 flat = Vector3.ProjectOnPlane(target.forward, Vector3.up);
            return Quaternion.LookRotation(flat.sqrMagnitude > 1e-4f ? flat : Vector3.forward);
        }
    }

    private void SnapToShot()
    {
        if (target == null || shots.Count == 0) return;
        ComputePose(shots[current], out Vector3 pos, out Quaternion rot);
        transform.SetPositionAndRotation(pos, rot);
        cam.fieldOfView = shots[current].fieldOfView;
        velocity = Vector3.zero;
    }

    private void ComputePose(Shot shot, out Vector3 position, out Quaternion rotation)
    {
        Quaternion basis = PlayerRotation * Quaternion.Euler(0f, orbitAngle, 0f);
        position = smoothTarget + basis * shot.offset;
        Vector3 look = smoothTarget + PlayerRotation * shot.lookOffset;
        rotation = Quaternion.LookRotation(look - position, Vector3.up);
    }

    private void HandleInput()
    {
#if ENABLE_INPUT_SYSTEM
        Keyboard kb = Keyboard.current;
        if (kb == null) return;
        for (int i = 0; i < Mathf.Min(9, shots.Count); i++)
        {
            if (kb[Key.Digit1 + i].wasPressedThisFrame)
            {
                SetShot(i);
                autoCycle = false;
            }
        }
        if (kb.cKey.wasPressedThisFrame) autoCycle = !autoCycle;
        if (kb.hKey.wasPressedThisFrame) showOverlay = !showOverlay;
#endif
    }

    private void LateUpdate()
    {
        if (target == null || shots.Count == 0)
            return;

        HandleInput();

        float dt = Time.unscaledDeltaTime;
        smoothTarget = Vector3.SmoothDamp(smoothTarget, target.position, ref targetVelocity, targetSmoothTime, Mathf.Infinity, dt);

        if (autoCycle)
        {
            shotTimer += dt;
            if (shotTimer >= shotDuration)
                SetShot(randomOrder ? UnityEngine.Random.Range(0, shots.Count) : current + 1);
        }

        Shot shot = shots[current];
        orbitAngle += shot.orbitSpeed * dt;

        ComputePose(shot, out Vector3 desiredPos, out Quaternion desiredRot);
        Vector3 position = Vector3.SmoothDamp(transform.position, desiredPos, ref velocity, positionSmoothTime, Mathf.Infinity, dt);
        Quaternion rotation = Quaternion.Slerp(transform.rotation, desiredRot, 1f - Mathf.Exp(-rotationSharpness * dt));

        if (shakeTime > 0f)
        {
            shakeTime -= dt;
            float strength = shakeAmount * Mathf.Clamp01(shakeTime / shakeDuration);
            position += UnityEngine.Random.insideUnitSphere * strength;
        }

        transform.SetPositionAndRotation(position, rotation);
        cam.fieldOfView = Mathf.SmoothDamp(cam.fieldOfView, shot.fieldOfView, ref fovVelocity, fovSmoothTime, Mathf.Infinity, dt);
    }

    private void OnGUI()
    {
        if (!showOverlay || shots.Count == 0) return;
        GUI.Label(new Rect(12, 8, 900, 22),
            $"[AutoPlay] Plano {current + 1}/{shots.Count}: {shots[current].name}{(PointController.Instance != null ? $"  |  acertos {PointController.Instance.Accept}  erros {PointController.Instance.Errors}" : "")}   |  1-{Mathf.Min(9, shots.Count)} = plano  C = auto ({(autoCycle ? "on" : "off")})  H = esconder");
    }
}

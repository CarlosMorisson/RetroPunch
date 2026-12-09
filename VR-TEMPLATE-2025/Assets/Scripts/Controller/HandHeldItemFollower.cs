using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;

/// <summary>
/// Faz os itens segurados pela mão do hand tracking (raquete, taco, martelo, adaga...) seguirem a rotação REAL da mão.
///
/// Problemas que isso resolve:
/// 1. Os itens eram filhos do osso do pulso (L_Wrist/R_Wrist). A orientação do pulso que o runtime entrega
///    é a do antebraço/pulso, não necessariamente a da palma: ao dobrar o pulso, os dedos e a malha da mão
///    acompanhavam, mas o item ficava "atrasado" ou torto. Aqui a orientação vem do plano dos metacarpos
///    (pulso → base do dedo médio, base do indicador ↔ base do mindinho), que é onde o item realmente está na mão.
/// 2. O HandTrackingSmoothing só suaviza a POSIÇÃO. A rotação chegava crua e o tremor do tracking era
///    amplificado na ponta de itens longos (um taco de 80 cm tremia vários centímetros).
///    Aqui a rotação passa por um filtro One Euro: parado = estável, golpe rápido = praticamente sem atraso.
///
/// Os itens continuam filhos do pulso (nada muda na hierarquia/prefab); a pose deles é corrigida logo depois
/// que o XRHandSkeletonDriver atualiza as juntas (mesmo evento, antes do render).
/// </summary>
[DefaultExecutionOrder(100)]
[RequireComponent(typeof(XRHandSkeletonDriver))]
public class HandHeldItemFollower : MonoBehaviour
{
    [Header("Itens")]
    [Tooltip("Objetos (filhos do pulso) que devem seguir a mão. Vazio = pega automaticamente todos os filhos do pulso que não são ossos nem Canvas.")]
    [SerializeField] private List<Transform> items = new List<Transform>();

    [Header("Orientação")]
    [Tooltip("1 = usa a orientação da palma (metacarpos). 0 = usa só a rotação do osso do pulso (comportamento antigo).")]
    [Range(0f, 1f)] [SerializeField] private float handFrameWeight = 1f;

    [Header("Suavização da Rotação (One Euro)")]
    [SerializeField] private bool smoothRotation = true;
    [Tooltip("Corte (Hz) com a mão parada. Menor = mais estável, mais atraso.")]
    [SerializeField] private float minCutoff = 2.5f;
    [Tooltip("Quanto o corte sobe por grau/s de velocidade angular. Maior = menos atraso em golpes rápidos.")]
    [SerializeField] private float beta = 0.06f;
    [Tooltip("Corte (Hz) usado para suavizar a velocidade angular medida.")]
    [SerializeField] private float derivativeCutoff = 4f;
    [Tooltip("Giro maior que isso (graus) entre amostras é falha de tracking: o filtro reinicia.")]
    [SerializeField] private float resetAngle = 120f;

    // Dados de bind (pose de repouso), gravados no editor ou no Awake
    [SerializeField, HideInInspector] private bool hasBind;
    [SerializeField, HideInInspector] private Quaternion frameInWrist = Quaternion.identity;
    [SerializeField, HideInInspector] private List<Vector3> itemPosInFrame = new List<Vector3>();
    [SerializeField, HideInInspector] private List<Quaternion> itemRotInFrame = new List<Quaternion>();
    [SerializeField, HideInInspector] private List<Vector3> itemBindLocalPos = new List<Vector3>();
    [SerializeField, HideInInspector] private List<Quaternion> itemBindLocalRot = new List<Quaternion>();

    private XRHandSkeletonDriver driver;
    private XRHandTrackingEvents trackingEvents;
    private Transform wrist, middleProximal, indexProximal, littleProximal;

    private Quaternion filteredRotation;
    private float angularSpeed;
    private double lastTime;
    private bool filterInitialized;

    private void Awake()
    {
        CacheJoints();

        if (!hasBind || itemPosInFrame.Count != items.Count)
            CaptureBind();
    }

    private void OnEnable()
    {
        if (trackingEvents == null)
            trackingEvents = GetComponent<XRHandTrackingEvents>();

        if (trackingEvents != null)
        {
            // Inscrito depois do XRHandSkeletonDriver (mesmo GameObject, componente abaixo): roda depois dele
            trackingEvents.jointsUpdated.AddListener(OnJointsUpdated);
            trackingEvents.trackingAcquired.AddListener(ResetFilter);
        }

        ResetFilter();
    }

    private void OnDisable()
    {
        if (trackingEvents != null)
        {
            trackingEvents.jointsUpdated.RemoveListener(OnJointsUpdated);
            trackingEvents.trackingAcquired.RemoveListener(ResetFilter);
        }

        RestoreBindLocalPoses();
    }

    private void ResetFilter() => filterInitialized = false;

    private void CacheJoints()
    {
        driver = GetComponent<XRHandSkeletonDriver>();
        trackingEvents = GetComponent<XRHandTrackingEvents>();
        wrist = middleProximal = indexProximal = littleProximal = null;

        if (driver == null)
            return;

        foreach (JointToTransformReference reference in driver.jointTransformReferences)
        {
            switch (reference.xrHandJointID)
            {
                case XRHandJointID.Wrist: wrist = reference.jointTransform; break;
                case XRHandJointID.MiddleProximal: middleProximal = reference.jointTransform; break;
                case XRHandJointID.IndexProximal: indexProximal = reference.jointTransform; break;
                case XRHandJointID.LittleProximal: littleProximal = reference.jointTransform; break;
            }
        }

        if (wrist == null)
            wrist = driver.rootTransform;
    }

    /// <summary>
    /// Grava a pose de repouso: orientação da palma relativa ao pulso e a pose de cada item relativa à palma.
    /// Rode no editor com a mão na pose de bind (o botão do menu de contexto faz isso).
    /// </summary>
    [ContextMenu("Capture Bind (pose de repouso)")]
    public void CaptureBind()
    {
        CacheJoints();
        if (wrist == null)
        {
            Debug.LogWarning($"[HandHeldItemFollower] Sem osso do pulso em {name}.", this);
            return;
        }

        if (items.Count == 0)
            CollectItems();

        Quaternion frame = ComputeHandFrame(wrist.rotation);
        frameInWrist = Quaternion.Inverse(wrist.rotation) * frame;

        Quaternion inverseFrame = Quaternion.Inverse(frame);
        itemPosInFrame.Clear();
        itemRotInFrame.Clear();
        itemBindLocalPos.Clear();
        itemBindLocalRot.Clear();

        foreach (Transform item in items)
        {
            if (item == null)
            {
                itemPosInFrame.Add(Vector3.zero);
                itemRotInFrame.Add(Quaternion.identity);
                itemBindLocalPos.Add(Vector3.zero);
                itemBindLocalRot.Add(Quaternion.identity);
                continue;
            }

            itemPosInFrame.Add(inverseFrame * (item.position - wrist.position));
            itemRotInFrame.Add(inverseFrame * item.rotation);
            itemBindLocalPos.Add(item.localPosition);
            itemBindLocalRot.Add(item.localRotation);
        }

        hasBind = true;
    }

    /// <summary>Filhos diretos do pulso que não são ossos da mão nem UI (o relógio fica no pulso).</summary>
    [ContextMenu("Collect Items")]
    public void CollectItems()
    {
        CacheJoints();
        items.Clear();
        if (wrist == null || driver == null)
            return;

        var bones = new HashSet<Transform>();
        foreach (JointToTransformReference reference in driver.jointTransformReferences)
            if (reference.jointTransform != null)
                bones.Add(reference.jointTransform);

        foreach (Transform child in wrist)
        {
            if (bones.Contains(child) || child.GetComponentInChildren<Canvas>(true) != null)
                continue;
            items.Add(child);
        }

        hasBind = false;
    }

    private void OnJointsUpdated(XRHandJointsUpdatedEventArgs args)
    {
        if (!hasBind || wrist == null)
            return;

        Quaternion fromWrist = wrist.rotation * frameInWrist;
        Quaternion target = handFrameWeight > 0f
            ? Quaternion.Slerp(fromWrist, ComputeHandFrame(fromWrist), handFrameWeight)
            : fromWrist;

        Quaternion frame = smoothRotation ? Filter(target) : target;
        Vector3 origin = wrist.position;

        int count = Mathf.Min(items.Count, itemPosInFrame.Count);
        for (int i = 0; i < count; i++)
        {
            Transform item = items[i];
            if (item == null)
                continue;

            item.SetPositionAndRotation(origin + frame * itemPosInFrame[i], frame * itemRotInFrame[i]);
        }
    }

    /// <summary>
    /// Orientação da palma: frente = pulso → base do dedo médio; normal = perpendicular ao plano
    /// formado com a linha base do indicador ↔ base do mindinho.
    /// </summary>
    private Quaternion ComputeHandFrame(Quaternion fallback)
    {
        if (wrist == null || middleProximal == null || indexProximal == null || littleProximal == null)
            return fallback;

        Vector3 forward = middleProximal.position - wrist.position;
        Vector3 across = indexProximal.position - littleProximal.position;
        Vector3 normal = Vector3.Cross(forward, across);

        if (forward.sqrMagnitude < 1e-8f || normal.sqrMagnitude < 1e-10f)
            return fallback;

        return Quaternion.LookRotation(forward, normal);
    }

    private Quaternion Filter(Quaternion raw)
    {
        double now = Time.realtimeSinceStartupAsDouble;

        if (!filterInitialized || Quaternion.Angle(filteredRotation, raw) > resetAngle)
        {
            filterInitialized = true;
            filteredRotation = raw;
            angularSpeed = 0f;
            lastTime = now;
            return raw;
        }

        float dt = (float)(now - lastTime);
        if (dt <= 1e-5f)
            return filteredRotation;
        lastTime = now;

        float rawSpeed = Quaternion.Angle(filteredRotation, raw) / dt;
        angularSpeed = Mathf.Lerp(angularSpeed, rawSpeed, Alpha(derivativeCutoff, dt));

        float cutoff = minCutoff + beta * angularSpeed;
        filteredRotation = Quaternion.Slerp(filteredRotation, raw, Alpha(cutoff, dt));
        return filteredRotation;
    }

    private static float Alpha(float cutoff, float dt)
    {
        float tau = 1f / (2f * Mathf.PI * Mathf.Max(cutoff, 0.0001f));
        return 1f / (1f + tau / dt);
    }

    private void RestoreBindLocalPoses()
    {
        int count = Mathf.Min(items.Count, itemBindLocalPos.Count);
        for (int i = 0; i < count; i++)
        {
            if (items[i] != null)
                items[i].SetLocalPositionAndRotation(itemBindLocalPos[i], itemBindLocalRot[i]);
        }
    }
}

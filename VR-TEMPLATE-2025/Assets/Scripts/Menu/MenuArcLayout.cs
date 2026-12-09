using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Organiza os painéis do menu num arco ao redor da cabeça do jogador (layout "cilíndrico" de UI em VR):
/// - Todos os painéis ficam à MESMA distância (raio) — alcançáveis com o poke sem dar passo.
/// - Cada painel fica virado para a cabeça (sem leitura em ângulo) e levemente inclinado para trás,
///   perpendicular à linha do olhar, que é a posição mais confortável para o braço tocar.
/// - Os painéis ficam um pouco abaixo dos olhos (zona confortável de alcance, entre o peito e os olhos).
/// - Em runtime o arco é recentrado na posição/altura REAL da cabeça (jogador alto, baixo ou sentado).
///
/// Para mudar a disposição basta editar os slots (ângulo, altura, inclinação) e usar "Apply Layout".
/// </summary>
[ExecuteAlways]
public class MenuArcLayout : MonoBehaviour
{
    [Serializable]
    public class Slot
    {
        public string label;
        public Transform panel;
        [Tooltip("Ângulo (graus) no arco. 0 = na frente, negativo = esquerda do jogador, positivo = direita.")]
        public float yaw;
        [Tooltip("Ajuste de altura (m) somado à altura geral.")]
        public float heightOffset;
        [Tooltip("Ajuste de distância (m) somado ao raio. Use só para painéis de leitura (sem poke).")]
        public float radiusOffset;
        [Tooltip("Ajuste de inclinação (graus) somado à inclinação geral.")]
        public float tiltOffset;
        [Tooltip("Rotação extra aplicada ao painel (compensa o eixo do mesh/canvas).")]
        public Vector3 rotationOffset = new Vector3(0f, 180f, 0f);
        [Tooltip("Escala local aplicada no editor (0 = não mexe na escala).")]
        public float localScale;
        [Tooltip("Outros painéis que ocupam o MESMO lugar (ex.: painel antigo desligado). Seguem a pose deste slot.")]
        public List<Transform> sharedPanels = new List<Transform>();

        // Extensão angular (graus) medida do painel para cada lado do centro (negativo = esquerda, positivo = direita)
        [HideInInspector] public Vector3 restScale;

        [NonSerialized] public float extentLeft;
        [NonSerialized] public float extentRight;
        [NonSerialized] public float resolvedYaw;
    }

    [Header("Referência")]
    [Tooltip("Cabeça do jogador (Main Camera). Vazio = Camera.main.")]
    [SerializeField] private Transform head;

    [Header("Arco")]
    [Tooltip("Distância (m) da cabeça até o centro dos painéis. ~0.45-0.5 = alcance confortável do poke.")]
    [SerializeField] private float radius = 0.47f;
    [Tooltip("Altura (m) do centro dos painéis em relação aos olhos. Negativo = abaixo dos olhos.")]
    [SerializeField] private float heightFromEyes = -0.2f;
    [Tooltip("Inclinação (graus): topo do painel para trás, acompanhando o olhar para baixo.")]
    [SerializeField] private float tilt = 18f;
    [SerializeField] private List<Slot> slots = new List<Slot>();

    [Header("Sem sobreposição")]
    [Tooltip("Afasta os painéis automaticamente para que NUNCA entrem um no outro (mede a largura real de cada painel).")]
    [SerializeField] private bool preventOverlap = true;
    [Tooltip("Espaço mínimo (graus) entre as bordas de dois painéis vizinhos.")]
    [SerializeField, Range(0f, 15f)] private float minGapDegrees = 3f;
    [Tooltip("Maior escala que um painel atinge nas animações (punch/OutBack do MenuTween, abrir o Analytics). " +
             "A largura é reservada já contando com esse crescimento.")]
    [SerializeField, Range(1f, 1.5f)] private float maxAnimatedScale = 1.1f;

    [Header("Runtime")]
    [Tooltip("Recentraliza o arco na cabeça do jogador ao iniciar (o tracking leva alguns frames para estabilizar).")]
    [SerializeField] private bool recenterOnStart = true;
    [SerializeField] private float recenterDelay = 0.75f;
    [Tooltip("Altura mínima (m) dos olhos usada no recentrar — evita o menu no chão se o tracking ainda não começou.")]
    [SerializeField] private float minEyeHeightAboveOrigin = 0.9f;
    [Tooltip("Origem do XR (chão). Usado só com a altura mínima acima.")]
    [SerializeField] private Transform xrOrigin;

    [Header("Editor")]
    [Tooltip("Posição/direção de projeto da cabeça usada no editor (Capture Design Head copia da Main Camera).")]
    [SerializeField] private Vector3 designHeadPosition;
    [SerializeField] private float designHeadYaw = 180f;

    public IReadOnlyList<Slot> Slots => slots;

    private Transform Head => head != null ? head : (Camera.main != null ? Camera.main.transform : null);

    private IEnumerator Start()
    {
        if (!Application.isPlaying || !recenterOnStart)
            yield break;

        yield return new WaitForSecondsRealtime(recenterDelay);
        Recenter();
    }

    /// <summary>Recentraliza o menu na cabeça do jogador (posição, altura e direção para onde está olhando).</summary>
    [ContextMenu("Recenter On Head")]
    public void Recenter()
    {
        Transform h = Head;
        if (h == null)
            return;

        Vector3 headPos = h.position;
        if (xrOrigin != null)
            headPos.y = Mathf.Max(headPos.y, xrOrigin.position.y + minEyeHeightAboveOrigin);

        Vector3 flat = Vector3.ProjectOnPlane(h.forward, Vector3.up);
        float yaw = flat.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(flat).eulerAngles.y : designHeadYaw;

        Apply(headPos, yaw, false);
    }

    [ContextMenu("Capture Design Head (Main Camera)")]
    public void CaptureDesignHead()
    {
        Transform h = Head;
        if (h == null)
            return;

        designHeadPosition = h.position;
        Vector3 flat = Vector3.ProjectOnPlane(h.forward, Vector3.up);
        designHeadYaw = flat.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(flat).eulerAngles.y : 0f;
    }

    [ContextMenu("Apply Layout")]
    public void ApplyDesignLayout() => Apply(designHeadPosition, designHeadYaw, true);

    public void Apply(Vector3 headPosition, float headYaw, bool applyScale)
    {
        Quaternion yawRotation = Quaternion.Euler(0f, headYaw, 0f);

        if (applyScale)
            foreach (Slot slot in slots)
                if (slot != null && slot.panel != null && slot.localScale > 0f)
                    slot.panel.localScale = Vector3.one * slot.localScale;

        ResolveYaws();

        foreach (Slot slot in slots)
        {
            if (slot == null || slot.panel == null)
                continue;

            ComputePose(slot, slot.resolvedYaw, headPosition, yawRotation, out Vector3 position, out Quaternion rotation);
            slot.panel.SetPositionAndRotation(position, rotation);

            foreach (Transform shared in slot.sharedPanels)
                if (shared != null)
                    shared.SetPositionAndRotation(position, rotation);
        }
    }

    private void ComputePose(Slot slot, float slotYaw, Vector3 headPosition, Quaternion yawRotation, out Vector3 position, out Quaternion rotation)
    {
        Quaternion direction = yawRotation * Quaternion.Euler(0f, slotYaw, 0f);
        position = headPosition
            + direction * Vector3.forward * (radius + slot.radiusOffset)
            + Vector3.up * (heightFromEyes + slot.heightOffset);

        // Virado para a cabeça e inclinado para trás (topo mais longe)
        rotation = direction
            * Quaternion.Euler(tilt + slot.tiltOffset, 0f, 0f)
            * Quaternion.Euler(slot.rotationOffset);
    }

    /// <summary>
    /// Calcula o yaw final de cada slot: parte do yaw configurado e afasta os vizinhos até que
    /// borda + folga + borda caibam (contando a escala máxima das animações). Os painéis do centro
    /// se afastam simetricamente; os de fora são empurrados para fora — ninguém entra em ninguém.
    /// </summary>
    private void ResolveYaws()
    {
        var active = new List<Slot>();
        foreach (Slot slot in slots)
        {
            if (slot == null || slot.panel == null)
                continue;
            slot.resolvedYaw = slot.yaw;
            if (!preventOverlap)
                continue;
            MeasureExtents(slot);
            active.Add(slot);
        }

        if (active.Count < 2)
            return;

        active.Sort((a, b) => a.yaw.CompareTo(b.yaw));

        // Par que cruza o centro (yaw 0) ou o par mais próximo dele
        int pivot = 0;
        float best = float.MaxValue;
        for (int i = 0; i < active.Count - 1; i++)
        {
            float mid = Mathf.Abs((active[i].yaw + active[i + 1].yaw) * 0.5f);
            if (mid < best) { best = mid; pivot = i; }
        }

        Slot l = active[pivot], r = active[pivot + 1];
        float need = l.extentRight + minGapDegrees + r.extentLeft;
        float have = r.resolvedYaw - l.resolvedYaw;
        if (have < need)
        {
            float push = (need - have) * 0.5f;
            l.resolvedYaw -= push;
            r.resolvedYaw += push;
        }

        for (int i = pivot + 2; i < active.Count; i++)
        {
            Slot prev = active[i - 1], cur = active[i];
            cur.resolvedYaw = Mathf.Max(cur.resolvedYaw, prev.resolvedYaw + prev.extentRight + minGapDegrees + cur.extentLeft);
        }

        for (int i = pivot - 1; i >= 0; i--)
        {
            Slot next = active[i + 1], cur = active[i];
            cur.resolvedYaw = Mathf.Min(cur.resolvedYaw, next.resolvedYaw - next.extentLeft - minGapDegrees - cur.extentRight);
        }
    }

    /// <summary>
    /// Mede quantos graus o painel ocupa para cada lado do seu centro, visto da cabeça.
    /// Usa a "placa" 3D do painel (MeshRenderer) + todas as imagens/textos visíveis dele,
    /// com o painel numa pose de teste a yaw 0 (o resultado não depende do yaw).
    /// </summary>
    private void MeasureExtents(Slot slot)
    {
        Transform panel = slot.panel;
        Vector3 savedPos = panel.position;
        Quaternion savedRot = panel.rotation;
        Vector3 savedScale = panel.localScale;

        // Mede na escala de repouso mesmo se o painel estiver escondido (escala 0) por uma animação
        Vector3 restScale = slot.localScale > 0f ? Vector3.one * slot.localScale : RestScaleOf(slot);
        panel.localScale = restScale;

        ComputePose(slot, 0f, Vector3.zero, Quaternion.identity, out Vector3 pos, out Quaternion rot);
        panel.SetPositionAndRotation(pos, rot);

        float minA = 0f, maxA = 0f;
        bool any = false;

        void Add(Vector3 world)
        {
            Vector3 d = world;
            d.y = 0f;
            if (d.sqrMagnitude < 1e-6f)
                return;
            float a = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            if (!any) { minA = maxA = a; any = true; }
            else { minA = Mathf.Min(minA, a); maxA = Mathf.Max(maxA, a); }
        }

        foreach (MeshRenderer mr in panel.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (!mr.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null)
                continue;
            Bounds b = mf.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 c = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Add(mr.transform.TransformPoint(c));
            }
        }

        // Elementos de UI que saem da placa (setas, botões). Ignora gráficos invisíveis e
        // os retângulos girados (o rect de um sprite girado é bem maior que o desenho).
        var corners = new Vector3[4];
        foreach (Graphic g in panel.GetComponentsInChildren<Graphic>(true))
        {
            if (!g.enabled || g.color.a < 0.05f || g is Mask)
                continue;
            if (Mathf.Abs(Mathf.DeltaAngle(g.rectTransform.localEulerAngles.z, 0f)) > 1f)
                continue;
            if (g.GetComponentInParent<Toggle>(true) is Toggle t && t.graphic == g)
                continue;
            g.rectTransform.GetWorldCorners(corners);
            foreach (Vector3 c in corners)
                Add(c);
        }

        panel.localScale = savedScale;
        panel.SetPositionAndRotation(savedPos, savedRot);

        float scale = maxAnimatedScale;
        slot.extentLeft = any ? Mathf.Max(0f, -minA) * scale : 0f;
        slot.extentRight = any ? Mathf.Max(0f, maxA) * scale : 0f;
    }

    private static Vector3 RestScaleOf(Slot slot)
    {
        Vector3 current = slot.panel.localScale;
        // No editor a escala é a de repouso: guarda para usar em runtime, quando animações podem estar com escala 0
        if (!Application.isPlaying && current.sqrMagnitude > 1e-6f)
            slot.restScale = current;
        if (slot.restScale.sqrMagnitude > 1e-6f)
            return slot.restScale;
        return current.sqrMagnitude > 1e-6f ? current : Vector3.one;
    }

    /// <summary>Loga a ocupação de cada painel e a folga entre vizinhos (validação no editor).</summary>
    [ContextMenu("Validate Layout (log)")]
    public void ValidateLayout()
    {
        ResolveYaws();
        var ordered = new List<Slot>();
        foreach (Slot slot in slots)
            if (slot != null && slot.panel != null)
                ordered.Add(slot);
        ordered.Sort((a, b) => a.resolvedYaw.CompareTo(b.resolvedYaw));

        var sb = new System.Text.StringBuilder("[MenuArcLayout] ");
        for (int i = 0; i < ordered.Count; i++)
        {
            Slot s = ordered[i];
            sb.Append($"{s.label}: yaw {s.resolvedYaw:0.0} ({s.resolvedYaw - s.extentLeft:0.0}..{s.resolvedYaw + s.extentRight:0.0})");
            if (i < ordered.Count - 1)
            {
                Slot n = ordered[i + 1];
                float gap = (n.resolvedYaw - n.extentLeft) - (s.resolvedYaw + s.extentRight);
                sb.Append($" | folga {gap:0.0}° | ");
            }
        }
        Debug.Log(sb.ToString());
    }

    private void OnDrawGizmosSelected()
    {
        Vector3 center = Application.isPlaying && Head != null ? Head.position : designHeadPosition;
        Gizmos.color = new Color(0.3f, 0.9f, 1f, 0.6f);
        Gizmos.DrawWireSphere(center, 0.08f);

        Quaternion yawRotation = Quaternion.Euler(0f, designHeadYaw, 0f);
        Vector3 previous = Vector3.zero;
        for (int a = -90; a <= 90; a += 10)
        {
            Vector3 point = center + yawRotation * Quaternion.Euler(0f, a, 0f) * Vector3.forward * radius + Vector3.up * heightFromEyes;
            if (a > -90)
                Gizmos.DrawLine(previous, point);
            previous = point;
        }
    }
}

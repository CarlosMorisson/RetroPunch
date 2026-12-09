using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Fica na câmera do jogador (Main Camera). Deixa TRANSPARENTE o cubo que chegou tão perto dos olhos
/// que já não dá mais para acertar — ele ia atravessar a cara do jogador e tapar a visão dos próximos.
///
/// Distância (validada):
///  - O soco acontece com o punho entre ~0.45 m e ~0.65 m dos olhos (braço estendido). O soco mais curto
///    possível (gancho/upper com o cotovelo dobrado) encosta no cubo a ~0.25-0.30 m dos olhos.
///  - Com a superfície do cubo a menos de 0.25 m dos olhos, o punho teria que estar "dentro" do rosto
///    para acertar: o erro é certo. Por isso o fade começa em 0.25 m e termina em 0.12 m.
///  - Na velocidade normal do cubo (2 m/s) isso dura ~65 ms: o jogador só percebe que o cubo não
///    "bate" na cara. Nenhum cubo ainda acertável fica transparente.
///  - logHitDistances mede em jogo a distância real de cada acerto e avisa no log se algum acerto
///    aconteceu dentro da zona de fade (aí é só diminuir fadeStartDistance).
///
/// Como funciona: os cubos ativos vêm de CubeCollider.ActiveCubes (sem buscas por frame). Quando um cubo entra
/// na zona, os materiais dele são trocados pelas versões transparentes (assets gerados no editor em
/// "Tools/RetroBeach/Build Cube Fade Materials", assim as variantes de shader entram no build do Quest) e
/// o alpha vai por MaterialPropertyBlock. Ao sair da zona ou voltar ao pool, os materiais originais voltam.
/// </summary>
// Roda depois do ColorReactiveRunner (1000, LateUpdate) que pinta os cubos, para o alpha ser o último a ser aplicado
[DefaultExecutionOrder(1100)]
[DisallowMultipleComponent]
public class CubeProximityFader : MonoBehaviour
{
    [Serializable]
    public class FadePair
    {
        public Material source;
        public Material fade;
    }

    [Header("Distância (m) da superfície do cubo até os olhos")]
    [Tooltip("A partir daqui o cubo começa a ficar transparente. Abaixo de ~0.25 m não dá mais para socar o cubo.")]
    [Range(0.1f, 0.6f)] public float fadeStartDistance = 0.25f;
    [Tooltip("Aqui o cubo chega na transparência máxima.")]
    [Range(0f, 0.4f)] public float fadeEndDistance = 0.12f;
    [Tooltip("Opacidade mínima (0 = some por completo). Um resto de visibilidade evita o cubo 'sumir do nada'.")]
    [Range(0f, 1f)] public float minAlpha = 0.08f;

    [Header("Materiais transparentes (gerados no editor)")]
    [SerializeField] private List<FadePair> fadeMaterials = new List<FadePair>();
    [Tooltip("Usado para materiais sem par acima (URP Unlit transparente, recebe a cor do original).")]
    [SerializeField] private Material fallbackFade;

    [Header("Validação")]
    [Tooltip("Registra a distância (superfície → olhos) de cada acerto e loga um resumo ao sair da cena.")]
    public bool logHitDistances = true;

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int FadeAlphaId = Shader.PropertyToID("_FadeAlpha");
    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    // Estado do fade por renderer. As cores "limpas" vêm do MaterialPropertyBlock do renderer
    // (o ColorReactiveRenderer pinta os cubos com a paleta da fase por ele) ou do material.
    private sealed class RendererState
    {
        public Renderer renderer;
        public Material[] originals;
        public Material[] fadeInstances;
        public bool gridAlpha;        // shader RetroWave: alpha geral pelo _FadeAlpha
        public bool hasBase, hasEmission;
        public Color cleanBase, lastBase, cleanEmission, lastEmission;
    }

    private sealed class Tracked
    {
        public CubeCollider cube;
        public RendererState[] states;
        public bool faded;
        public int seenFrame;
        public float lastDistance = float.MaxValue;
        public Action onSuccess;
    }

    private readonly Dictionary<CubeCollider, Tracked> tracked = new Dictionary<CubeCollider, Tracked>();
    private readonly List<Tracked> fadedNow = new List<Tracked>();
    private readonly Dictionary<string, Material> fadeLookup = new Dictionary<string, Material>();
    private MaterialPropertyBlock block;

    private readonly List<float> hitDistances = new List<float>();
    public IReadOnlyList<float> HitDistances => hitDistances;

    private void Awake()
    {
        block = new MaterialPropertyBlock();
        fadeLookup.Clear();
        foreach (FadePair pair in fadeMaterials)
            if (pair != null && pair.source != null && pair.fade != null)
                fadeLookup[pair.source.name] = pair.fade;
    }

    private void OnValidate()
    {
        fadeEndDistance = Mathf.Min(fadeEndDistance, fadeStartDistance - 0.01f);
    }

    private void LateUpdate()
    {
        Vector3 eye = transform.position;
        int frame = Time.frameCount;
        List<CubeCollider> cubes = CubeCollider.ActiveCubes;

        for (int i = 0; i < cubes.Count; i++)
        {
            CubeCollider cube = cubes[i];
            if (cube == null)
                continue;

            Tracked t = GetTracked(cube);
            t.seenFrame = frame;

            t.lastDistance = NearestDistance(t, eye);
            float alpha = AlphaFor(t.lastDistance);
            if (alpha < 0.999f)
                ApplyFade(t, alpha);
            else if (t.faded)
                Restore(t);
        }

        // Cubos que voltaram ao pool (ou foram desativados pelo acerto) voltam ao material original
        for (int i = fadedNow.Count - 1; i >= 0; i--)
        {
            Tracked t = fadedNow[i];
            if (t.seenFrame != frame || t.cube == null || !t.cube.isActiveAndEnabled)
                Restore(t);
        }
    }

    /// <summary>1 = opaco, minAlpha = no limite. Suavizado (smoothstep) para não ter degrau.</summary>
    public float AlphaFor(float distance)
    {
        if (distance >= fadeStartDistance)
            return 1f;
        float k = Mathf.InverseLerp(fadeEndDistance, fadeStartDistance, distance);
        k = k * k * (3f - 2f * k);
        return Mathf.Lerp(minAlpha, 1f, k);
    }

    private static float NearestDistance(Tracked t, Vector3 eye)
    {
        float best = float.MaxValue;
        foreach (RendererState st in t.states)
        {
            Renderer r = st.renderer;
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy)
                continue;
            Bounds b = r.bounds;
            if (b.size.sqrMagnitude < 1e-8f)
                continue;
            float d = (b.ClosestPoint(eye) - eye).magnitude;
            if (d < best)
                best = d;
        }
        return best;
    }

    private Tracked GetTracked(CubeCollider cube)
    {
        if (tracked.TryGetValue(cube, out Tracked t))
            return t;

        // Só a malha do cubo: ignora os fragmentos da explosão (BreakCube) e partículas
        var list = new List<RendererState>();
        foreach (MeshRenderer r in cube.GetComponentsInChildren<MeshRenderer>(true))
            if (r.GetComponentInParent<BreakCube>(true) == null)
                list.Add(new RendererState { renderer = r });

        t = new Tracked { cube = cube, states = list.ToArray() };

        if (logHitDistances)
        {
            // No acerto o cubo já foi desativado: usa a distância medida no último frame
            t.onSuccess = () =>
            {
                if (t.lastDistance < 100f)
                    hitDistances.Add(t.lastDistance);
            };
            cube.OnSuccess += t.onSuccess;
        }

        tracked[cube] = t;
        return t;
    }

    private void ApplyFade(Tracked t, float alpha)
    {
        if (!t.faded)
        {
            foreach (RendererState st in t.states)
                if (st.renderer != null)
                    BeginFade(st);
            t.faded = true;
            fadedNow.Add(t);
        }

        foreach (RendererState st in t.states)
        {
            Renderer r = st.renderer;
            if (r == null || st.originals == null)
                continue;

            r.GetPropertyBlock(block);

            if (st.gridAlpha)
            {
                block.SetFloat(FadeAlphaId, alpha);
            }
            else
            {
                // Outro script (ColorReactiveRenderer) pode ter escrito uma cor nova neste frame:
                // se o valor no block não é o que escrevemos, ele é a nova cor "limpa".
                if (st.hasBase)
                {
                    if (block.HasColor(BaseColorId))
                    {
                        Color v = block.GetColor(BaseColorId);
                        if (v != st.lastBase)
                            st.cleanBase = v;
                    }
                    Color c = st.cleanBase;
                    c.a *= alpha;
                    block.SetColor(BaseColorId, c);
                    st.lastBase = c;
                }

                // Emissão HDR continuaria brilhando mesmo transparente: some junto
                if (st.hasEmission)
                {
                    if (block.HasColor(EmissionColorId))
                    {
                        Color v = block.GetColor(EmissionColorId);
                        if (v != st.lastEmission)
                            st.cleanEmission = v;
                    }
                    Color e = st.cleanEmission * alpha;
                    block.SetColor(EmissionColorId, e);
                    st.lastEmission = e;
                }
            }

            r.SetPropertyBlock(block);
        }
    }

    private void BeginFade(RendererState st)
    {
        Renderer r = st.renderer;
        Material[] original = r.sharedMaterials;
        if (st.fadeInstances == null || st.fadeInstances.Length != original.Length)
            st.fadeInstances = new Material[original.Length];

        var fades = new Material[original.Length];
        for (int m = 0; m < original.Length; m++)
            fades[m] = LiveFade(original[m], FadeFor(original[m]), ref st.fadeInstances[m]);

        Material first = original.Length > 0 ? original[0] : null;
        st.gridAlpha = fades.Length > 0 && fades[0] != null && fades[0].HasProperty(FadeAlphaId);
        st.hasBase = first != null && first.HasProperty(BaseColorId);
        st.hasEmission = first != null && first.HasProperty(EmissionColorId);

        r.GetPropertyBlock(block);
        st.cleanBase = block.HasColor(BaseColorId) ? block.GetColor(BaseColorId) : ColorOf(first);
        st.cleanEmission = block.HasColor(EmissionColorId) ? block.GetColor(EmissionColorId)
            : (st.hasEmission ? first.GetColor(EmissionColorId) : Color.clear);
        st.lastBase = new Color(-1f, -1f, -1f, -1f);
        st.lastEmission = st.lastBase;

        st.originals = original;
        r.sharedMaterials = fades;
    }

    private void Restore(Tracked t)
    {
        if (!t.faded)
            return;

        foreach (RendererState st in t.states)
        {
            Renderer r = st.renderer;
            if (r == null || st.originals == null)
                continue;

            r.sharedMaterials = st.originals;
            st.originals = null;

            // Devolve as cores limpas no block (o ColorReactiveRenderer só reescreve quando a cor muda)
            r.GetPropertyBlock(block);
            if (st.gridAlpha)
                block.SetFloat(FadeAlphaId, 1f);
            if (!st.gridAlpha && st.hasBase && block.HasColor(BaseColorId))
                block.SetColor(BaseColorId, st.cleanBase);
            if (!st.gridAlpha && st.hasEmission && block.HasColor(EmissionColorId))
                block.SetColor(EmissionColorId, st.cleanEmission);
            r.SetPropertyBlock(block);
        }

        t.faded = false;
        fadedNow.Remove(t);
    }

    /// <summary>
    /// Cópia do asset transparente por slot, recebendo as propriedades atuais do material do cubo
    /// (o material pode ter sido trocado/instanciado em runtime), reaplicando só a transparência.
    /// </summary>
    private static Material LiveFade(Material src, Material template, ref Material instance)
    {
        if (src == null || template == null)
            return template;

        if (instance == null || instance.shader != template.shader)
        {
            if (instance != null)
                Destroy(instance);
            instance = new Material(template) { name = template.name + " (live)" };
        }

        if (src.shader == template.shader)
            instance.CopyPropertiesFromMaterial(src);
        else
            instance.SetColor(BaseColorId, ColorOf(src)); // fallback Unlit: só a cor

        // Volta os ajustes de transparência do asset (o CopyProperties trouxe os do material opaco)
        foreach (string prop in TransparencyProps)
            if (template.HasProperty(prop))
                instance.SetFloat(prop, template.GetFloat(prop));
        if (template.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT"))
            instance.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        instance.DisableKeyword("_ALPHATEST_ON");
        instance.SetOverrideTag("RenderType", "Transparent");
        instance.SetShaderPassEnabled("ShadowCaster", false);
        instance.renderQueue = template.renderQueue;
        instance.enableInstancing = false; // senão o MaterialPropertyBlock (paleta/alpha) é ignorado
        return instance;
    }

    private static readonly string[] TransparencyProps =
        { "_Surface", "_Blend", "_AlphaClip", "_SrcBlend", "_DstBlend", "_SrcBlendAlpha", "_DstBlendAlpha", "_ZWrite", "_FadeAlpha" };

    private Material FadeFor(Material src)
    {
        if (src == null)
            return fallbackFade;

        // O cubo usa instâncias ("X (Instance)") criadas pelo .material: procura pelo nome do asset
        string key = src.name;
        while (key.EndsWith(" (Instance)", StringComparison.Ordinal))
            key = key.Substring(0, key.Length - " (Instance)".Length);

        return fadeLookup.TryGetValue(key, out Material fade) ? fade : fallbackFade;
    }

    private static Color ColorOf(Material src)
    {
        if (src == null)
            return Color.white;
        if (src.HasProperty(BaseColorId))
            return src.GetColor(BaseColorId);
        if (src.HasProperty(ColorId))
            return src.GetColor(ColorId);
        return Color.white;
    }

    private void OnDisable()
    {
        for (int i = fadedNow.Count - 1; i >= 0; i--)
            Restore(fadedNow[i]);
    }

    private void OnDestroy()
    {
        foreach (Tracked t in tracked.Values)
            foreach (RendererState st in t.states)
                if (st.fadeInstances != null)
                    foreach (Material m in st.fadeInstances)
                        if (m != null)
                            Destroy(m);

        foreach (Tracked t in tracked.Values)
            if (t.cube != null && t.onSuccess != null)
                t.cube.OnSuccess -= t.onSuccess;

        if (logHitDistances && hitDistances.Count > 0)
            Debug.Log(DescribeHits());
    }

    /// <summary>Resumo dos acertos: menor distância, percentil 5, mediana e quantos caíram na zona de fade.</summary>
    public string DescribeHits()
    {
        if (hitDistances.Count == 0)
            return "[CubeProximityFader] nenhum acerto registrado";

        var sorted = new List<float>(hitDistances);
        sorted.Sort();
        int inside = 0;
        foreach (float d in sorted)
            if (d < fadeStartDistance)
                inside++;

        float p5 = sorted[Mathf.Clamp(Mathf.FloorToInt(sorted.Count * 0.05f), 0, sorted.Count - 1)];
        float median = sorted[sorted.Count / 2];
        string msg = $"[CubeProximityFader] {sorted.Count} acertos | superfície→olhos: menor {sorted[0]:0.00} m, " +
                     $"p5 {p5:0.00} m, mediana {median:0.00} m | dentro da zona de fade (<{fadeStartDistance:0.00} m): {inside}";
        if (inside > 0)
            msg += " -> considere diminuir fadeStartDistance";
        return msg;
    }
}

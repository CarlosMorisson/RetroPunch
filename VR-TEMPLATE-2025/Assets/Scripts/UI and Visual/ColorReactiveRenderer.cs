using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Aplica as cores reativas do <see cref="ColorController"/> num renderer.
///
/// Perf (Quest): ha ~1.550 instancias ativas na GameScene (predios, plataforma, fragmentos...).
/// - Modo SharedMaterial (padrao): todos os renderers com o mesmo (material, colorType, oposto)
///   passam a usar UM material compartilhado criado em runtime, e a cor e aplicada nesse material
///   (~10 SetColor por frame no total). Sem MaterialPropertyBlock o renderer continua compativel
///   com o SRP Batcher (MPB quebrava o batching: ~940 draw calls, 0 batches).
/// - Modo PropertyBlock: comportamento antigo, por renderer. Usado nos cubos (CubeCollider), que
///   trocam de material em runtime (failMaterial/originalMaterial), e como fallback automatico
///   quando outro script troca o material de um renderer em modo compartilhado.
/// - Nenhuma instancia tem LateUpdate proprio: um unico <see cref="ColorReactiveRunner"/> atualiza tudo.
/// </summary>
public class ColorReactiveRenderer : MonoBehaviour
{
    public enum ColorType
    {
        Primary,
        Secondary,
        PrimaryFreeze,
        SecondaryFreeze,
        PrimaryPower,
        SecondaryPower
    }

    public enum UpdateMode
    {
        [Tooltip("Material compartilhado, exceto dentro de cubos (CubeCollider), que usam PropertyBlock.")]
        Auto,
        SharedMaterial,
        PropertyBlock
    }

    [Header("Config")]
    public ColorType colorType;
    public bool isOpositeColor;

    [Tooltip("Auto: material compartilhado (rapido, compativel com SRP Batcher), exceto dentro de cubos " +
             "(CubeCollider), que trocam de material em runtime e usam MaterialPropertyBlock.")]
    public UpdateMode updateMode = UpdateMode.Auto;

    [SerializeField] private string colorProperty = "_Color";
    [SerializeField] private string emissionProperty = "_EmissionColor";

    // Modo compartilhado: de quantos em quantos frames confere se outro script trocou o material
    // (ex: VictoryEffects usa renderer.material.DOColor). Escalonado por instancia.
    private const int MaterialCheckInterval = 10;
    // Modo PropertyBlock: fora da camera atualiza so a cada N frames.
    private const int InvisibleUpdateInterval = 4;

    private Renderer r;
    private int frameOffset;
    private bool initialized;
    private int activeIndex = -1;

    // ---- modo compartilhado ----
    private bool useShared;
    private SharedEntry sharedEntry;
    private Material assignedMaterial;

    // ---- modo PropertyBlock ----
    private MaterialPropertyBlock mpb;
    private Material lastResolvedMaterial;
    private int colorPropertyId;
    private int emissionPropertyId;
    private bool hasColorProperty;
    private bool hasEmissionProperty;
    private bool hasApplied;
    private Color lastBaseColor;
    private Color lastReactiveColor;
    private bool forceApply = true;

    private void Awake()
    {
        r = GetComponent<Renderer>();
        frameOffset = (GetInstanceID() & 0x7fffffff) % 997;
        Initialize();
    }

    private void Initialize()
    {
        if (initialized || r == null)
            return;
        initialized = true;

        bool shared = updateMode == UpdateMode.SharedMaterial ||
                      (updateMode == UpdateMode.Auto && GetComponentInParent<CubeCollider>(true) == null);

        if (!shared || !TryAcquireShared())
            SetupPropertyBlock();
    }

    private void OnEnable()
    {
        forceApply = true;
        Register(this);
    }

    private void OnDisable()
    {
        Unregister(this);
    }

    private void OnDestroy()
    {
        ReleaseShared();
    }

    // =====================================================================================
    // Modo compartilhado
    // =====================================================================================

    private bool TryAcquireShared()
    {
        Material source = r.sharedMaterial;
        if (source == null || source.shader == null)
            return false;

        var key = new SharedKey(source.GetInstanceID(), colorType, isOpositeColor, colorProperty, emissionProperty);
        if (!sharedByKey.TryGetValue(key, out SharedEntry entry) || entry.material == null)
        {
            ResolveProperties(source, colorProperty, emissionProperty,
                out int colorId, out int emissionId, out bool hasColor, out bool hasEmission);

            // Shader sem as propriedades: nada a fazer (o codigo antigo tambem ignorava).
            if (!hasColor && !hasEmission)
                return false;

            entry = new SharedEntry
            {
                key = key,
                material = new Material(source) { name = source.name + " (Reactive " + colorType + (isOpositeColor ? " Opp)" : ")") },
                colorType = colorType,
                opposite = isOpositeColor,
                colorId = colorId,
                emissionId = emissionId,
                hasColor = hasColor,
                hasEmission = hasEmission
            };
            sharedByKey[key] = entry;
            sharedEntries.Add(entry);
            UpdateSharedEntry(entry); // ja nasce com a cor atual
        }

        entry.refCount++;
        sharedEntry = entry;
        assignedMaterial = entry.material;
        r.sharedMaterial = assignedMaterial;
        useShared = true;
        return true;
    }

    private void ReleaseShared()
    {
        if (sharedEntry == null)
            return;

        sharedEntry.refCount--;
        if (sharedEntry.refCount <= 0)
        {
            sharedByKey.Remove(sharedEntry.key);
            sharedEntries.Remove(sharedEntry);
            if (sharedEntry.material != null)
                Destroy(sharedEntry.material);
        }

        sharedEntry = null;
        assignedMaterial = null;
        useShared = false;
    }

    // Outro script trocou o material do renderer: mantem o material dele e volta ao modo por renderer
    // (MaterialPropertyBlock), exatamente como era antes.
    private void SwitchToPropertyBlock()
    {
        sharedEntry.refCount--;
        if (sharedEntry.refCount <= 0)
        {
            sharedByKey.Remove(sharedEntry.key);
            sharedEntries.Remove(sharedEntry);
            // Nao destroi aqui: o material pode ter sido copiado (renderer.material) e ainda estar em uso.
        }
        sharedEntry = null;
        assignedMaterial = null;
        useShared = false;

        SetupPropertyBlock();
    }

    private static void UpdateSharedEntry(SharedEntry e)
    {
        ColorController cc = ColorController.Instance;
        if (cc == null || e.material == null)
            return;

        Color baseColor = GetBaseColor(cc, e.colorType);
        Color reactiveColor = GetReactiveColor(cc, e.colorType);
        if (e.opposite)
            reactiveColor = ColorController.GetComplementaryColor(reactiveColor);

        if (e.applied && baseColor == e.lastBase && reactiveColor == e.lastReactive)
            return;

        if (e.hasColor)
            e.material.SetColor(e.colorId, baseColor);
        if (e.hasEmission)
            e.material.SetColor(e.emissionId, reactiveColor);

        e.applied = true;
        e.lastBase = baseColor;
        e.lastReactive = reactiveColor;
    }

    // =====================================================================================
    // Modo PropertyBlock (comportamento original)
    // =====================================================================================

    private void SetupPropertyBlock()
    {
        if (mpb == null)
            mpb = new MaterialPropertyBlock();
        ResolveShaderProperties();
        forceApply = true;
    }

    private void ResolveShaderProperties()
    {
        Material material = r.sharedMaterial;
        lastResolvedMaterial = material;
        hasApplied = false;
        ResolveProperties(material, colorProperty, emissionProperty,
            out colorPropertyId, out emissionPropertyId, out hasColorProperty, out hasEmissionProperty);
    }

    private void Tick(int frame)
    {
        if (r == null)
            return;

        if (useShared)
        {
            if ((frame + frameOffset) % MaterialCheckInterval == 0 && r.sharedMaterial != assignedMaterial)
                SwitchToPropertyBlock();
            else
                return;
        }

        // O material pode ser trocado em runtime (ex: failMaterial dos cubos).
        if (r.sharedMaterial != lastResolvedMaterial)
            ResolveShaderProperties();

        if (!hasColorProperty && !hasEmissionProperty)
            return;

        if (!forceApply && !r.isVisible && (frame + frameOffset) % InvisibleUpdateInterval != 0)
            return;
        forceApply = false;

        ColorController cc = ColorController.Instance;
        Color reactiveColor = GetReactiveColor(cc, colorType);
        if (isOpositeColor)
            reactiveColor = ColorController.GetComplementaryColor(reactiveColor);

        Color baseColor = GetBaseColor(cc, colorType);
        if (hasApplied && baseColor == lastBaseColor && reactiveColor == lastReactiveColor)
            return;

        r.GetPropertyBlock(mpb);
        if (hasColorProperty)
            mpb.SetColor(colorPropertyId, baseColor);
        if (hasEmissionProperty)
            mpb.SetColor(emissionPropertyId, reactiveColor);
        r.SetPropertyBlock(mpb);

        hasApplied = true;
        lastBaseColor = baseColor;
        lastReactiveColor = reactiveColor;
    }

    // =====================================================================================
    // Helpers
    // =====================================================================================

    private static void ResolveProperties(Material material, string colorProp, string emissionProp,
        out int colorId, out int emissionId, out bool hasColor, out bool hasEmission)
    {
        string resolvedColor = colorProp;
        string resolvedEmission = emissionProp;

        Shader shader = material != null ? material.shader : null;
        if (shader != null)
        {
            switch (shader.name)
            {
                case ColorController.SHADER_NAME_PROCEDURAL:
                    resolvedColor = "_BaseColor";
                    resolvedEmission = "_LineEmissionColor";
                    break;
                case ColorController.SHADER_NAME_URP:
                    resolvedColor = "_PrimaryColor";
                    resolvedEmission = "_SecondaryEmissionColor";
                    break;
            }
        }

        colorId = Shader.PropertyToID(resolvedColor);
        emissionId = Shader.PropertyToID(resolvedEmission);
        hasColor = shader != null && material.HasProperty(colorId);
        hasEmission = shader != null && material.HasProperty(emissionId);
    }

    private static Color GetReactiveColor(ColorController cc, ColorType type)
    {
        switch (type)
        {
            case ColorType.Primary:
                return cc.CurrentPrimary;
            case ColorType.Secondary:
                return PowerEffect.Instance != null && PowerEffect.Instance.isPowered
                    ? cc.CurrentPrimary
                    : cc.CurrentSecondary;
            case ColorType.PrimaryFreeze:
                return cc.PrimaryFreezeColor;
            case ColorType.SecondaryFreeze:
                return cc.SecondaryFreezeColor;
            case ColorType.PrimaryPower:
                return cc.PrimaryPowerColor;
            case ColorType.SecondaryPower:
                return cc.SecondaryPowerColor;
            default:
                return Color.black;
        }
    }

    private static Color GetBaseColor(ColorController cc, ColorType type)
    {
        switch (type)
        {
            case ColorType.Primary:
                return cc.PrimaryBaseColor;
            case ColorType.Secondary:
                return cc.SecondaryBaseColor;
            case ColorType.PrimaryFreeze:
                return cc.PrimaryBaseFreezeColor;
            case ColorType.SecondaryFreeze:
                return cc.SecondaryBaseFreezeColor;
            case ColorType.PrimaryPower:
                return cc.PrimaryBasePowerColor;
            case ColorType.SecondaryPower:
                return cc.SecondaryBasePowerColor;
            default:
                return Color.black;
        }
    }

    // =====================================================================================
    // Registro global (atualizado pelo ColorReactiveRunner)
    // =====================================================================================

    private readonly struct SharedKey : System.IEquatable<SharedKey>
    {
        private readonly int materialId;
        private readonly ColorType type;
        private readonly bool opposite;
        private readonly string colorProp;
        private readonly string emissionProp;

        public SharedKey(int materialId, ColorType type, bool opposite, string colorProp, string emissionProp)
        {
            this.materialId = materialId;
            this.type = type;
            this.opposite = opposite;
            this.colorProp = colorProp;
            this.emissionProp = emissionProp;
        }

        public bool Equals(SharedKey o) =>
            materialId == o.materialId && type == o.type && opposite == o.opposite &&
            colorProp == o.colorProp && emissionProp == o.emissionProp;

        public override bool Equals(object obj) => obj is SharedKey o && Equals(o);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = materialId;
                h = h * 31 + (int)type;
                h = h * 31 + (opposite ? 1 : 0);
                h = h * 31 + (colorProp != null ? colorProp.GetHashCode() : 0);
                h = h * 31 + (emissionProp != null ? emissionProp.GetHashCode() : 0);
                return h;
            }
        }
    }

    private sealed class SharedEntry
    {
        public SharedKey key;
        public Material material;
        public ColorType colorType;
        public bool opposite;
        public int colorId;
        public int emissionId;
        public bool hasColor;
        public bool hasEmission;
        public bool applied;
        public Color lastBase;
        public Color lastReactive;
        public int refCount;
    }

    private static readonly Dictionary<SharedKey, SharedEntry> sharedByKey = new Dictionary<SharedKey, SharedEntry>();
    private static readonly List<SharedEntry> sharedEntries = new List<SharedEntry>(16);
    private static readonly List<ColorReactiveRenderer> active = new List<ColorReactiveRenderer>(2048);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        sharedByKey.Clear();
        sharedEntries.Clear();
        active.Clear();
    }

    private static void Register(ColorReactiveRenderer c)
    {
        if (c.activeIndex >= 0)
            return;
        c.activeIndex = active.Count;
        active.Add(c);
        ColorReactiveRunner.Ensure();
    }

    private static void Unregister(ColorReactiveRenderer c)
    {
        int i = c.activeIndex;
        if (i < 0)
            return;

        int last = active.Count - 1;
        ColorReactiveRenderer moved = active[last];
        active[i] = moved;
        moved.activeIndex = i;
        active.RemoveAt(last);
        c.activeIndex = -1;
    }

    /// <summary>Chamado uma vez por frame pelo ColorReactiveRunner.</summary>
    internal static void TickAll()
    {
        if (ColorController.Instance == null)
            return;

        for (int i = 0; i < sharedEntries.Count; i++)
            UpdateSharedEntry(sharedEntries[i]);

        int frame = Time.frameCount;
        for (int i = active.Count - 1; i >= 0; i--)
        {
            if (i >= active.Count)
                continue;
            ColorReactiveRenderer c = active[i];
            if (c == null)
            {
                // Destruido sem OnDisable (nao deveria acontecer): remove o buraco.
                active[i] = active[active.Count - 1];
                if (active[i] != null) active[i].activeIndex = i;
                active.RemoveAt(active.Count - 1);
                continue;
            }
            c.Tick(frame);
        }
    }
}

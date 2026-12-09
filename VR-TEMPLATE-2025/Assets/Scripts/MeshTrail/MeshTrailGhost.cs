using UnityEngine;

/// <summary>
/// Ghost reutilizável de um MeshTrailEmitter. Usa o material compartilhado do cubo e faz o fade
/// via MaterialPropertyBlock (sem instanciar materiais). Ao terminar, volta ao pool do emitter.
/// </summary>
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class MeshTrailGhost : MonoBehaviour
{
    private const string SHADER_NAME_PROCEDURAL = "Custom/RetroWave Grid Procedural";
    private const string SHADER_NAME_URP = "Custom/RetroWave Grid";

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int PrimaryColorId = Shader.PropertyToID("_PrimaryColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    private static MaterialPropertyBlock mpb;

    private MeshFilter meshFilter;
    private MeshRenderer meshRenderer;
    private MeshTrailEmitter owner;
    private Mesh bakedMesh;

    private Material lastMaterial;
    private int colorProperty;
    private Color baseColor;

    private float lifetime;
    private float minAlpha;
    private float timer;
    private Vector3 initialScale;

    void Awake()
    {
        meshFilter = GetComponent<MeshFilter>();
        meshRenderer = GetComponent<MeshRenderer>();
        if (mpb == null) mpb = new MaterialPropertyBlock();
    }

    internal Mesh GetOrCreateBakedMesh()
    {
        if (bakedMesh == null)
        {
            bakedMesh = new Mesh { name = "MeshTrailGhost (baked)" };
            bakedMesh.MarkDynamic();
        }
        return bakedMesh;
    }

    internal void Play(MeshTrailEmitter emitter, Mesh mesh, Material material, float life, float minA)
    {
        if (meshFilter == null) Awake();

        owner = emitter;
        lifetime = Mathf.Max(0.01f, life);
        minAlpha = minA;
        timer = 0f;
        initialScale = transform.localScale;

        meshFilter.sharedMesh = mesh;

        if (material != lastMaterial)
        {
            lastMaterial = material;
            meshRenderer.sharedMaterial = material;
            colorProperty = ResolveColorProperty(material);
        }

        // Cor atual do material do cubo no momento do spawn (o cubo pode mudar de cor).
        baseColor = colorProperty != 0 && material.HasProperty(colorProperty)
            ? material.GetColor(colorProperty)
            : Color.white;

        ApplyAlpha(1f);
    }

    private static int ResolveColorProperty(Material material)
    {
        switch (material.shader.name)
        {
            case SHADER_NAME_PROCEDURAL:
                return BaseColorId;
            case SHADER_NAME_URP:
                return PrimaryColorId;
        }

        if (material.HasProperty(BaseColorId)) return BaseColorId;
        if (material.HasProperty(ColorId)) return ColorId;
        return 0;
    }

    private void ApplyAlpha(float alpha)
    {
        if (colorProperty == 0) return;
        Color c = baseColor;
        c.a = alpha;
        mpb.Clear();
        mpb.SetColor(colorProperty, c);
        meshRenderer.SetPropertyBlock(mpb);
    }

    void Update()
    {
        timer += Time.deltaTime;
        float t = Mathf.Clamp01(timer / lifetime);

        // Encolhe do scale original até zero ao longo do lifetime.
        transform.localScale = Vector3.Lerp(initialScale, Vector3.zero, t);

        float alpha = 1f - t;
        if (alpha <= minAlpha)
            alpha = 0f;

        ApplyAlpha(alpha);

        if (t >= 1f)
        {
            if (owner != null)
                owner.ReturnGhost(this);
            else
                Destroy(gameObject);
        }
    }

    private void OnDestroy()
    {
        if (bakedMesh != null)
            Destroy(bakedMesh);
    }
}

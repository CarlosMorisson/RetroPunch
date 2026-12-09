using UnityEngine;
using System.Collections;
using System.Collections.Generic;

/// <summary>
/// Emite "ghosts" (after-images) do mesh. Os ghosts são reaproveitados de um pool por emitter:
/// nada de new GameObject / AddComponent / new Material / Destroy a cada 0.05s (era o maior custo de CPU
/// e de GC no Quest). Os ghosts usam o material compartilhado do cubo e o fade é feito via
/// MaterialPropertyBlock, então nenhum material é criado ou destruído.
/// </summary>
public class MeshTrailEmitter : MonoBehaviour
{
    [Header("Trail Settings")]
    public float spawnInterval = 0.05f;
    public float trailLifetime = 0.4f;
    public float minAlpha = 0.05f;
    [Tooltip("Tempo de espera antes de voltar a emitir quando o emitter é desativado e reativado.")]
    public float reactivationDelay = 2f;

    [Header("Hierarchy")]
    public Transform trailParent;

    [Header("Material Source")]
    [Tooltip("Renderer do cubo dono desse emitter. Se definido, os ghosts usam o material atual desse renderer.")]
    public Renderer materialSource;

    private SkinnedMeshRenderer skinnedMesh;
    private MeshRenderer meshRenderer;
    private MeshFilter sourceFilter;
    private bool emitting;
    private Coroutine emitRoutine;
    private bool wasDisabled;
    private float emitAllowedAfter;

    // Quando true, o MeshTrailLimiter decide se este emitter pode emitir (só os N mais perto do player).
    private bool limitedByProximity;
    private bool trailAllowed = true;

    private WaitForSeconds spawnWait;
    private float cachedInterval = -1f;

    private readonly List<MeshTrailGhost> activeGhosts = new List<MeshTrailGhost>();
    private readonly Stack<MeshTrailGhost> freeGhosts = new Stack<MeshTrailGhost>();
    private readonly List<MeshTrailGhost> allGhosts = new List<MeshTrailGhost>();

    void Awake()
    {
        skinnedMesh = GetComponentInChildren<SkinnedMeshRenderer>();
        meshRenderer = GetComponentInChildren<MeshRenderer>();
        if (meshRenderer != null)
            sourceFilter = meshRenderer.GetComponent<MeshFilter>();
    }

    private void OnEnable()
    {
        // Na reativação, recolhe qualquer ghost remanescente e aguarda o delay antes de emitir de novo.
        if (wasDisabled)
        {
            StopAndKillGhosts();
            emitAllowedAfter = Time.time + reactivationDelay;
        }

        if (limitedByProximity)
        {
            // Começa desligado; o limiter liga se estiver entre os mais próximos.
            trailAllowed = false;
            MeshTrailLimiter.Register(this);
        }

        StartTrail();
    }

    // Ao desativar (componente ou GameObject), encerra a emissão e recolhe todos os ghosts.
    private void OnDisable()
    {
        wasDisabled = true;
        if (limitedByProximity)
            MeshTrailLimiter.Unregister(this);
        StopAndKillGhosts();
    }

    /// <summary>
    /// Faz este emitter só emitir quando estiver entre os N mais próximos do player
    /// (ver MeshTrailLimiter). Chamado pelos cubos no Awake.
    /// </summary>
    public void UseProximityLimit()
    {
        if (limitedByProximity) return;
        limitedByProximity = true;

        if (isActiveAndEnabled)
        {
            SetTrailAllowed(false);
            MeshTrailLimiter.Register(this);
        }
    }

    /// <summary>Chamado pelo MeshTrailLimiter. Ao desligar, os ghosts existentes terminam o fade normalmente.</summary>
    public void SetTrailAllowed(bool allowed)
    {
        if (trailAllowed == allowed) return;
        trailAllowed = allowed;

        if (allowed)
            StartTrail();
        else
            StopTrail();
    }

    private void OnDestroy()
    {
        StopTrail();
        for (int i = 0; i < allGhosts.Count; i++)
        {
            if (allGhosts[i] != null)
                Destroy(allGhosts[i].gameObject);
        }
        allGhosts.Clear();
        activeGhosts.Clear();
        freeGhosts.Clear();
    }

    public void StartTrail()
    {
        if (emitting || !isActiveAndEnabled || !trailAllowed)
            return;

        emitting = true;
        // Respeita o reactivationDelay contado a partir da reativação, mesmo que a vaga chegue depois.
        emitRoutine = StartCoroutine(EmitTrail(Mathf.Max(0f, emitAllowedAfter - Time.time)));
    }

    public void StopTrail()
    {
        emitting = false;

        if (emitRoutine != null)
        {
            StopCoroutine(emitRoutine);
            emitRoutine = null;
        }
    }

    /// <summary>
    /// Para a emissão e esconde (devolve ao pool) todos os ghosts ativos deste emitter.
    /// </summary>
    public void StopAndKillGhosts()
    {
        StopTrail();

        for (int i = activeGhosts.Count - 1; i >= 0; i--)
        {
            var ghost = activeGhosts[i];
            if (ghost == null) continue;
            ghost.gameObject.SetActive(false);
            freeGhosts.Push(ghost);
        }

        activeGhosts.Clear();
    }

    /// <summary>Chamado pelo ghost quando termina o fade.</summary>
    internal void ReturnGhost(MeshTrailGhost ghost)
    {
        ghost.gameObject.SetActive(false);
        if (activeGhosts.Remove(ghost))
            freeGhosts.Push(ghost);
    }

    IEnumerator EmitTrail(float delay)
    {
        if (delay > 0f)
            yield return new WaitForSeconds(delay);

        while (emitting && isActiveAndEnabled)
        {
            CreateAfterImage();

            if (spawnWait == null || !Mathf.Approximately(cachedInterval, spawnInterval))
            {
                cachedInterval = spawnInterval;
                spawnWait = new WaitForSeconds(spawnInterval);
            }
            yield return spawnWait;
        }
    }

    void CreateAfterImage()
    {
        if (!emitting || !isActiveAndEnabled)
            return;

        Material sourceMaterial;
        if (materialSource != null)
            sourceMaterial = materialSource.sharedMaterial;
        else if (skinnedMesh != null)
            sourceMaterial = skinnedMesh.sharedMaterial;
        else if (meshRenderer != null)
            sourceMaterial = meshRenderer.sharedMaterial;
        else
            return;

        if (sourceMaterial == null)
            return;

        bool useSkinned = skinnedMesh != null;
        if (!useSkinned && (sourceFilter == null || sourceFilter.sharedMesh == null))
            return;

        MeshTrailGhost ghost = GetGhost();

        Transform gt = ghost.transform;
        gt.SetParent(trailParent, false);
        gt.SetPositionAndRotation(transform.position, transform.rotation);
        gt.localScale = transform.localScale;

        Mesh mesh;
        if (useSkinned)
        {
            mesh = ghost.GetOrCreateBakedMesh();
            skinnedMesh.BakeMesh(mesh);
        }
        else
        {
            mesh = sourceFilter.sharedMesh;
        }

        ghost.gameObject.SetActive(true);
        ghost.Play(this, mesh, sourceMaterial, trailLifetime, minAlpha);
        activeGhosts.Add(ghost);
    }

    private MeshTrailGhost GetGhost()
    {
        while (freeGhosts.Count > 0)
        {
            var g = freeGhosts.Pop();
            if (g != null) return g;
        }

        var go = new GameObject("MeshTrailGhost");
        go.SetActive(false);
        go.AddComponent<MeshFilter>();
        var mr = go.AddComponent<MeshRenderer>();
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        var ghost = go.AddComponent<MeshTrailGhost>();
        allGhosts.Add(ghost);
        return ghost;
    }
}

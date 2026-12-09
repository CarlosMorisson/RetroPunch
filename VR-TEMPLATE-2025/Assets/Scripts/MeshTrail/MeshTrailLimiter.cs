using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Mantém a lista de cubos ativos com MeshTrailEmitter e liga o trail apenas nos
/// <see cref="MaxActiveTrails"/> mais próximos do player (câmera).
///
/// Não usamos a ordem de spawn: cubos saem da lista fora de ordem (quando são acertados)
/// e prefabs diferentes têm velocidades diferentes. Ordenar ~10-20 cubos por distância
/// a cada 0.1s é praticamente de graça.
///
/// Se cria sozinho na primeira vez que um emitter se registra.
/// </summary>
public class MeshTrailLimiter : MonoBehaviour
{
    public static int MaxActiveTrails = 6;
    public static float RefreshInterval = 0.1f;

    private static MeshTrailLimiter instance;
    private static readonly List<MeshTrailEmitter> emitters = new List<MeshTrailEmitter>(64);

    private float[] sqrDistances = new float[64];
    private int[] order = new int[64];
    private float nextRefresh;
    private Transform player;

    public static void Register(MeshTrailEmitter emitter)
    {
        if (emitter == null || emitters.Contains(emitter)) return;
        emitters.Add(emitter);
        EnsureInstance();
        instance.nextRefresh = 0f; // reavalia no próximo frame
    }

    public static void Unregister(MeshTrailEmitter emitter)
    {
        if (emitters.Remove(emitter) && instance != null)
            instance.nextRefresh = 0f; // libera a vaga para o próximo mais perto
    }

    private static void EnsureInstance()
    {
        if (instance != null) return;
        var go = new GameObject(nameof(MeshTrailLimiter));
        DontDestroyOnLoad(go);
        instance = go.AddComponent<MeshTrailLimiter>();
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    private void LateUpdate()
    {
        if (Time.time < nextRefresh) return;
        nextRefresh = Time.time + RefreshInterval;

        if (player == null)
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            player = cam.transform;
        }

        // Remove referências destruídas (troca de cena etc.)
        for (int i = emitters.Count - 1; i >= 0; i--)
            if (emitters[i] == null) emitters.RemoveAt(i);

        int count = emitters.Count;
        if (count == 0) return;

        if (sqrDistances.Length < count)
        {
            sqrDistances = new float[count * 2];
            order = new int[count * 2];
        }

        Vector3 p = player.position;
        for (int i = 0; i < count; i++)
        {
            sqrDistances[i] = (emitters[i].transform.position - p).sqrMagnitude;
            order[i] = i;
        }

        // Seleção parcial: só precisamos dos N primeiros.
        int limit = Mathf.Min(MaxActiveTrails, count);
        for (int i = 0; i < limit; i++)
        {
            int best = i;
            for (int j = i + 1; j < count; j++)
                if (sqrDistances[order[j]] < sqrDistances[order[best]]) best = j;
            (order[i], order[best]) = (order[best], order[i]);
        }

        for (int i = 0; i < count; i++)
            emitters[order[i]].SetTrailAllowed(i < limit);
    }
}

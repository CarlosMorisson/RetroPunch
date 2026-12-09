using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Jogador automático (só para gravação). Move a cabeça e as mãos do XR Origin e acerta os cubos
/// usando os mesmos caminhos de acerto do jogo (HandHitAssist / colisão / flecha), então todo o feedback
/// (partículas, som, energia da música, pontuação) acontece igual a uma partida real.
///
/// - PunchCube: soca quando o cubo entra na zona de acerto (mesma checagem de overlap do cubo).
/// - MultiPunchCube: alterna as mãos, um ponto por soco.
/// - PushCube: empurra na direção do portal certo.
/// - ShootCube: aponta e dispara uma flecha do pool "Arrow".
/// </summary>
[DefaultExecutionOrder(50)]
public class AutoPlayBot : MonoBehaviour
{
    [Header("Rig (preenchido pelo AutoPlayDirector se vazio)")]
    public Transform head;
    public Transform leftHand;
    public Transform rightHand;

    [Header("Postura (relativa à cabeça, eixos do jogador)")]
    public Vector3 leftRest = new Vector3(-0.2f, -0.36f, 0.26f);
    public Vector3 rightRest = new Vector3(0.2f, -0.36f, 0.26f);
    [Tooltip("Rotação local das mãos em repouso (graus), relativa à direção do jogador.")]
    public Vector3 restEuler = new Vector3(20f, 0f, 0f);

    [Header("Golpe")]
    [Tooltip("Distância (m) da cabeça em que a mão encontra o cubo (alcance do braço).")]
    public float reach = 0.55f;
    [Tooltip("Alcance extra (m) para cubos parados na frente do jogador (braço esticado).")]
    public float stretchReach = 0.45f;
    [Tooltip("Quanto tempo (s) antes de o cubo chegar no alcance o soco começa.")]
    public float strikeLeadTime = 0.18f;
    [Tooltip("Velocidade (m/s) da mão no soco.")]
    public float punchSpeed = 7f;
    [Tooltip("Distância (m) da mão até o alvo para contar o contato.")]
    public float contactDistance = 0.1f;
    [Tooltip("Tempo máximo (s) que a mão segura no cubo esperando ele ficar válido.")]
    public float maxHoldTime = 0.7f;
    [Tooltip("Suavização (s) da volta para a guarda.")]
    public float recoverSmoothTime = 0.12f;
    [Tooltip("Cubos mais longe que isso (m) são ignorados.")]
    public float maxTrackDistance = 25f;

    [Header("Push")]
    public float pushHandSpeed = 3.5f;

    [Header("Shoot")]
    public string arrowPoolTag = "Arrow";
    public float arrowSpeed = 28f;
    [Tooltip("Distância (m) em que a flecha é disparada.")]
    public float shootDistance = 9f;
    public float shootCooldown = 0.35f;

    [Header("Humanizar")]
    [Tooltip("Erro de mira (m) aleatório no ponto do soco.")]
    public float aimJitter = 0.025f;
    [Range(0f, 1f)] [Tooltip("Chance de errar de propósito (0 = perfeito).")]
    public float missChance = 0f;
    [Tooltip("Balanço da cabeça/corpo acompanhando os golpes.")]
    public bool animateHead = true;
    public float headLean = 0.06f;
    public float idleBob = 0.012f;

    [Header("Física")]
    [Tooltip("Mãos não colidem com os cubos (o acerto é aplicado pelo bot). Evita erros de esbarrão.")]
    public bool ignoreCubeCollisions = true;

    [Header("Debug")]
    public bool logMisses = false;

    /// <summary>Disparado em cada acerto do bot (posição do impacto). A câmera usa para tremer.</summary>
    public event System.Action<Vector3> OnBotHit;

    /// <summary>Acertos do bot e cubos que passaram sem serem acertados (para conferir antes de gravar).</summary>
    public int HitCount { get; private set; }
    public int MissedCount { get; private set; }

    public Vector3 PlayerForward => playerRotation * Vector3.forward;
    public Quaternion PlayerRotation => playerRotation;

    private enum HandState { Idle, Strike, Recover }

    private class Hand
    {
        public bool isLeft;
        public Transform transform;
        public HandState state;
        public CubeCollider target;
        public PunchPoint point;
        public Vector3 aimOffset;
        public float stateTime;
        public Vector3 velocity;
        public Vector3 lastPosition;
    }

    private class Track
    {
        public Vector3 lastPosition;
        public Vector3 velocity;
        public float seenTime;
        public bool done;
        public bool skip;
        public float nextShotTime;
        public Hand owner;
    }

    private readonly Hand left = new Hand { isLeft = true };
    private readonly Hand right = new Hand { isLeft = false };
    private readonly Dictionary<CubeCollider, Track> tracks = new Dictionary<CubeCollider, Track>();
    private readonly List<CubeCollider> removeBuffer = new List<CubeCollider>();
    private CubeCollider[] cubes = new CubeCollider[0];
    private float nextRefresh;

    private Quaternion playerRotation = Quaternion.identity;
    private Vector3 headBase;
    private Vector3 headLeanCurrent, headLeanVelocity;
    private PortalFeedback[] portals = new PortalFeedback[0];

    private void Start()
    {
        if (head != null)
        {
            headBase = head.position;
            Vector3 flat = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            playerRotation = Quaternion.LookRotation(flat.sqrMagnitude > 1e-4f ? flat : Vector3.forward);
        }

        left.transform = leftHand;
        right.transform = rightHand;
        foreach (Hand h in new[] { left, right })
        {
            if (h.transform == null) continue;
            h.transform.position = RestPosition(h);
            h.lastPosition = h.transform.position;
        }

        portals = FindObjectsByType<PortalFeedback>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
    }

    /// <summary>Define a frente do jogador (os cubos vêm dessa direção).</summary>
    public void SetPlayerForward(Vector3 forward)
    {
        Vector3 flat = Vector3.ProjectOnPlane(forward, Vector3.up);
        if (flat.sqrMagnitude > 1e-4f)
            playerRotation = Quaternion.LookRotation(flat);
    }

    private void LateUpdate()
    {
        if (head == null)
            return;

        float dt = Time.deltaTime;
        if (dt <= 0f)
            return;

        RefreshCubes();
        UpdateTracks(dt);
        AssignTargets();

        UpdateHand(left, dt);
        UpdateHand(right, dt);

        if (animateHead)
            UpdateHead(dt);
    }

    #region Targets

    private void RefreshCubes()
    {
        if (Time.time < nextRefresh)
            return;
        nextRefresh = Time.time + 0.1f;
        cubes = FindObjectsByType<CubeCollider>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        UpdateCollisionIgnores();
        if (portals.Length == 0)
            portals = FindObjectsByType<PortalFeedback>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
    }

    /// <summary>
    /// As mãos do bot não colidem fisicamente com os cubos: o golpe é aplicado só pelo caminho de assistência
    /// (TryHandAssistHit/TryPlayerHit), na hora certa. Sem isso, a mão em repouso ou indo para um alvo
    /// esbarra em outros cubos fora da zona de acerto e o jogo conta erro.
    /// A zona de acerto do PunchCube (Physics.CheckSphere) continua enxergando os colliders da mão.
    /// </summary>
    private void UpdateCollisionIgnores()
    {
        if (!ignoreCubeCollisions)
            return;

        handColliders.Clear();
        foreach (Transform t in new[] { leftHand, rightHand })
        {
            if (t == null) continue;
            t.GetComponentsInChildren(false, colliderBuffer);
            foreach (Collider c in colliderBuffer)
                if (!c.isTrigger) handColliders.Add(c);
        }

        foreach (CubeCollider cube in cubes)
        {
            if (cube == null) continue;
            cube.GetComponentsInChildren(true, cubeColliderBuffer);
            foreach (Collider cubeCol in cubeColliderBuffer)
            {
                if (cubeCol.isTrigger) continue;
                foreach (Collider handCol in handColliders)
                {
                    if (ignoredPairs.Add((handCol.GetInstanceID(), cubeCol.GetInstanceID())))
                        Physics.IgnoreCollision(handCol, cubeCol, true);
                }
            }
        }
    }

    private readonly List<Collider> handColliders = new List<Collider>();
    private readonly List<Collider> cubeColliderBuffer = new List<Collider>();
    private readonly HashSet<(int, int)> ignoredPairs = new HashSet<(int, int)>();

    private void UpdateTracks(float dt)
    {
        float now = Time.time;
        foreach (CubeCollider cube in cubes)
        {
            if (cube == null || !cube.isActiveAndEnabled || !IsGameCube(cube))
                continue;

            // Já acertado/errado (animação de quebra ou de falha): não é mais alvo
            if (cube.IsResolved)
            {
                if (tracks.TryGetValue(cube, out Track resolved))
                    resolved.done = true;
                continue;
            }

            Vector3 position = cube.transform.position;
            if (!tracks.TryGetValue(cube, out Track track))
            {
                track = new Track { lastPosition = position, skip = Random.value < missChance };
                tracks.Add(cube, track);
            }
            else
            {
                Vector3 velocity = (position - track.lastPosition) / dt;
                track.velocity = Vector3.Lerp(track.velocity, velocity, 0.5f);
                track.lastPosition = position;
            }
            track.seenTime = now;
        }

        // Cubos que sumiram (voltaram ao pool) saem da lista; se voltarem, é um novo ciclo de vida
        removeBuffer.Clear();
        foreach (var pair in tracks)
        {
            if (pair.Key == null || !pair.Key.isActiveAndEnabled || now - pair.Value.seenTime > 0.25f)
                removeBuffer.Add(pair.Key);
        }
        foreach (CubeCollider cube in removeBuffer)
        {
            if (tracks.TryGetValue(cube, out Track t))
            {
                if (!t.done && !t.skip)
                {
                    MissedCount++;
                    if (logMisses && cube != null)
                        Debug.Log($"[AutoPlay] perdeu {cube.GetType().Name} '{cube.name}' em {t.lastPosition:F2} dist={(t.lastPosition - head.position).magnitude:F2} owner={(t.owner != null ? (t.owner.isLeft ? "L" : "R") + ":" + t.owner.state : "-")} vel={t.velocity:F1}");
                }
                if (t.owner != null && t.owner.target == cube)
                    BeginRecover(t.owner);
            }
            tracks.Remove(cube);
        }
    }

    private static bool IsGameCube(CubeCollider cube)
    {
        return cube is PunchCube || cube is MultiPunchCube || cube is PushCube || cube is ShootCube;
    }

    private void AssignTargets()
    {
        Vector3 headPos = head.position;
        CubeCollider best = null;
        float bestTime = float.MaxValue;

        foreach (var pair in tracks)
        {
            CubeCollider cube = pair.Key;
            Track track = pair.Value;
            if (track.done || track.skip)
                continue;

            if (cube is ShootCube)
            {
                TryShoot(cube, track);
                continue;
            }

            if (track.owner != null && !(cube is MultiPunchCube))
                continue;

            Vector3 toCube = cube.transform.position - headPos;
            float distance = toCube.magnitude;
            if (distance > maxTrackDistance)
                continue;

            // Já passou do jogador
            if (Vector3.Dot(toCube, PlayerForward) < -0.1f)
                continue;

            float closing = -Vector3.Dot(track.velocity, toCube / Mathf.Max(distance, 1e-4f));
            float timeToReach = distance <= reach ? 0f : (closing > 0.05f ? (distance - reach) / closing : float.MaxValue);
            // Cubo parado na frente do jogador (ex.: MultiPunch) ao alcance do braço esticado
            if (closing <= 0.05f && distance <= reach + stretchReach)
                timeToReach = 0f;

            if (timeToReach <= strikeLeadTime && timeToReach < bestTime)
            {
                best = cube;
                bestTime = timeToReach;
            }
        }

        if (best == null)
            return;

        Track bestTrack = tracks[best];

        if (best is MultiPunchCube multi)
        {
            // As duas mãos podem trabalhar no mesmo cubo, cada uma num ponto
            foreach (Hand hand in HandsByPreference(best.transform.position))
            {
                if (hand.state != HandState.Idle || hand.transform == null)
                    continue;
                PunchPoint point = PickPoint(multi, hand);
                if (point == null)
                    break;
                StartStrike(hand, best, point);
                bestTrack.owner = hand;
            }
            return;
        }

        Hand free = null;
        foreach (Hand hand in HandsByPreference(best.transform.position))
        {
            if (hand.state == HandState.Idle && hand.transform != null)
            {
                free = hand;
                break;
            }
        }

        if (free == null)
            return;

        StartStrike(free, best, null);
        bestTrack.owner = free;
    }

    /// <summary>Mão do mesmo lado do cubo primeiro.</summary>
    private IEnumerable<Hand> HandsByPreference(Vector3 cubePosition)
    {
        float side = Vector3.Dot(cubePosition - head.position, playerRotation * Vector3.right);
        if (side < 0f) { yield return left; yield return right; }
        else { yield return right; yield return left; }
    }

    private PunchPoint PickPoint(MultiPunchCube cube, Hand hand)
    {
        Hand other = hand == left ? right : left;
        PunchPoint best = null;
        float bestDistance = float.MaxValue;
        Vector3 from = hand.transform.position;

        foreach (PunchPoint point in cube.punchPoints)
        {
            if (point == null || point.isTouched || point.sphere == null)
                continue;
            if (other.target == cube && other.point == point && other.state == HandState.Strike)
                continue;

            float d = (point.sphere.position - from).sqrMagnitude;
            if (d < bestDistance)
            {
                bestDistance = d;
                best = point;
            }
        }
        return best;
    }

    #endregion

    #region Hands

    private void StartStrike(Hand hand, CubeCollider cube, PunchPoint point)
    {
        hand.state = HandState.Strike;
        hand.target = cube;
        hand.point = point;
        hand.stateTime = 0f;
        hand.aimOffset = Random.insideUnitSphere * aimJitter;
    }

    private void BeginRecover(Hand hand)
    {
        hand.state = HandState.Recover;
        hand.target = null;
        hand.point = null;
        hand.stateTime = 0f;
    }

    private void AbortStrike(Hand hand, Track track)
    {
        if (track.owner == hand)
            track.owner = null;
        BeginRecover(hand);
    }

    private void UpdateHand(Hand hand, float dt)
    {
        Transform t = hand.transform;
        if (t == null)
            return;

        hand.stateTime += dt;

        switch (hand.state)
        {
            case HandState.Idle:
            {
                Vector3 rest = RestPosition(hand) + Vector3.up * Mathf.Sin(Time.time * 2.1f + (hand.isLeft ? 0f : 1.3f)) * idleBob;
                t.position = Vector3.SmoothDamp(t.position, rest, ref hand.velocity, recoverSmoothTime);
                t.rotation = Quaternion.Slerp(t.rotation, RestRotation(), 10f * dt);
                break;
            }

            case HandState.Recover:
            {
                t.position = Vector3.SmoothDamp(t.position, RestPosition(hand), ref hand.velocity, recoverSmoothTime);
                t.rotation = Quaternion.Slerp(t.rotation, RestRotation(), 12f * dt);
                if (hand.stateTime > recoverSmoothTime * 2.5f)
                    hand.state = HandState.Idle;
                break;
            }

            case HandState.Strike:
                UpdateStrike(hand, dt);
                break;
        }

        hand.lastPosition = t.position;
    }

    private void UpdateStrike(Hand hand, float dt)
    {
        CubeCollider cube = hand.target;
        Transform t = hand.transform;

        if (cube == null || !cube.isActiveAndEnabled || !tracks.TryGetValue(cube, out Track track) || track.done)
        {
            BeginRecover(hand);
            return;
        }

        Vector3 targetPoint = hand.point != null && hand.point.sphere != null ? hand.point.sphere.position : cube.transform.position;
        Vector3 aim;
        if (cube is PunchCube zoneCube && zoneCube.overlapCenter != null)
        {
            // O PunchCube só aceita o soco quando um collider da mão (overlapMask) encosta no overlapCenter:
            // posiciona a mão de forma que esse collider fique exatamente lá
            targetPoint = zoneCube.overlapCenter.position;
            aim = targetPoint - HandColliderOffset(t, zoneCube.overlapMask, targetPoint) + hand.aimOffset * 0.5f;
        }
        else
        {
            // Encosta na face do cubo virada para o jogador
            Vector3 toHead = (head.position - targetPoint).normalized;
            aim = targetPoint + toHead * 0.06f + hand.aimOffset;
        }

        Vector3 previous = t.position;
        t.position = Vector3.MoveTowards(t.position, aim, punchSpeed * dt);
        Vector3 travel = t.position - previous;
        if (travel.sqrMagnitude > 1e-6f)
            t.rotation = Quaternion.Slerp(t.rotation, Quaternion.LookRotation(travel.normalized, playerRotation * Vector3.up) * Quaternion.Euler(restEuler * 0.3f), 20f * dt);

        bool touching = (t.position - aim).sqrMagnitude <= contactDistance * contactDistance;
        if (!touching)
        {
            if (hand.stateTime > maxHoldTime + 0.5f)
                AbortStrike(hand, track);
            return;
        }

        // PunchCube só aceita o soco dentro da zona de acerto: segura a mão no cubo até lá.
        // Se demorar demais, solta sem socar (socar fora da zona conta como erro) e tenta de novo.
        if (cube is PunchCube punch && !IsInsideHitZone(punch))
        {
            if (hand.stateTime > maxHoldTime)
                AbortStrike(hand, track);
            return;
        }

        Vector3 handVelocity = travel / dt;
        bool hit = ApplyHit(hand, cube, track, t.position, targetPoint, handVelocity);
        if (hit)
        {
            HitCount++;
            OnBotHit?.Invoke(targetPoint);
        }
        else
        {
            MissedCount++;
            if (logMisses)
                Debug.Log($"[AutoPlay] golpe recusado {cube.GetType().Name} '{cube.name}' dist={(targetPoint - head.position).magnitude:F2} hold={hand.stateTime:F2}");
        }

        BeginRecover(hand);
    }

    private bool ApplyHit(Hand hand, CubeCollider cube, Track track, Vector3 handPosition, Vector3 contactPoint, Vector3 handVelocity)
    {
        GameObject hitter = Hitter(hand);

        switch (cube)
        {
            case MultiPunchCube multi:
            {
                bool ok = multi.TryHandAssistHit(hitter, hand.point != null && hand.point.sphere != null ? hand.point.sphere.position : handPosition, contactPoint);
                // A colisão física da mão pode ter marcado o ponto antes: conta como o mesmo golpe
                ok |= hand.point != null && hand.point.isTouched;
                if (AllTouched(multi))
                    track.done = true;
                track.owner = null;
                return ok;
            }

            case PunchCube punch:
                track.done = true;
                // Se a colisão física da mão já resolveu o cubo neste frame, conta como o mesmo golpe
                return punch.TryHandAssistHit(hitter, handPosition, contactPoint) || punch.IsResolved;

            case PushCube push:
            {
                track.done = true;
                Vector3 direction = PushDirection(push);
                return push.TryPlayerHit(hitter, contactPoint, direction, direction * pushHandSpeed);
            }
        }

        return false;
    }

    /// <summary>Distância do transform da mão até o collider dela (da layer pedida) mais perto do alvo.</summary>
    private static Vector3 HandColliderOffset(Transform hand, LayerMask mask, Vector3 target)
    {
        Vector3 best = Vector3.zero;
        float bestDistance = float.MaxValue;
        hand.GetComponentsInChildren(false, colliderBuffer);
        foreach (Collider c in colliderBuffer)
        {
            if (!c.enabled || (mask.value & (1 << c.gameObject.layer)) == 0)
                continue;
            Vector3 center = c.bounds.center;
            float d = (center - target).sqrMagnitude;
            if (d < bestDistance)
            {
                bestDistance = d;
                best = center - hand.position;
            }
        }
        return best;
    }

    private static readonly List<Collider> colliderBuffer = new List<Collider>();

    private static bool AllTouched(MultiPunchCube cube)
    {
        foreach (PunchPoint p in cube.punchPoints)
            if (p != null && !p.isTouched)
                return false;
        return true;
    }

    // Mesmo estado que o PunchCube usa para aceitar o soco (calculado no Update dele)
    private static bool IsInsideHitZone(PunchCube cube) => cube.overlapCenter == null || cube.IsInHitZone;

    private Vector3 PushDirection(PushCube cube)
    {
        PortalFeedback best = null;
        float bestDistance = float.MaxValue;
        Vector3 position = cube.transform.position;
        bool anyPortal = cube.pushDirection == PushType.Freeze || cube.pushDirection == PushType.Power;

        foreach (PortalFeedback portal in portals)
        {
            if (portal == null || !portal.isActiveAndEnabled)
                continue;
            if (!anyPortal && portal.PushType != cube.pushDirection)
                continue;

            Transform center = portal.PortalTransform != null ? portal.PortalTransform : portal.transform;
            float d = (center.position - position).sqrMagnitude;
            if (d < bestDistance)
            {
                bestDistance = d;
                best = portal;
            }
        }

        if (best == null)
            return PlayerForward;

        Transform c = best.PortalTransform != null ? best.PortalTransform : best.transform;
        return (c.position - position).normalized;
    }

    private void TryShoot(CubeCollider cube, Track track)
    {
        if (Time.time < track.nextShotTime || ObjectPooler.Instance == null)
            return;

        Vector3 headPos = head.position;
        Vector3 cubePos = cube.transform.position;
        if ((cubePos - headPos).sqrMagnitude > shootDistance * shootDistance)
            return;

        Hand hand = null;
        foreach (Hand h in HandsByPreference(cubePos))
        {
            if (h.state == HandState.Idle && h.transform != null)
            {
                hand = h;
                break;
            }
        }
        if (hand == null)
            return;

        Vector3 origin = hand.transform.position;
        float flightTime = (cubePos - origin).magnitude / arrowSpeed;
        Vector3 aimPoint = cubePos + track.velocity * flightTime;
        Vector3 direction = (aimPoint - origin).normalized;

        GameObject arrow = ObjectPooler.Instance.SpawnFromPool(arrowPoolTag, origin, Quaternion.LookRotation(direction));
        if (arrow == null)
            return;

        if (arrow.TryGetComponent(out Rigidbody rb))
        {
            rb.isKinematic = false;
            rb.linearVelocity = direction * arrowSpeed;
        }
        if (arrow.TryGetComponent(out ArrowProjectile projectile))
            projectile.Initialize(direction, arrowSpeed);
        HitCount++;

        // Mão "solta" a flecha: dá um tranco para frente e volta para a guarda
        hand.transform.rotation = Quaternion.LookRotation(direction, playerRotation * Vector3.up);
        hand.transform.position = origin + direction * 0.08f;
        BeginRecover(hand);

        // Se a flecha errar, tenta de novo depois de um tempo
        track.nextShotTime = Time.time + Mathf.Max(1f, shootCooldown);
    }

    private GameObject Hitter(Hand hand)
    {
        SwitchHandsController controller = SwitchHandsController.Instance;
        if (controller != null && controller.currentBothHands != null)
        {
            HandSwitch slot = hand.isLeft ? controller.currentBothHands.LeftHand : controller.currentBothHands.RightHand;
            if (slot != null && slot.handObject != null && slot.handObject.activeInHierarchy)
                return slot.handObject;
        }
        return hand.transform.gameObject;
    }

    private Vector3 RestPosition(Hand hand)
    {
        Vector3 local = hand.isLeft ? leftRest : rightRest;
        Vector3 basePos = head != null ? head.position : transform.position;
        return basePos + playerRotation * local;
    }

    private Quaternion RestRotation() => playerRotation * Quaternion.Euler(restEuler);

    #endregion

    #region Head

    private void UpdateHead(float dt)
    {
        // Inclina o corpo para o lado da mão que está socando
        Vector3 lean = Vector3.zero;
        if (left.state == HandState.Strike) lean += playerRotation * new Vector3(-headLean, -headLean * 0.3f, headLean * 0.5f);
        if (right.state == HandState.Strike) lean += playerRotation * new Vector3(headLean, -headLean * 0.3f, headLean * 0.5f);

        float t = Time.time;
        Vector3 idle = playerRotation * new Vector3(Mathf.Sin(t * 0.7f) * 0.02f, Mathf.Sin(t * 1.4f) * idleBob, 0f);

        headLeanCurrent = Vector3.SmoothDamp(headLeanCurrent, lean, ref headLeanVelocity, 0.15f);
        head.position = headBase + headLeanCurrent + idle;

        // Olha um pouco para o cubo mais próximo
        Vector3 lookTarget = head.position + PlayerForward * 3f + Vector3.down * 0.4f;
        float bestDistance = float.MaxValue;
        foreach (var pair in tracks)
        {
            if (pair.Key == null || pair.Value.done) continue;
            float d = (pair.Key.transform.position - head.position).sqrMagnitude;
            if (d < bestDistance && Vector3.Dot(pair.Key.transform.position - head.position, PlayerForward) > 0.3f)
            {
                bestDistance = d;
                lookTarget = Vector3.Lerp(lookTarget, pair.Key.transform.position, 0.6f);
            }
        }
        Quaternion look = Quaternion.LookRotation(lookTarget - head.position, Vector3.up);
        head.rotation = Quaternion.Slerp(head.rotation, look, 4f * dt);
    }

    #endregion
}

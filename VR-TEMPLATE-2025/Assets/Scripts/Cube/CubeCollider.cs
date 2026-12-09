using DG.Tweening;
using System;
using System.Collections;
using UnityEngine;

public class CubeCollider : MonoBehaviour
{
    #region Lifecycle Events
    public event Action OnEnabled;
    public event Action OnDisabled;

    #endregion

    #region Collision Events

    public event Action<Collision> OnCollisionEnterEvent;
    public event Action<Collision> OnCollisionStayEvent;
    public event Action<Collision> OnCollisionExitEvent;

    public event Action<Collider> OnTriggerEnterEvent;
    public event Action<Collider> OnTriggerStayEvent;
    public event Action<Collider> OnTriggerExitEvent;

    #endregion

    #region Condition Events

    public event Action OnSuccess;
    public event Action OnFail;

    #endregion

    [Header("Tempo de vida do cubo")]
    [Range(5, 30)]
    public float CubeLifeTime;

    protected const string WALL_TAG="Wall";
    protected const string PLAYER_TAG = "Player";
    private const float WAIT_TIME=2f;

    // Trava de toque: apenas um toque do jogador � registrado por ciclo de vida (reseta no OnEnable).
    protected bool IsTouchLocked { get; private set; }
    // Trava de resultado: sucesso/falha s� podem ser disparados uma vez por ciclo de vida.
    public bool IsResolved { get; private set; }

    // Cubos ativos na cena (sem alocar/buscar por frame). Usado pelo CubeProximityFader da câmera.
    public static readonly System.Collections.Generic.List<CubeCollider> ActiveCubes = new System.Collections.Generic.List<CubeCollider>();

    // Identifica o ciclo de vida atual; retornos ao pool agendados em ciclos anteriores s�o ignorados.
    private int lifeId;
    private bool returnScheduled;

    #region Unity Lifecycle

    protected virtual void OnEnable()
    {
        lifeId++;
        returnScheduled = false;
        IsTouchLocked = false;
        IsResolved = false;

        ActiveCubes.Add(this);
        OnEnabled?.Invoke();
        GameState.OnGameStateChanged += GameStateChanged;
        StartRun();
    }
    public void StartRun()
    {
        Transform parent = transform.parent;
        if (parent != null)
        {
            CubeMovemment move = parent.GetComponent<CubeMovemment>();
            if (move != null && move.enableSpeed != 0)
            {
                move.normalSpeed = move.enableSpeed;
            }
        }
    }
    public void StopRun()
    {
        Transform parent = transform.parent;
        if (parent != null && parent.TryGetComponent<CubeMovemment>(out var move))
            move.normalSpeed = 0;
    }
    public void FinishRun()
    {
        StopRun();
        transform.DOScale(Vector3.zero, 1f)
            .SetEase(Ease.InBack);
    }
    void GameStateChanged(State newState)
    {
        switch (newState)
        {
            case State.Game:
                StartRun();
                break;
            case State.Pause:
                StopRun();
                break;
            case State.End:
                FinishRun();
                print("chamou");
                break;
        }
    }
    /// <summary>
    /// Registra o toque do jogador. Retorna false se o cubo j� foi tocado ou j� foi resolvido.
    /// </summary>
    protected bool TryLockTouch()
    {
        if (IsTouchLocked || IsResolved)
            return false;

        IsTouchLocked = true;
        return true;
    }

    /// <summary>
    /// Marca o cubo como resolvido (sucesso/falha). Retorna false se j� estava resolvido.
    /// </summary>
    protected bool TryResolve()
    {
        if (IsResolved)
            return false;

        IsResolved = true;
        return true;
    }

    protected void ReturnToPool(string poolTag)
    {
        // Evita agendar o retorno mais de uma vez no mesmo ciclo de vida.
        if (returnScheduled)
            return;
        returnScheduled = true;

        // Hospedada no ObjectPooler (sempre ativo) para sobreviver caso este GameObject
        // seja desativado imediatamente pelo feedback de sucesso/falha.
        if (ObjectPooler.Instance != null)
            ObjectPooler.Instance.StartCoroutine(WaitReturnToPool(poolTag, lifeId));
        else
            StartCoroutine(WaitReturnToPool(poolTag, lifeId));
    }
    private IEnumerator WaitReturnToPool(string poolTag, int scheduledLifeId)
    {
        yield return new WaitForSeconds(WAIT_TIME);

        // O cubo j� voltou ao pool e foi reutilizado: n�o desativar o cubo novo.
        if (scheduledLifeId != lifeId)
            yield break;
        ObjectPooler.Instance.ReturnToPool(
            poolTag,
            transform.parent.gameObject
        );
        transform.parent.gameObject.SetActive(false);
    }
    protected virtual void OnDisable()
    {
        ActiveCubes.Remove(this);
        GameState.OnGameStateChanged -= GameStateChanged;
        OnDisabled?.Invoke();
    }

    #endregion

    #region Collision

    protected virtual void OnCollisionEnter(Collision collision)
    {
        // O cubo so pode colidir com as maos/armas do jogador, a parede de game over e o portal (Push).
        // Qualquer outra coisa (fragmentos de feedback, props, colliders soltos) fazia o cubo parar
        // (RegisterHit -> StopRun) e ele ficava parado no ar. Agora essa colisao e desligada na fisica.
        if (!IsAllowedCollider(collision.collider))
        {
            IgnoreForeignCollider(collision.collider);
            return;
        }

        OnCollisionEnterEvent?.Invoke(collision);

        // Parede � tratada nas subclasses; aqui chamava HandleFail em duplicidade.
        RegisterHit();
    }

    /// <summary>
    /// Som de impacto + para o movimento do cubo. Usado pela colisão e por detecções manuais (ex: sweep da raquete).
    /// </summary>
    protected void RegisterHit()
    {
        if (IsResolved)
            return;

        AudioController.Instance.Play("Hit");
        StopRun();
    }

    protected virtual void OnCollisionStay(Collision collision)
    {
        if (!IsAllowedCollider(collision.collider))
        {
            IgnoreForeignCollider(collision.collider);
            return;
        }
        OnCollisionStayEvent?.Invoke(collision);
    }

    private const string PORTAL_TAG = "Portal";
    private static readonly System.Collections.Generic.HashSet<int> loggedForeign = new System.Collections.Generic.HashSet<int>();
    private Collider[] ownColliders;
    private Rigidbody ownBody;

    /// <summary>Colisoes permitidas: maos/armas do jogador (Player), parede de game over (Wall) e portal do Push.</summary>
    protected static bool IsAllowedCollider(Collider other)
    {
        if (other == null)
            return false;
        GameObject go = other.gameObject;
        return go.CompareTag(PLAYER_TAG) || go.CompareTag(WALL_TAG) || go.CompareTag(PORTAL_TAG);
    }

    /// <summary>Desliga a colisao entre este cubo e um collider que nao deveria toca-lo, e desfaz o empurrao.</summary>
    private void IgnoreForeignCollider(Collider other)
    {
        if (other == null)
            return;

        if (ownColliders == null)
            ownColliders = GetComponentsInChildren<Collider>(true);
        foreach (var own in ownColliders)
            if (own != null)
                Physics.IgnoreCollision(own, other, true);

        if (ownBody == null)
            ownBody = GetComponent<Rigidbody>();
        if (ownBody != null && !ownBody.isKinematic)
        {
            ownBody.linearVelocity = Vector3.zero;
            ownBody.angularVelocity = Vector3.zero;
        }

        // Loga uma vez por objeto, para identificar no headset quem estava atrapalhando
        if (loggedForeign.Add(other.GetInstanceID()))
        {
            string path = other.name;
            Transform t = other.transform.parent;
            while (t != null) { path = t.name + "/" + path; t = t.parent; }
            Debug.LogWarning($"[CubeCollider] colisao ignorada: {path} (tag={other.tag}, layer={LayerMask.LayerToName(other.gameObject.layer)})");
        }
    }

    protected virtual void OnCollisionExit(Collision collision)
    {
        OnCollisionExitEvent?.Invoke(collision);
    }

    #endregion

    #region Trigger

    protected virtual void OnTriggerEnter(Collider other)
    {
        OnTriggerEnterEvent?.Invoke(other);

    }

    protected virtual void OnTriggerStay(Collider other)
    {
        OnTriggerStayEvent?.Invoke(other);
    }

    protected virtual void OnTriggerExit(Collider other)
    {
        OnTriggerExitEvent?.Invoke(other);
    }

    #endregion

    #region Condition Logic

    /// <summary>
    /// Condi��o para o sucesso da colis�o (pode ser sobrescrita nas subclasses)
    /// </summary>
    protected virtual bool ConcludeCondition(GameObject other)
    {
        return false;
    }

    protected virtual void HandleSuccess()
    {
        if (!TryResolve())
            return;

        StopParentMovement();
        OnSuccess?.Invoke();

    }
    private void StopParentMovement()
    {
        Transform parent = transform.parent;
        if (parent == null) return;

        if (parent.TryGetComponent<CubeMovemment>(out var move))
            move.normalSpeed = 0f;

        if (parent.TryGetComponent<Rigidbody>(out var rb))
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.Sleep();
        }
    }
    // CubeCollider � HandleFail reseta f�sica imediatamente, n�o espera o pool
    protected virtual void HandleFail()
    {
        if (!TryResolve())
            return;

        StopParentMovement();

        OnFail?.Invoke();
    }

    #endregion
}

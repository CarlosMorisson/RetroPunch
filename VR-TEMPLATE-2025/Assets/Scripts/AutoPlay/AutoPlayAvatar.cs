using UnityEngine;

/// <summary>
/// Corpo do jogador visto pela câmera de terceira pessoa.
///
/// HOJE: monta um boneco placeholder (tronco + cabeça) que segue a cabeça do bot — as mãos já são os
/// modelos de mão/itens do próprio jogo.
///
/// QUANDO O MODELO 3D CHEGAR:
/// 1. Coloque o personagem (com Animator humanoide) como filho deste objeto e arraste-o em "Model Root".
/// 2. "Build Placeholder" é desligado sozinho quando há modelo.
/// 3. Os alvos de IK (Head/Left/Right Target) já seguem a cabeça e as mãos do bot: ligue-os num
///    Rig do Animation Rigging (Two Bone IK nos braços + Multi-Aim na cabeça) ou use o OnAnimatorIK
///    (já implementado abaixo, basta marcar "IK Pass" na layer do Animator).
/// </summary>
[DefaultExecutionOrder(60)]
public class AutoPlayAvatar : MonoBehaviour
{
    [Header("Fontes (bot)")]
    public Transform head;
    public Transform leftHand;
    public Transform rightHand;
    public AutoPlayBot bot;

    [Header("Modelo 3D (futuro)")]
    public Transform modelRoot;
    public Animator animator;
    [Tooltip("Distância (m) dos olhos até a base do modelo (altura do personagem até os olhos).")]
    public float eyeHeight = 1.62f;
    [Range(0f, 1f)] public float handIKWeight = 1f;
    [Range(0f, 1f)] public float lookWeight = 0.8f;

    [Header("Alvos de IK (gerados)")]
    public Transform headTarget;
    public Transform leftHandTarget;
    public Transform rightHandTarget;

    [Header("Placeholder")]
    public bool buildPlaceholder = true;
    public Color bodyColor = new Color(0.15f, 0.9f, 1f);

    private Transform body;
    private Transform placeholderHead;
    private float bodyYaw;

    private void Awake()
    {
        headTarget = EnsureTarget(headTarget, "IK Head Target");
        leftHandTarget = EnsureTarget(leftHandTarget, "IK Left Hand Target");
        rightHandTarget = EnsureTarget(rightHandTarget, "IK Right Hand Target");

        if (animator == null && modelRoot != null)
            animator = modelRoot.GetComponentInChildren<Animator>();

        // OnAnimatorIK só é chamado no GameObject do Animator: um relay repassa para cá
        if (animator != null && animator.gameObject != gameObject)
            animator.gameObject.AddComponent<AutoPlayAvatarIKRelay>().avatar = this;

        if (buildPlaceholder && modelRoot == null)
            BuildPlaceholder();
    }

    private Transform EnsureTarget(Transform t, string targetName)
    {
        if (t != null) return t;
        var go = new GameObject(targetName);
        go.transform.SetParent(transform, false);
        return go.transform;
    }

    private void BuildPlaceholder()
    {
        var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        material.color = bodyColor;
        if (material.HasProperty("_EmissionColor"))
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", bodyColor * 0.4f);
        }

        body = CreatePart(PrimitiveType.Capsule, "Placeholder Body", new Vector3(0.36f, 0.42f, 0.24f), material);
        placeholderHead = CreatePart(PrimitiveType.Sphere, "Placeholder Head", Vector3.one * 0.22f, material);
    }

    private Transform CreatePart(PrimitiveType type, string partName, Vector3 scale, Material material)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = partName;
        Destroy(go.GetComponent<Collider>()); // não pode bater nos cubos
        go.transform.SetParent(transform, false);
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().sharedMaterial = material;
        return go.transform;
    }

    private void LateUpdate()
    {
        if (head == null)
            return;

        Quaternion playerRotation = bot != null ? bot.PlayerRotation : Quaternion.LookRotation(Vector3.ProjectOnPlane(head.forward, Vector3.up));

        // Corpo gira devagar acompanhando a cabeça (não "trava" no olhar)
        float targetYaw = Quaternion.LookRotation(Vector3.ProjectOnPlane(head.forward, Vector3.up).sqrMagnitude > 1e-4f
            ? Vector3.ProjectOnPlane(head.forward, Vector3.up) : playerRotation * Vector3.forward).eulerAngles.y;
        bodyYaw = Mathf.LerpAngle(bodyYaw, targetYaw, 1f - Mathf.Exp(-3f * Time.deltaTime));
        Quaternion bodyRotation = Quaternion.Euler(0f, bodyYaw, 0f);

        headTarget.SetPositionAndRotation(head.position, head.rotation);
        if (leftHand != null) leftHandTarget.SetPositionAndRotation(leftHand.position, leftHand.rotation);
        if (rightHand != null) rightHandTarget.SetPositionAndRotation(rightHand.position, rightHand.rotation);

        if (modelRoot != null)
        {
            Vector3 feet = head.position - Vector3.up * eyeHeight - bodyRotation * Vector3.forward * 0.08f;
            modelRoot.SetPositionAndRotation(feet, bodyRotation);
        }

        if (body != null)
        {
            body.SetPositionAndRotation(head.position + Vector3.down * 0.5f - bodyRotation * Vector3.forward * 0.1f, bodyRotation);
            placeholderHead.SetPositionAndRotation(head.position - head.forward * 0.06f, head.rotation);
        }
    }

    // Usado quando o Animator tem "IK Pass" ligado (alternativa ao Animation Rigging)
    private void OnAnimatorIK(int layerIndex) => ApplyIK();

    public void ApplyIK()
    {
        if (animator == null)
            return;

        animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, handIKWeight);
        animator.SetIKRotationWeight(AvatarIKGoal.LeftHand, handIKWeight);
        animator.SetIKPosition(AvatarIKGoal.LeftHand, leftHandTarget.position);
        animator.SetIKRotation(AvatarIKGoal.LeftHand, leftHandTarget.rotation);

        animator.SetIKPositionWeight(AvatarIKGoal.RightHand, handIKWeight);
        animator.SetIKRotationWeight(AvatarIKGoal.RightHand, handIKWeight);
        animator.SetIKPosition(AvatarIKGoal.RightHand, rightHandTarget.position);
        animator.SetIKRotation(AvatarIKGoal.RightHand, rightHandTarget.rotation);

        animator.SetLookAtWeight(lookWeight);
        animator.SetLookAtPosition(headTarget.position + headTarget.forward * 2f);
    }
}

/// <summary>Repassa o OnAnimatorIK do objeto do Animator para o AutoPlayAvatar (adicionado em runtime).</summary>
public class AutoPlayAvatarIKRelay : MonoBehaviour
{
    public AutoPlayAvatar avatar;
    private void OnAnimatorIK(int layerIndex)
    {
        if (avatar != null)
            avatar.ApplyIK();
    }
}

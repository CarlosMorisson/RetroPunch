using UnityEngine;

/// <summary>
/// Estilo compartilhado dos botões de poke do menu (MenuPokeFeedback).
/// Um asset define o "feel" de todos os botões: muda aqui e o menu inteiro acompanha.
/// Distâncias em metros (mundo) para o feedback ficar igual em canvases de escalas diferentes.
///
/// Estados (padrão de UX para VR/poke):
///  1. Aproximação: o botão "acorda" quando o dedo chega perto (cresce, sobe em direção ao dedo, acende),
///     com um tique sonoro e háptico — o jogador sabe qual botão vai apertar ANTES de tocar.
///  2. Pressão: afunda, achata (squash) e volta elástico, flash, onda (ripple) e faíscas no ponto do toque,
///     vibração forte — confirmação imediata.
///  3. Selecionado: contorno pulsando na cor de destaque — o estado atual sempre visível.
///  4. Entrada: botões aparecem em cascata quando a lista/painel abre.
/// </summary>
[CreateAssetMenu(menuName = "RetroBeachPunch/Menu Button Style", fileName = "Menu Button Style")]
public class MenuButtonStyle : ScriptableObject
{
    [Header("1. Aproximação do dedo")]
    [Tooltip("Distância (m) em que o botão começa a reagir ao dedo.")]
    public float hoverRange = 0.10f;
    [Tooltip("Distância (m) considerada encostando (reação máxima).")]
    public float contactDistance = 0.01f;
    [Tooltip("Quanto o botão cresce com o dedo perto (0.06 = 6%).")]
    public float hoverScale = 0.06f;
    [Tooltip("Quanto (m) o botão sobe em direção ao jogador com o dedo perto.")]
    public float hoverLift = 0.004f;
    [Tooltip("Velocidade da reação à aproximação.")]
    public float hoverSharpness = 18f;
    [Tooltip("Reação dos botões vizinhos (que não são o mais perto do dedo). 0 = só o alvo reage.")]
    [Range(0f, 1f)] public float neighborHover = 0.25f;
    [Tooltip("Proximidade (0-1) que dispara o tique de som/vibração.")]
    [Range(0.1f, 1f)] public float hoverEnterThreshold = 0.5f;
    [Tooltip("Clareada do botão com o dedo perto (alpha do brilho por cima).")]
    [Range(0f, 1f)] public float hoverTint = 0.14f;
    [Tooltip("Força do contorno de brilho com o dedo perto.")]
    [Range(0f, 1f)] public float hoverGlowAlpha = 0.7f;

    [Header("2. Pressão")]
    [Tooltip("Achatamento no toque (x = largura, y = altura).")]
    public Vector2 pressSquash = new Vector2(1.07f, 0.86f);
    public float pressInDuration = 0.06f;
    public float pressRecoverDuration = 0.5f;
    [Tooltip("Quanto (m) o botão afunda no toque.")]
    public float pressDepth = 0.008f;
    [Range(0f, 1f)] public float flashAlpha = 0.6f;
    public float flashDuration = 0.28f;
    [Tooltip("Ignora toques repetidos nesse intervalo (s) — tremor do dedo.")]
    public float pressCooldown = 0.2f;

    [Header("Ripple (onda)")]
    public bool ripple = true;
    [Tooltip("Tamanho final da onda em alturas do botão.")]
    public float rippleSize = 2.4f;
    public float rippleDuration = 0.45f;
    [Range(0f, 1f)] public float rippleAlpha = 0.75f;

    [Header("Faíscas")]
    [Range(0, 16)] public int sparkleCount = 8;
    [Tooltip("Distância percorrida em alturas do botão.")]
    public float sparkleDistance = 1.0f;
    [Tooltip("Tamanho em alturas do botão.")]
    public float sparkleSize = 0.16f;
    public float sparkleDuration = 0.45f;

    [Header("3. Selecionado")]
    [Tooltip("Espessura (m) do contorno de brilho.")]
    public float glowSize = 0.0035f;
    [Range(0f, 1f)] public float selectedGlowMin = 0.35f;
    [Range(0f, 1f)] public float selectedGlowMax = 0.95f;
    [Tooltip("Velocidade da pulsação (ciclos/s).")]
    public float breathSpeed = 1.1f;
    [Tooltip("Escala extra pulsando enquanto selecionado.")]
    public float selectedScale = 0.02f;
    [Tooltip("Pulo de escala ao ser selecionado.")]
    public float selectPop = 0.14f;

    [Header("4. Entrada em cascata")]
    public bool entranceOnEnable = true;
    public float entranceStagger = 0.045f;
    public float entranceDuration = 0.38f;

    [Header("Cores")]
    [Tooltip("Cor do brilho/faíscas quando o botão não define uma.")]
    public Color glowColor = new Color(0.35f, 0.95f, 1f, 1f);
    [Tooltip("Usa a cor do modo escolhido (MenuMainButton) como destaque.")]
    public bool useModeColor = true;
    public Color flashColor = Color.white;

    [Header("Háptico")]
    [Range(0f, 1f)] public float hoverHapticAmplitude = 0.12f;
    public float hoverHapticDuration = 0.015f;
    [Range(0f, 1f)] public float pressHapticAmplitude = 0.6f;
    public float pressHapticDuration = 0.05f;

    [Header("Som")]
    [Tooltip("Tique ao aproximar o dedo (o som de clique continua no EventTrigger de cada botão).")]
    public AudioClip hoverClip;
    [Range(0f, 1f)] public float hoverVolume = 0.25f;
    public Vector2 hoverPitch = new Vector2(1.05f, 1.2f);

    [Header("Sprites")]
    [Tooltip("Sprite redondo da onda e das faíscas.")]
    public Sprite circleSprite;

    private static MenuButtonStyle fallback;

    /// <summary>Estilo padrão quando o botão não tem um asset.</summary>
    public static MenuButtonStyle Fallback
    {
        get
        {
            if (fallback == null)
            {
                fallback = CreateInstance<MenuButtonStyle>();
                fallback.hideFlags = HideFlags.DontSave;
            }
            return fallback;
        }
    }
}

using UnityEngine;

/// <summary>
/// "Energia" momentânea na música quando o jogador acerta: a música fica mais alta, com mais grave (peso)
/// e mais presença (brilho), SEM mexer no pitch — então ela não fica "fina" nem acelera.
///
/// Fica no mesmo GameObject do AudioSource da música (o SongController adiciona sozinho em runtime).
/// O processamento roda na thread de áudio (OnAudioFilterRead):
///   saída = entrada * ganho + grave * reforçoGrave + agudo * reforçoPresença
/// e passa por um limitador suave para o boost nunca clipar.
///
/// HEADROOM: as músicas tocam com volume 1 (já no máximo), então sem folga o limitador "comia" o boost
/// inteiro e ninguém percebia. Em repouso a música fica headroomDb mais baixa; no acerto ela sobe
/// (volume + grave) usando essa folga, sem distorcer.
/// O envelope (ataque rápido, segura, solta devagar) é suavizado por amostra, sem "estalos".
/// </summary>
[DisallowMultipleComponent]
public class MusicEnergyBoost : MonoBehaviour
{
    [Header("Folga")]
    [Tooltip("Quanto (dB) a música fica mais baixa em repouso para o boost ter espaço sem clipar. 0 = sem folga (o boost quase não aparece).")]
    [Range(0f, 9f)] public float headroomDb = 4f;

    [Header("Quanto sobe no acerto (intensidade 1)")]
    [Tooltip("Ganho geral (dB) no pico do acerto, em relação ao repouso.")]
    [Range(0f, 9f)] public float loudnessBoostDb = 4f;
    [Tooltip("Reforço de grave (dB) no pico do acerto — dá o \"peso\".")]
    [Range(0f, 15f)] public float bassBoostDb = 9f;
    [Tooltip("Reforço de agudo/presença (dB) no pico do acerto — dá o \"brilho\".")]
    [Range(0f, 9f)] public float presenceBoostDb = 3f;

    [Header("Filtros")]
    [Tooltip("Frequência (Hz) abaixo da qual o som conta como grave.")]
    [Range(60f, 300f)] public float bassCutoffHz = 160f;
    [Tooltip("Frequência (Hz) acima da qual o som conta como presença/brilho.")]
    [Range(1500f, 8000f)] public float presenceCutoffHz = 3500f;

    [Header("Envelope")]
    [Tooltip("Tempo (s) para chegar ao pico. Curto = soco.")]
    [Range(0.002f, 0.1f)] public float attackTime = 0.01f;
    [Tooltip("Tempo (s) para voltar ao normal depois do hold.")]
    [Range(0.05f, 1.5f)] public float releaseTime = 0.45f;
    [Tooltip("Tempo mínimo/máximo (s) que o pico fica segurado.")]
    public Vector2 holdRange = new Vector2(0.12f, 0.35f);

    [Header("Limitador")]
    [Tooltip("A partir desse nível o sinal é comprimido suavemente (evita clipar com o boost).")]
    [Range(0.5f, 0.99f)] public float limiterThreshold = 0.9f;

    // Alvo escrito na main thread e lido na thread de áudio
    private volatile float targetEnergy;
    private float holdUntil;

    // Estado da thread de áudio
    private float energy;
    private float[] bassState = new float[8];
    private float[] presenceLowState = new float[8];
    private int sampleRate;

    public bool IsBoosting => targetEnergy > 0f || energy > 0.001f;
    public float CurrentEnergy => energy;

    private void Awake()
    {
        sampleRate = AudioSettings.outputSampleRate;
    }

    private void OnEnable()
    {
        AudioSettings.OnAudioConfigurationChanged += HandleAudioConfigChanged;
    }

    private void OnDisable()
    {
        AudioSettings.OnAudioConfigurationChanged -= HandleAudioConfigChanged;
        targetEnergy = 0f;
    }

    private void HandleAudioConfigChanged(bool deviceWasChanged)
    {
        sampleRate = AudioSettings.outputSampleRate;
    }

    /// <summary>
    /// Dispara o boost. intensity 0..1 (escala tudo), duration = duração do acerto (define o hold).
    /// Acertos seguidos renovam o hold e mantêm o maior valor.
    /// </summary>
    public void Trigger(float intensity, float duration)
    {
        intensity = Mathf.Clamp01(intensity);
        if (intensity <= 0f)
            return;

        // Mínimo de 60% para até o acerto mais fraco ser perceptível
        float level = Mathf.Lerp(0.6f, 1f, intensity);
        targetEnergy = Mathf.Max(targetEnergy, level);
        float hold = Mathf.Clamp(duration * 1.5f, holdRange.x, holdRange.y);
        holdUntil = Mathf.Max(holdUntil, Time.unscaledTime + hold);
    }

    /// <summary>Corta o boost na hora (ex.: música parando).</summary>
    public void ResetBoost()
    {
        targetEnergy = 0f;
        holdUntil = 0f;
    }

    private void Update()
    {
        // Depois do hold, o alvo volta a zero; a thread de áudio faz o release suave
        if (targetEnergy > 0f && Time.unscaledTime >= holdUntil)
            targetEnergy = 0f;
    }

    private void OnAudioFilterRead(float[] data, int channels) => Process(data, channels);

    /// <summary>Processa um bloco de áudio intercalado (público para poder testar fora da thread de áudio).</summary>
    public void Process(float[] data, int channels)
    {
        if (sampleRate <= 0 || channels <= 0)
            return;

        float rest = Mathf.Pow(10f, -headroomDb / 20f);
        float target = targetEnergy;
        // Sem boost e envelope em repouso: só aplica a folga
        if (target <= 0f && energy <= 0.0001f)
        {
            energy = 0f;
            if (rest < 0.9999f)
                for (int i = 0; i < data.Length; i++)
                    data[i] *= rest;
            return;
        }

        if (channels > bassState.Length)
        {
            bassState = new float[channels];
            presenceLowState = new float[channels];
        }

        float dt = 1f / sampleRate;
        float attackCoef = 1f - Mathf.Exp(-dt / Mathf.Max(0.001f, attackTime));
        float releaseCoef = 1f - Mathf.Exp(-dt / Mathf.Max(0.001f, releaseTime));

        // Filtros de um polo (baratos o suficiente para o Quest)
        float bassAlpha = 1f - Mathf.Exp(-2f * Mathf.PI * bassCutoffHz * dt);
        float presenceAlpha = 1f - Mathf.Exp(-2f * Mathf.PI * presenceCutoffHz * dt);

        // Ganhos no pico (lineares, só a parte extra)
        float loudPeak = Mathf.Pow(10f, loudnessBoostDb / 20f) - 1f;
        float bassPeak = Mathf.Pow(10f, bassBoostDb / 20f) - 1f;
        float presencePeak = Mathf.Pow(10f, presenceBoostDb / 20f) - 1f;

        float threshold = limiterThreshold;
        float knee = 1f - threshold;

        int frames = data.Length / channels;
        for (int f = 0; f < frames; f++)
        {
            energy += (target - energy) * (target > energy ? attackCoef : releaseCoef);

            // Curva suave: o começo do envelope já soa, o fim some sem degrau
            float e = energy * energy * (3f - 2f * energy);
            float gain = rest * (1f + loudPeak * e);
            float bassGain = rest * bassPeak * e;
            float presenceGain = rest * presencePeak * e;

            int baseIndex = f * channels;
            for (int c = 0; c < channels; c++)
            {
                float x = data[baseIndex + c];

                float bass = bassState[c] += (x - bassState[c]) * bassAlpha;
                float low = presenceLowState[c] += (x - presenceLowState[c]) * presenceAlpha;
                float presence = x - low;

                float y = x * gain + bass * bassGain + presence * presenceGain;

                // Limitador suave acima do threshold
                float ay = Mathf.Abs(y);
                if (ay > threshold)
                {
                    float over = (ay - threshold) / knee;
                    ay = threshold + knee * (over / (1f + over));
                    y = y < 0f ? -ay : ay;
                }

                data[baseIndex + c] = y;
            }
        }
    }
}

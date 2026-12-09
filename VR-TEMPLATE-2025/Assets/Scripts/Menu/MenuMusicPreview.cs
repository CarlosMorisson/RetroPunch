using UnityEngine;
using UnityEngine.Audio;

/// <summary>
/// Preview da música selecionada no menu: toca um trecho do MEIO da música, em loop, com fade.
/// - Trocar de música faz crossfade entre as duas (dois AudioSources).
/// - A música de fundo do menu abaixa enquanto o preview toca e volta quando ele para.
/// - Selecionar a mesma música de novo não reinicia o trecho.
/// Chamado pelo MenuSetMusic.SetMusic (vale para todas as músicas).
/// </summary>
public class MenuMusicPreview : MonoBehaviour
{
    public static MenuMusicPreview Instance { get; private set; }

    [Header("Trecho")]
    [Tooltip("Onde o trecho começa (0 = início, 0.5 = meio da música).")]
    [Range(0f, 0.95f)] [SerializeField] private float startPoint = 0.5f;
    [Tooltip("Duração (s) do trecho antes de repetir.")]
    [SerializeField] private float previewLength = 15f;
    [SerializeField] private bool loop = true;

    [Header("Volume")]
    [Range(0f, 1f)] [SerializeField] private float volume = 0.9f;
    [SerializeField] private float fadeIn = 0.6f;
    [SerializeField] private float fadeOut = 0.8f;

    [Header("Música de fundo do menu")]
    [Tooltip("Abaixa enquanto o preview toca. Vazio = procura o RandomAudioClip da cena.")]
    [SerializeField] private AudioSource backgroundMusic;
    [Range(0f, 1f)] [SerializeField] private float backgroundDuckedVolume = 0f;
    [SerializeField] private float backgroundFade = 0.6f;

    [Header("Saída")]
    [Tooltip("Grupo do mixer. Vazio = mesmo grupo da música de fundo (respeita o volume de Música).")]
    [SerializeField] private AudioMixerGroup outputGroup;

    private class Voice
    {
        public AudioSource source;
        public float target;
        public float fadeSpeed;
        public float segmentStart;
        public bool stopWhenSilent;
    }

    private Voice current;
    private Voice other;
    private float backgroundBaseVolume = 1f;
    private bool active;

    public AudioClip CurrentClip => active && current.source.clip != null ? current.source.clip : null;

    private void Awake()
    {
        Instance = this;

        if (backgroundMusic == null)
        {
            RandomAudioClip random = FindFirstObjectByType<RandomAudioClip>(FindObjectsInactive.Include);
            if (random != null)
                backgroundMusic = random.GetComponent<AudioSource>();
        }
        if (backgroundMusic != null)
        {
            backgroundBaseVolume = backgroundMusic.volume;
            if (outputGroup == null)
                outputGroup = backgroundMusic.outputAudioMixerGroup;
        }

        current = CreateVoice("Preview A");
        other = CreateVoice("Preview B");
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    private Voice CreateVoice(string voiceName)
    {
        var go = new GameObject(voiceName);
        go.transform.SetParent(transform, false);
        var source = go.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 0f;
        source.volume = 0f;
        source.outputAudioMixerGroup = outputGroup;
        return new Voice { source = source };
    }

    /// <summary>Toca o trecho do meio da música (crossfade se outra estiver tocando).</summary>
    public void Play(AudioClip clip)
    {
        if (clip == null)
            return;

        // Mesma música já tocando: mantém (não reinicia o trecho a cada toque)
        if (active && current.source.clip == clip && current.source.isPlaying && !current.stopWhenSilent)
            return;

        // A atual vira a que sai (fade out); a outra assume a nova música
        if (active)
            FadeTo(current, 0f, fadeOut, stopWhenSilent: true);

        Voice swap = current;
        current = other;
        other = swap;

        AudioSource source = current.source;
        source.Stop();
        source.clip = clip;
        source.volume = 0f;

        float length = clip.length;
        float segment = Mathf.Min(previewLength, length);
        current.segmentStart = Mathf.Clamp(length * startPoint, 0f, Mathf.Max(0f, length - segment - 0.05f));

        source.Play();
        source.time = current.segmentStart;
        FadeTo(current, volume, fadeIn, stopWhenSilent: false);

        active = true;
    }

    /// <summary>Para o preview com fade e devolve a música de fundo (ex.: ao iniciar a partida).</summary>
    public void Stop()
    {
        if (!active) return;
        active = false;
        FadeTo(current, 0f, fadeOut, stopWhenSilent: true);
        FadeTo(other, 0f, fadeOut, stopWhenSilent: true);
    }

    /// <summary>Para o preview e também abaixa a música de fundo (ex.: botão Start, a cena vai trocar).</summary>
    public void StopAll()
    {
        Stop();
        if (backgroundMusic != null)
            backgroundBaseVolume = 0f;
    }

    private static void FadeTo(Voice voice, float target, float duration, bool stopWhenSilent)
    {
        voice.target = target;
        // Velocidade em "volume cheio por segundo": o fade leva 'duration' para ir de 0 a 1
        voice.fadeSpeed = duration > 0.001f ? 1f / duration : 1000f;
        voice.stopWhenSilent = stopWhenSilent;
    }

    private void Update()
    {
        float dt = Time.unscaledDeltaTime;

        UpdateVoice(current, dt);
        UpdateVoice(other, dt);

        // Loop do trecho: perto do fim faz fade out e recomeça do mesmo ponto
        if (active && current.source.isPlaying && !current.stopWhenSilent)
        {
            AudioSource s = current.source;
            float segment = Mathf.Min(previewLength, s.clip.length);
            float elapsed = s.time - current.segmentStart;

            if (elapsed >= segment - fadeOut && current.target > 0f)
            {
                FadeTo(current, 0f, fadeOut, stopWhenSilent: false);
            }
            if ((elapsed >= segment || s.time >= s.clip.length - 0.05f) && loop)
            {
                s.time = current.segmentStart;
                FadeTo(current, volume, fadeIn, stopWhenSilent: false);
            }
        }
        else if (active && !current.source.isPlaying && !loop)
        {
            active = false;
        }

        // Música de fundo: abaixa com o preview, volta sem ele
        if (backgroundMusic != null)
        {
            float bgTarget = active ? backgroundDuckedVolume * backgroundBaseVolume : backgroundBaseVolume;
            float speed = Mathf.Max(0.01f, backgroundBaseVolume) / Mathf.Max(0.01f, backgroundFade);
            backgroundMusic.volume = Mathf.MoveTowards(backgroundMusic.volume, bgTarget, speed * dt);
        }
    }

    private static void UpdateVoice(Voice voice, float dt)
    {
        AudioSource s = voice.source;
        if (!s.isPlaying)
            return;

        s.volume = Mathf.MoveTowards(s.volume, voice.target, voice.fadeSpeed * dt);
        if (voice.stopWhenSilent && s.volume <= 0.0001f)
        {
            s.Stop();
            voice.stopWhenSilent = false;
        }
    }
}

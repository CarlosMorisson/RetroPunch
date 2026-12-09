using UnityEngine;
using System.Collections;
using System;
using System.Collections.Generic;

public class SongController : MonoBehaviour
{
    public static SongController Instance;

    [Header("Song Data (Auto)")]
    public string songName;
    public float songDuration;
    [Header("Config")]
    public AudioClip songClip;
    public int spectrumSize = 512;

    [Header("Impact FX")]
    [Tooltip("Boost de energia da música no acerto (mais alto, mais grave e brilho, sem mudar o pitch). " +
             "Se ficar vazio é criado no AudioSource da música com os valores padrão.")]
    public MusicEnergyBoost energyBoostSettings;

    [Space(15)]
    [Header("Touch Effect")]
    public List<AudioClip> touchAudio;
    public AudioSource TouchAudioSource;
    [Header("Fail Effect")]
    [Space(15)]
    public List<AudioClip> failAudio;
    public AudioSource FailAudioSource;
    [Header("Sequence Effect")]
    public List<AudioClip> sequenceAudio;
    public AudioSource SequenceAudioSource;
    [Range(1f, 3f)] public float maxSequencePitch = 2.0f; // Limite m�ximo do pitch
    [Range(0f, 0.5f)] public float pitchIncreaseStep = 0.05f;
    [Header("Pitch Down Stop")]
    [Tooltip("Tempo (em segundos) que o pitch leva pra descer até 0 antes da música parar.")]
    [Min(0f)] public float pitchDownDuration = 2f;
    [Header("Victory")]
    public List<AudioClip> VictoryAudio;

    private List<AudioClip> playedTouchAudios = new List<AudioClip>();
    private List<AudioClip> playedFailAudio = new List<AudioClip>();

    private List<AudioClip> shuffledSequence = new List<AudioClip>();
    private int currentSequenceIndex = 0;

    public AudioSource audioSource { get; set; }

    public bool LoadMusic=false;

    private float[] spectrumData;
    private Coroutine pitchDownRoutine;
    private bool isStopped = false;

    private float baseVolume;
    private float basePitch;
    private float initialSequencePitch;

    private void Awake()
    {
        Instance = this;
    }

    private void OnDestroy()
    {
        // O AudioSource da musica e compartilhado (AudioController nao e destruido): desliga o boost/folga
        // para o preview do menu tocar no volume normal.
        if (energyBoost != null)
        {
            energyBoost.ResetBoost();
            energyBoost.enabled = false;
        }
    }
    private bool isPaused = false;
    private void Update()
    {
        if (audioSource != null)
        {
            UIResult.Instance.UpdateSlider(audioSource.time);
            // Depois do StopSong o source fica parado com time 0, então não pode contar como fim da música
            if (!isStopped && !audioSource.isPlaying && audioSource.time == 0)
            {
                FinishSong();
            }
        }
    }

    /// <summary>
    /// Carrega o AudioClip, atualiza nome/dura��o e toca. Atua como o Start Game.
    /// </summary>
    public void LoadSong(AudioClip clip)
    {
        if (audioSource != null)
            return;
        spectrumData = new float[spectrumSize];

        songClip = clip;
        songName = clip.name;
        songDuration = clip.length;

        audioSource = AudioController.Instance.PlayMusic(songName);

        UIResult.Instance.UpdateMusicName(songName);
        UIResult.Instance.UpdateMusicLenght(songDuration);

        audioSource.clip = songClip;
        audioSource.Play();

        baseVolume = audioSource.volume;
        basePitch = audioSource.pitch;
        SetupEnergyBoost();

        if (SequenceAudioSource != null)
        {
            initialSequencePitch = SequenceAudioSource.pitch;
        }

        InitializeSequenceOrder();
        LoadMusic = true;
    }

    /// <summary>
    /// Clona a lista original de sequenceAudio e a embaralha aleatoriamente.
    /// </summary>
    private void InitializeSequenceOrder()
    {
        shuffledSequence.Clear();
        currentSequenceIndex = 0;

        if (sequenceAudio == null || sequenceAudio.Count == 0) return;

        shuffledSequence.AddRange(sequenceAudio);

        for (int i = shuffledSequence.Count - 1; i > 0; i--)
        {
            int randomIndex = UnityEngine.Random.Range(0, i + 1);
            AudioClip temp = shuffledSequence[i];
            shuffledSequence[i] = shuffledSequence[randomIndex];
            shuffledSequence[randomIndex] = temp;
        }
    }
    [ContextMenu("Pause")]
    public void PauseSong()
    {
        if (audioSource != null && audioSource.isPlaying)
        {
            audioSource.Pause();
            isPaused = true;
            Debug.Log("M�sica Pausada");
        }
    }
    [ContextMenu("Despause")]
    public void ResumeSong()
    {
        if (audioSource != null && isPaused)
        {
            audioSource.UnPause();
            isPaused = false;
            Debug.Log("M�sica Retomada");
        }
    }

    private void FinishSong()
    {
        isPaused = true;
        GameState.Instance.GameStateEnd();
    }

    /// <summary>
    /// Diminui o pitch da música gradativamente até 0 durante pitchDownDuration e depois chama StopSong.
    /// </summary>
    [ContextMenu("Pitch Down e Stop")]
    public void PitchDownAndStop()
    {
        if (audioSource == null || isStopped)
            return;

        if (energyBoost != null) energyBoost.ResetBoost();

        if (pitchDownRoutine != null)
            StopCoroutine(pitchDownRoutine);

        pitchDownRoutine = StartCoroutine(PitchDownRoutine());
    }

    private IEnumerator PitchDownRoutine()
    {
        float startPitch = audioSource.pitch;
        float t = 0f;

        // Tempo sem escala pra não ser afetado pelo slow motion do FreezeEffect
        while (t < pitchDownDuration)
        {
            t += Time.unscaledDeltaTime;
            audioSource.pitch = Mathf.Lerp(startPitch, 0f, t / pitchDownDuration);
            yield return null;
        }

        audioSource.pitch = 0f;
        pitchDownRoutine = null;
        StopSong();
    }

    [ContextMenu("Stop Song")]
    public void StopSong()
    {
        if (audioSource == null)
            return;

        if (pitchDownRoutine != null)
        {
            StopCoroutine(pitchDownRoutine);
            pitchDownRoutine = null;
        }

        isStopped = true;
        audioSource.Stop();

        // O AudioSource é reaproveitado pelo AudioController, então devolve o pitch original
        audioSource.pitch = basePitch;
    }

    /// <summary>
    /// Troca o clip do audioSource por um aleatório da lista VictoryAudio e dá play.
    /// </summary>
    [ContextMenu("Play Victory")]
    public void PlayVictory()
    {
        PauseSong();
        if (audioSource == null || VictoryAudio == null || VictoryAudio.Count == 0)
            return;

        if (pitchDownRoutine != null)
        {
            StopCoroutine(pitchDownRoutine);
            pitchDownRoutine = null;
        }

        if (energyBoost != null) energyBoost.ResetBoost();

        // Marca como parada pra quando o clip de vitória acabar o Update não chamar o FinishSong de novo
        isStopped = true;

        audioSource.Stop();
        audioSource.pitch = basePitch;
        audioSource.volume = baseVolume;
        audioSource.clip = VictoryAudio[UnityEngine.Random.Range(0, VictoryAudio.Count)];
        audioSource.Play();
    }

    public void ImpactBoost(float intensity, float duration)
    {
        if (audioSource == null || !audioSource.isPlaying || pitchDownRoutine != null)
            return;

        intensity = Mathf.Clamp01(intensity);

        PlayTouchEffect();
        PlaySequenceSuccessEffect();

        // Acerto = a musica ganha energia (mais alta, grave e brilho) por um instante.
        // O pitch NAO muda: antes a musica afinava/abaixava e ficava "fina".
        if (energyBoost != null)
            energyBoost.Trigger(intensity, duration);
    }

    private MusicEnergyBoost energyBoost;

    /// <summary>
    /// Garante o MusicEnergyBoost no AudioSource da musica (o filtro de audio precisa estar no mesmo GameObject).
    /// Se energyBoostSettings estiver preenchido no inspector, copia os valores dele.
    /// </summary>
    private void SetupEnergyBoost()
    {
        if (audioSource == null)
            return;

        if (!audioSource.TryGetComponent(out energyBoost))
        {
            energyBoost = audioSource.gameObject.AddComponent<MusicEnergyBoost>();
            if (energyBoostSettings != null)
                JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(energyBoostSettings), energyBoost);
        }

        energyBoost.enabled = true;
        energyBoost.ResetBoost();
        // Garante que o volume/pitch nao ficaram alterados por uma versao antiga do efeito
        audioSource.volume = baseVolume;
        audioSource.pitch = basePitch;
    }

    private void PlayTouchEffect()
    {
        if (touchAudio == null || touchAudio.Count == 0 || TouchAudioSource == null) return;
        if (playedTouchAudios.Count >= touchAudio.Count)
        {
            playedTouchAudios.Clear();
        }

        List<AudioClip> availableAudios = new List<AudioClip>();
        foreach (var clip in touchAudio)
        {
            if (!playedTouchAudios.Contains(clip))
            {
                availableAudios.Add(clip);
            }
        }
        if (availableAudios.Count > 0)
        {
            int randomIndex = UnityEngine.Random.Range(0, availableAudios.Count);
            AudioClip selectedClip = availableAudios[randomIndex];

            playedTouchAudios.Add(selectedClip);
            TouchAudioSource.PlayOneShot(selectedClip);
        }
    }

    /// <summary>
    /// Toca a pr�xima nota na sequ�ncia sorteada aumentando o Pitch de forma linear at� o limite.
    /// </summary>
    private void PlaySequenceSuccessEffect()
    {
        if (shuffledSequence == null || shuffledSequence.Count == 0 || SequenceAudioSource == null) return;

        AudioClip clipToPlay = shuffledSequence[currentSequenceIndex];
        SequenceAudioSource.PlayOneShot(clipToPlay);

        currentSequenceIndex++;
        SequenceAudioSource.pitch = Mathf.Min(SequenceAudioSource.pitch + pitchIncreaseStep, maxSequencePitch);

        if (currentSequenceIndex >= shuffledSequence.Count)
        {
            currentSequenceIndex = 0;
        }
    }

    public void PlayFailEffect()
    {
        currentSequenceIndex = 0;

        if (SequenceAudioSource != null)
        {
            SequenceAudioSource.pitch = initialSequencePitch;
        }

        if (failAudio == null || failAudio.Count == 0 || FailAudioSource == null) return;

        if (playedFailAudio.Count >= failAudio.Count)
        {
            playedFailAudio.Clear();
        }

        List<AudioClip> availableAudios = new List<AudioClip>();
        foreach (var clip in failAudio)
        {
            if (!playedFailAudio.Contains(clip))
            {
                availableAudios.Add(clip);
            }
        }
        if (availableAudios.Count > 0)
        {
            int randomIndex = UnityEngine.Random.Range(0, availableAudios.Count);
            AudioClip selectedClip = availableAudios[randomIndex];

            playedFailAudio.Add(selectedClip);
            FailAudioSource.PlayOneShot(selectedClip);
        }
    }
   

    // ---------------------------------------------------------------------------------
    // Análise de espectro: calculada no máximo UMA vez por frame e reaproveitada por todos
    // os visuais (antes eram ~20 FFTs de 512 bins por frame + várias alocações por chamada).
    // ---------------------------------------------------------------------------------
    private readonly List<AudioSource> playingSources = new List<AudioSource>(8);
    private readonly List<float[]> sourceSpectra = new List<float[]>(8);
    private float[] globalSpectrum;
    private float[] songSpectrum;

    private int globalFrame = -1;
    private int songFrame = -1;
    private bool hasGlobal;
    private bool hasSong;
    private float cachedGlobalFrequency;
    private float cachedGlobalMultiplicative;
    private readonly MusicAnalysis cachedGlobalAnalysis = new MusicAnalysis();
    private readonly MusicAnalysis cachedSongAnalysis = new MusicAnalysis();

    private void EnsureGlobalAnalysis()
    {
        if (globalFrame == Time.frameCount) return;
        globalFrame = Time.frameCount;

        AudioController.Instance.GetPlayingSources(playingSources);
        hasGlobal = playingSources.Count > 0;
        if (!hasGlobal) return;

        if (globalSpectrum == null || globalSpectrum.Length != spectrumSize)
            globalSpectrum = new float[spectrumSize];
        System.Array.Clear(globalSpectrum, 0, globalSpectrum.Length);

        float totalEnergy = 0f;
        float multiplicative = 1f;

        for (int s = 0; s < playingSources.Count; s++)
        {
            if (sourceSpectra.Count <= s) sourceSpectra.Add(null);
            float[] raw = sourceSpectra[s];
            if (raw == null || raw.Length != spectrumSize)
                sourceSpectra[s] = raw = new float[spectrumSize];

            AudioSource source = playingSources[s];
            source.GetSpectrumData(raw, 0, FFTWindow.BlackmanHarris);

            float volume = source.volume;
            float sum = 0f, peak = 0f;
            for (int i = 0; i < raw.Length; i++)
            {
                float v = raw[i];
                sum += v;
                if (v > peak) peak = v;
                globalSpectrum[i] += v * volume;
            }

            totalEnergy += sum * volume;
            multiplicative *= Mathf.Clamp(peak * 10f, 0.8f, 1.5f);
        }

        cachedGlobalFrequency = totalEnergy;
        cachedGlobalMultiplicative = multiplicative;
        FillBands(globalSpectrum, cachedGlobalAnalysis, false);
    }

    private void EnsureSongSpectrum()
    {
        if (songFrame == Time.frameCount) return;
        songFrame = Time.frameCount;

        hasSong = audioSource != null && audioSource.isPlaying;
        if (!hasSong) return;

        if (songSpectrum == null || songSpectrum.Length != spectrumSize)
            songSpectrum = new float[spectrumSize];

        audioSource.GetSpectrumData(songSpectrum, 0, FFTWindow.BlackmanHarris);
        FillBands(songSpectrum, cachedSongAnalysis, true);
    }

    private static void FillBands(float[] spectrum, MusicAnalysis target, bool normalize)
    {
        int bassEnd = spectrum.Length / 8;
        int midEnd = spectrum.Length / 2;
        float bass = 0f, mid = 0f, treble = 0f;

        for (int i = 0; i < bassEnd; i++) bass += spectrum[i];
        for (int i = bassEnd; i < midEnd; i++) mid += spectrum[i];
        for (int i = midEnd; i < spectrum.Length; i++) treble += spectrum[i];

        if (normalize)
        {
            bass /= bassEnd;
            mid /= (midEnd - bassEnd);
            treble /= (spectrum.Length - midEnd);
        }

        target.Bass = bass;
        target.Mid = mid;
        target.Treble = treble;
        target.Intensity = bass + mid + treble;
    }

    public float GetGlobalFrequency()
    {
        EnsureGlobalAnalysis();
        return hasGlobal ? cachedGlobalFrequency : 0f;
    }

    public float GetFrequency()
    {
        EnsureSongSpectrum();
        if (!hasSong) return 0f;

        float sum = 0f;
        for (int i = 0; i < songSpectrum.Length; i++)
            sum += songSpectrum[i];

        return sum * 10f;
    }

    public float GetGlobalFrequencyMultiplicative()
    {
        EnsureGlobalAnalysis();
        return hasGlobal ? cachedGlobalMultiplicative : 0f;
    }

    /// <summary>
    /// Espectro somado (ponderado pelo volume) de todas as fontes tocando. O array é reaproveitado
    /// e válido até o próximo frame — não guarde a referência nem modifique o conteúdo.
    /// </summary>
    public float[] GetGlobalSpectrum()
    {
        EnsureGlobalAnalysis();
        return hasGlobal ? globalSpectrum : null;
    }

    /// <summary>Instância reaproveitada (cache por frame) — não modifique nem guarde entre frames.</summary>
    public MusicAnalysis GetAnalysis()
    {
        EnsureGlobalAnalysis();
        return hasGlobal ? cachedGlobalAnalysis : null;
    }

    public float GetPeakFrequency()
    {
        if (audioSource == null)
            return 0f;

        EnsureSongSpectrum();
        if (!hasSong) return 0f;

        float maxValue = 0f;
        for (int i = 0; i < songSpectrum.Length; i++)
            if (songSpectrum[i] > maxValue) maxValue = songSpectrum[i];

        return maxValue;
    }

    /// <summary>
    /// Analisa apenas a música principal (audioSource) em bandas de grave/médio/agudo,
    /// normalizadas pela quantidade de bins de cada banda para terem escalas comparáveis.
    /// Instância reaproveitada (cache por frame) — não modifique nem guarde entre frames.
    /// </summary>
    public MusicAnalysis GetSongAnalysis()
    {
        EnsureSongSpectrum();
        return hasSong ? cachedSongAnalysis : null;
    }
}

public class MusicAnalysis
{
    public float Bass;
    public float Mid;
    public float Treble;
    public float Intensity;
}
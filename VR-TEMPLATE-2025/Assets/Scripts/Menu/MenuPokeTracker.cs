using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Haptics;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Pontas de dedo/controle que fazem poke (XRPokeInteractor ativos), atualizadas uma vez por frame
/// e compartilhadas por todos os botões. Também centraliza o tique de som e o háptico de aproximação.
/// </summary>
public static class MenuPokeTracker
{
    public struct Tip
    {
        public Vector3 position;
        public XRPokeInteractor interactor;
    }

    private static readonly List<XRPokeInteractor> interactors = new List<XRPokeInteractor>();
    private static readonly List<Tip> tips = new List<Tip>();
    private static readonly Dictionary<XRPokeInteractor, HapticImpulsePlayer> haptics = new Dictionary<XRPokeInteractor, HapticImpulsePlayer>();
    private static int lastFrame = -1;
    private static float nextRefresh;
    private static AudioSource audioSource;
    private static float lastHoverSound;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        interactors.Clear();
        tips.Clear();
        haptics.Clear();
        lastFrame = -1;
        nextRefresh = 0f;
        audioSource = null;
        lastHoverSound = 0f;
    }

    public static List<Tip> Tips
    {
        get
        {
            Refresh();
            return tips;
        }
    }

    private static void Refresh()
    {
        if (lastFrame == Time.frameCount)
            return;
        lastFrame = Time.frameCount;

        if (Time.unscaledTime >= nextRefresh)
        {
            nextRefresh = Time.unscaledTime + 1f;
            interactors.Clear();
            interactors.AddRange(Object.FindObjectsByType<XRPokeInteractor>(FindObjectsInactive.Exclude, FindObjectsSortMode.None));
        }

        tips.Clear();
        foreach (XRPokeInteractor interactor in interactors)
        {
            if (interactor == null || !interactor.isActiveAndEnabled)
                continue;
            Transform attach = interactor.GetAttachTransform(null);
            tips.Add(new Tip { position = attach != null ? attach.position : interactor.transform.position, interactor = interactor });
        }
    }

    public static void Haptic(XRPokeInteractor interactor, float amplitude, float duration)
    {
        if (interactor == null || amplitude <= 0f)
            return;
        if (!haptics.TryGetValue(interactor, out HapticImpulsePlayer player))
        {
            player = interactor.GetComponentInParent<HapticImpulsePlayer>();
            haptics[interactor] = player;
        }
        if (player != null)
            player.SendHapticImpulse(amplitude, duration);
    }

    /// <summary>Tique de aproximação (um por vez, para vários botões não metralharem som).</summary>
    public static void PlayHover(AudioClip clip, Vector3 position, float volume, Vector2 pitch)
    {
        if (clip == null || volume <= 0f || Time.unscaledTime - lastHoverSound < 0.06f)
            return;
        lastHoverSound = Time.unscaledTime;

        if (audioSource == null)
        {
            var go = new GameObject("Menu Feedback Audio");
            audioSource = go.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0.8f;
            audioSource.minDistance = 0.5f;
        }

        audioSource.transform.position = position;
        audioSource.pitch = Random.Range(pitch.x, pitch.y);
        audioSource.PlayOneShot(clip, volume);
    }
}

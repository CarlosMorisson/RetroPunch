using System.Collections;
using UnityEngine;

/// <summary>
/// Applies Meta Quest runtime performance settings once the XR session is up.
/// Self-installing: no need to place it in a scene.
///
/// - Fixed foveated rendering (FFR) via the Meta XR Foveation OpenXR feature.
///   The feature is enabled in OpenXR settings, but its level defaults to Off
///   until something sets it.
/// - CPU/GPU performance level hints (requires the "XR Performance Settings"
///   OpenXR feature on Android).
/// - Locks the display refresh rate to 72 Hz so the frame budget is stable.
/// </summary>
public class QuestPerformanceBootstrap : MonoBehaviour
{
    const float TargetRefreshRate = 72f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Install()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        // Debug.Log on Android writes to logcat synchronously; several scripts log on every
        // spawn/hit. Keep logs in Development builds only (warnings/errors still go through).
        if (!Debug.isDebugBuild)
            Debug.unityLogger.filterLogType = LogType.Warning;

        var go = new GameObject(nameof(QuestPerformanceBootstrap));
        DontDestroyOnLoad(go);
        go.AddComponent<QuestPerformanceBootstrap>();
#endif
    }

    IEnumerator Start()
    {
        // Give the OpenXR session time to be created before calling into it.
        for (int i = 0; i < 10; i++)
            yield return null;

        Apply();
    }

    void OnApplicationFocus(bool hasFocus)
    {
        // The runtime can reset hints after the app is backgrounded (e.g. system menu).
        if (hasFocus && Time.frameCount > 10)
            Apply();
    }

    static void Apply()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            Meta.XR.MetaXRFoveationFeature.foveatedRenderingLevel = OVRManager.FoveatedRenderingLevel.High;
            Meta.XR.MetaXRFoveationFeature.useDynamicFoveatedRendering = true;
        }
        catch (System.Exception e) { Debug.LogWarning($"[QuestPerf] Foveation: {e.Message}"); }

        try
        {
            OVRPlugin.suggestedCpuPerfLevel = OVRPlugin.ProcessorPerformanceLevel.SustainedHigh;
            OVRPlugin.suggestedGpuPerfLevel = OVRPlugin.ProcessorPerformanceLevel.SustainedHigh;
        }
        catch (System.Exception e) { Debug.LogWarning($"[QuestPerf] Perf levels: {e.Message}"); }

        try
        {
            if (OVRPlugin.systemDisplayFrequency != TargetRefreshRate)
                OVRPlugin.systemDisplayFrequency = TargetRefreshRate;
        }
        catch (System.Exception e) { Debug.LogWarning($"[QuestPerf] Refresh rate: {e.Message}"); }
#endif
    }
}

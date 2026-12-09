using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.XR;

/// <summary>
/// FERRAMENTA DE DIAGNOSTICO TEMPORARIA (so roda em build, nunca no Editor).
///
/// Na GameScene, desliga um recurso de cada vez por alguns segundos e escreve no logcat qual
/// configuracao esta ativa ("[GPUPROBE] ..."). Cruzando com as linhas do VrApi (App=xx ms = tempo
/// de GPU) da para medir o custo real de GPU de cada recurso no Quest.
///
/// Deixe <see cref="Enabled"/> = false (ou apague o arquivo) depois do teste.
/// </summary>
public class GpuCostProbe : MonoBehaviour
{
    public static bool Enabled = false;

    private const string TargetScene = "GameScene";
    private const float StartDelay = 15f;
    private const float StepDuration = 8f;

    private struct Step
    {
        public string name;
        public Action apply;
        public Action revert;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Init()
    {
        if (!Enabled || Application.isEditor)
            return;
        SceneManager.sceneLoaded += (s, m) => TryStart(s);
        TryStart(SceneManager.GetActiveScene());
    }

    private static void TryStart(Scene scene)
    {
        if (scene.name != TargetScene)
            return;
        new GameObject(nameof(GpuCostProbe)).AddComponent<GpuCostProbe>();
    }

    private IEnumerator Start()
    {
        yield return new WaitForSecondsRealtime(StartDelay);

        List<Step> steps = BuildSteps();
        while (true)
        {
            foreach (Step step in steps)
            {
                step.apply?.Invoke();
                Debug.LogWarning($"[GPUPROBE] {step.name}");
                yield return new WaitForSecondsRealtime(StepDuration);
                step.revert?.Invoke();
            }
        }
    }

    private List<Step> BuildSteps()
    {
        var steps = new List<Step>();
        steps.Add(new Step { name = "BASELINE" });

        // Pos-processamento inteiro (camera)
        Camera cam = Camera.main;
        var camData = cam != null ? cam.GetUniversalAdditionalCameraData() : null;
        if (camData != null)
        {
            bool original = camData.renderPostProcessing;
            steps.Add(new Step
            {
                name = "NO_POSTPROCESS",
                apply = () => camData.renderPostProcessing = false,
                revert = () => camData.renderPostProcessing = original
            });
        }

        // So o Bloom
        foreach (Volume v in FindObjectsByType<Volume>(FindObjectsSortMode.None))
        {
            if (v.profile != null && v.profile.TryGet(out Bloom bloom) && bloom.active)
            {
                steps.Add(new Step
                {
                    name = "NO_BLOOM",
                    apply = () => bloom.active = false,
                    revert = () => bloom.active = true
                });
                break;
            }
        }

        // MSAA
        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (urp != null && urp.msaaSampleCount > 1)
        {
            int msaa = urp.msaaSampleCount;
            steps.Add(new Step
            {
                name = "MSAA_2X",
                apply = () => urp.msaaSampleCount = 2,
                revert = () => urp.msaaSampleCount = msaa
            });
            steps.Add(new Step
            {
                name = "MSAA_OFF",
                apply = () => urp.msaaSampleCount = 1,
                revert = () => urp.msaaSampleCount = msaa
            });
        }

        // Resolucao
        float scale = XRSettings.eyeTextureResolutionScale;
        steps.Add(new Step
        {
            name = "RENDERSCALE_0.8",
            apply = () => XRSettings.eyeTextureResolutionScale = 0.8f,
            revert = () => XRSettings.eyeTextureResolutionScale = scale
        });

        // Sombras da luz principal
        foreach (Light l in FindObjectsByType<Light>(FindObjectsSortMode.None))
        {
            if (l.type == LightType.Directional && l.shadows != LightShadows.None)
            {
                LightShadows s = l.shadows;
                steps.Add(new Step { name = "NO_SHADOWS", apply = () => l.shadows = LightShadows.None, revert = () => l.shadows = s });
                break;
            }
        }

        // Skybox
        Material sky = RenderSettings.skybox;
        if (sky != null && cam != null)
        {
            CameraClearFlags flags = cam.clearFlags;
            steps.Add(new Step
            {
                name = "NO_SKYBOX",
                apply = () => { cam.clearFlags = CameraClearFlags.SolidColor; RenderSettings.skybox = null; },
                revert = () => { cam.clearFlags = flags; RenderSettings.skybox = sky; }
            });
        }

        // Grupos de renderers
        AddRendererStep(steps, "HIDE_BUILDINGS", r => PathContains(r.transform, "SideRows"));
        AddRendererStep(steps, "HIDE_PLATAFORM_ROWS", r => PathContains(r.transform, "Plataform"));
        AddRendererStep(steps, "HIDE_TRANSPARENT_MESHES", r => r is MeshRenderer && IsTransparent(r));
        AddRendererStep(steps, "HIDE_PORTAL", r => ShaderIs(r, "FX/Procedural Portal Effect"));
        AddRendererStep(steps, "HIDE_FLOOR_GRID", r => ShaderIs(r, "Shader Graphs/Grid Lite"));
        AddRendererStep(steps, "HIDE_PARTICLES", r => r is ParticleSystemRenderer);
        AddRendererStep(steps, "HIDE_LINES_TRAILS", r => r is LineRenderer || r is TrailRenderer);
        AddRendererStep(steps, "HIDE_UI_CANVAS_WORLD", r => PathContains(r.transform, "--UI-WORLD"));

        steps.Add(new Step { name = "BASELINE_END" });
        return steps;
    }

    private static void AddRendererStep(List<Step> steps, string name, Func<Renderer, bool> filter)
    {
        var hidden = new List<Renderer>();
        steps.Add(new Step
        {
            name = name,
            apply = () =>
            {
                hidden.Clear();
                foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                {
                    if (r.enabled && filter(r))
                    {
                        r.enabled = false;
                        hidden.Add(r);
                    }
                }
                Debug.LogWarning($"[GPUPROBE] {name} hid {hidden.Count} renderers");
            },
            revert = () =>
            {
                foreach (Renderer r in hidden)
                    if (r != null) r.enabled = true;
                hidden.Clear();
            }
        });
    }

    private static bool PathContains(Transform t, string token)
    {
        for (; t != null; t = t.parent)
            if (t.name.Contains(token)) return true;
        return false;
    }

    private static bool IsTransparent(Renderer r)
    {
        Material m = r.sharedMaterial;
        return m != null && m.renderQueue >= 3000;
    }

    private static bool ShaderIs(Renderer r, string shaderName)
    {
        Material m = r.sharedMaterial;
        return m != null && m.shader != null && m.shader.name == shaderName;
    }
}

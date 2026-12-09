using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Gera as versões transparentes dos materiais dos cubos usadas pelo CubeProximityFader e liga tudo
/// no fader da cena aberta. Precisa ser asset (não material criado em runtime) para a variante
/// transparente do shader entrar no build do Quest.
/// Rode de novo sempre que um cubo ganhar um material novo.
/// </summary>
public static class CubeFadeMaterialBuilder
{
    private const string Folder = "Assets/Materials/ProximityFade";

    [MenuItem("Tools/RetroBeach/Build Cube Fade Materials")]
    public static void Build()
    {
        CubeProximityFader fader = Object.FindFirstObjectByType<CubeProximityFader>(FindObjectsInactive.Include);
        if (fader == null)
        {
            Debug.LogWarning("[CubeFadeMaterialBuilder] Nenhum CubeProximityFader na cena aberta (coloque na Main Camera).");
            return;
        }

        if (!AssetDatabase.IsValidFolder("Assets/Materials"))
            AssetDatabase.CreateFolder("Assets", "Materials");
        if (!AssetDatabase.IsValidFolder(Folder))
            AssetDatabase.CreateFolder("Assets/Materials", "ProximityFade");

        var sources = new HashSet<Material>();
        foreach (CubeCollider cube in Object.FindObjectsByType<CubeCollider>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            foreach (MeshRenderer r in cube.GetComponentsInChildren<MeshRenderer>(true))
                if (r.GetComponentInParent<BreakCube>(true) == null)
                    foreach (Material m in r.sharedMaterials)
                        if (m != null && AssetDatabase.Contains(m))
                            sources.Add(m);

        var so = new SerializedObject(fader);
        SerializedProperty list = so.FindProperty("fadeMaterials");
        list.ClearArray();

        foreach (Material src in sources)
        {
            bool lit = src.shader.name == "Universal Render Pipeline/Lit";
            bool grid = src.HasProperty("_FadeAlpha"); // RetroWave Grid Procedural
            if (!lit && !grid)
                continue; // sem par: o fader usa o fallback Unlit com a cor do material

            string path = $"{Folder}/{src.name}_Fade.mat";
            Material fade = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (fade == null)
            {
                fade = new Material(src);
                AssetDatabase.CreateAsset(fade, path);
            }
            else
            {
                fade.CopyPropertiesFromMaterial(src);
            }

            if (grid)
                MakeGridTransparent(fade);
            else
                MakeTransparent(fade);
            EditorUtility.SetDirty(fade);

            int i = list.arraySize;
            list.InsertArrayElementAtIndex(i);
            SerializedProperty pair = list.GetArrayElementAtIndex(i);
            pair.FindPropertyRelative("source").objectReferenceValue = src;
            pair.FindPropertyRelative("fade").objectReferenceValue = fade;
        }

        string fallbackPath = $"{Folder}/CubeFadeFallback.mat";
        Material fallback = AssetDatabase.LoadAssetAtPath<Material>(fallbackPath);
        if (fallback == null)
        {
            fallback = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            AssetDatabase.CreateAsset(fallback, fallbackPath);
        }
        MakeTransparent(fallback);
        EditorUtility.SetDirty(fallback);
        so.FindProperty("fallbackFade").objectReferenceValue = fallback;

        so.ApplyModifiedProperties();
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(fader.gameObject.scene);
        Debug.Log($"[CubeFadeMaterialBuilder] {list.arraySize} materiais transparentes + fallback em {Folder}");
    }

    /// <summary>RetroWave Grid Procedural: blend alpha e sem ZWrite (o alpha vem do _FadeAlpha).</summary>
    public static void MakeGridTransparent(Material m)
    {
        m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_ZWrite", 0f);
        m.SetFloat("_FadeAlpha", 1f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.renderQueue = (int)RenderQueue.Transparent;
        m.enableInstancing = false; // com instancing o MaterialPropertyBlock (cor da paleta/alpha) seria ignorado
    }

    /// <summary>URP Lit/Unlit: Surface Transparent, blend alpha, sem ZWrite e sem sombra.</summary>
    public static void MakeTransparent(Material m)
    {
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 0f);
        m.SetFloat("_AlphaClip", 0f);
        m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
        m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_ZWrite", 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.DisableKeyword("_ALPHATEST_ON");
        m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        m.SetShaderPassEnabled("ShadowCaster", false);
        m.renderQueue = (int)RenderQueue.Transparent;
        m.enableInstancing = false; // com instancing o MaterialPropertyBlock (cor da paleta/alpha) seria ignorado
    }
}

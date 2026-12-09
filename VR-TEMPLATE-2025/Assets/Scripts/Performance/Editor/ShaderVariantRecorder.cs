using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Grava as variantes de shader usadas durante o Play Mode e as registra como Preloaded Shaders,
/// para o Quest compilar/carregar os shaders no carregamento e nao no primeiro uso em gameplay
/// (travadas na primeira vez que um efeito/cubo aparece).
///
/// Uso: Tools > Performance > Shader Variants > 1. Limpar gravacao  ->  dar Play e jogar uma musica
/// inteira (acertar, errar, freeze, power, vitoria...)  ->  2. Salvar e usar como Preloaded Shaders.
///
/// Equivale aos botoes "Clear" / "Save to asset..." de Project Settings > Graphics > Shader Loading.
/// Obs: no Vulkan o WarmUp de ShaderVariantCollection e parcial (carrega os shaders, mas o PSO final
/// ainda e criado no primeiro draw). Mesmo assim tira a maior parte do custo.
/// </summary>
public static class ShaderVariantRecorder
{
    public const string AssetPath = "Assets/Settings/GameplayShaderVariants.shadervariants";

    private const BindingFlags Flags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    [MenuItem("Tools/Performance/Shader Variants/1. Limpar gravacao")]
    public static void Clear()
    {
        typeof(ShaderUtil).GetMethod("ClearCurrentShaderVariantCollection", Flags)?.Invoke(null, null);
        Debug.Log("[ShaderVariantRecorder] Gravacao limpa. De Play e jogue uma musica inteira.");
    }

    [MenuItem("Tools/Performance/Shader Variants/2. Salvar e usar como Preloaded Shaders")]
    public static void SaveAndAssign()
    {
        int variants = GetVariantCount();
        typeof(ShaderUtil).GetMethod("SaveCurrentShaderVariantCollection", Flags)?.Invoke(null, new object[] { AssetPath });
        AssetDatabase.ImportAsset(AssetPath);

        var collection = AssetDatabase.LoadAssetAtPath<ShaderVariantCollection>(AssetPath);
        if (collection == null)
        {
            Debug.LogError("[ShaderVariantRecorder] Nao foi possivel salvar a colecao em " + AssetPath);
            return;
        }

        var graphicsSettings = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
        if (graphicsSettings == null || graphicsSettings.Length == 0)
            return;

        var so = new SerializedObject(graphicsSettings[0]);
        SerializedProperty preloaded = so.FindProperty("m_PreloadedShaders");
        bool present = false;
        for (int i = 0; i < preloaded.arraySize; i++)
            if (preloaded.GetArrayElementAtIndex(i).objectReferenceValue == collection)
                present = true;

        if (!present)
        {
            preloaded.InsertArrayElementAtIndex(preloaded.arraySize);
            preloaded.GetArrayElementAtIndex(preloaded.arraySize - 1).objectReferenceValue = collection;
            so.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }

        Debug.Log($"[ShaderVariantRecorder] {variants} variantes salvas em {AssetPath} (Preloaded Shaders).", collection);
    }

    public static int GetVariantCount()
    {
        object count = typeof(ShaderUtil).GetMethod("GetCurrentShaderVariantCollectionVariantCount", Flags)?.Invoke(null, null);
        return count is int c ? c : -1;
    }
}

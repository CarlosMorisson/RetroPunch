using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

/// <summary>
/// Replica o Canvas com EventTrigger do Clock modelo (Left Hand Model do Complete XR Origin)
/// para todos os Clocks, remove os Push Buttons antigos e copia o evento configurado na cena.
/// Menu: Tools/Clock/Replicar EventTrigger
/// </summary>
public static class ClockEventTriggerReplicator
{
    private const string PrefabPath = "Assets/Prefabs/VRBOdy/Complete XR Origin Set Up Hands Variant.prefab";
    private const string CanvasName = "Canvas";
    private const string PushButtonName = "Push Button";

    [MenuItem("Tools/Clock/Replicar EventTrigger (Prefab + Cenas abertas)")]
    private static void Run()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        ProcessPrefab();
        ProcessOpenScenes();
    }

    // ---------- Prefab ----------

    private static void ProcessPrefab()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            Transform templateCanvas = FindTemplateCanvas(root);
            if (templateCanvas == null)
            {
                Debug.LogError("[Clock] Clock modelo (com Canvas + EventTrigger) nao encontrado no prefab.");
                return;
            }

            int added = 0, removed = 0;
            foreach (Transform clock in FindClocks(root))
            {
                if (clock == templateCanvas.parent) continue;

                if (!HasTrigger(clock))
                {
                    CopyCanvas(templateCanvas, clock);
                    added++;
                }
                removed += RemovePushButtons(clock, inPrefabContents: true);
            }

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Debug.Log($"[Clock] Prefab: Canvas adicionado em {added} clock(s), {removed} Push Button(s) removido(s).");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // ---------- Cenas ----------

    private static void ProcessOpenScenes()
    {
        GameObject prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        Transform templateCanvas = prefabAsset != null ? FindTemplateCanvas(prefabAsset) : null;

        for (int s = 0; s < SceneManager.sceneCount; s++)
        {
            Scene scene = SceneManager.GetSceneAt(s);
            if (!scene.isLoaded) continue;

            List<Transform> clocks = scene.GetRootGameObjects()
                .SelectMany(r => FindClocks(r)).ToList();
            if (clocks.Count == 0) continue;

            int added = 0, removed = 0, wired = 0;

            // Clocks adicionados direto na cena (fora do prefab) tambem recebem o Canvas
            foreach (Transform clock in clocks)
            {
                if (!HasTrigger(clock) && templateCanvas != null)
                {
                    CopyCanvas(templateCanvas, clock);
                    added++;
                }
                removed += RemovePushButtons(clock, inPrefabContents: false);
            }

            // Evento ja configurado na cena (ex: GameState.GameStatePause) -> copia para todos
            List<EventTrigger> triggers = clocks
                .SelectMany(c => c.GetComponentsInChildren<EventTrigger>(true)).Distinct().ToList();
            EventTrigger source = triggers.FirstOrDefault(HasConfiguredCall);

            if (source != null)
            {
                var srcSO = new SerializedObject(source);
                SerializedProperty srcDelegates = srcSO.FindProperty("m_Delegates");

                foreach (EventTrigger t in triggers)
                {
                    if (t == source || HasConfiguredCall(t)) continue;

                    var so = new SerializedObject(t);
                    so.CopyFromSerializedProperty(srcDelegates);
                    so.ApplyModifiedProperties();
                    PrefabUtility.RecordPrefabInstancePropertyModifications(t);
                    wired++;
                }
            }
            else
            {
                Debug.LogWarning($"[Clock] {scene.name}: nenhum EventTrigger de Clock com evento configurado para copiar.");
            }

            if (added + removed + wired > 0)
                EditorSceneManager.MarkSceneDirty(scene);

            Debug.Log($"[Clock] {scene.name}: {clocks.Count} clock(s) | Canvas adicionado: {added} | Push Button removido: {removed} | evento copiado: {wired}. Salve a cena.");
        }
    }

    // ---------- Helpers ----------

    private static bool IsClock(Transform t) =>
        t.name == "Clock" || t.name.StartsWith("Clock (");

    private static IEnumerable<Transform> FindClocks(GameObject root) =>
        root.GetComponentsInChildren<Transform>(true).Where(IsClock);

    private static bool HasTrigger(Transform clock) =>
        clock.GetComponentInChildren<EventTrigger>(true) != null;

    private static Transform FindTemplateCanvas(GameObject root)
    {
        foreach (Transform clock in FindClocks(root))
        {
            Transform canvas = clock.Find(CanvasName);
            if (canvas != null && canvas.GetComponentInChildren<EventTrigger>(true) != null)
                return canvas;
        }
        return null;
    }

    private static void CopyCanvas(Transform templateCanvas, Transform clock)
    {
        GameObject copy = Object.Instantiate(templateCanvas.gameObject, clock, false);
        copy.name = templateCanvas.name;
        Undo.RegisterCreatedObjectUndo(copy, "Clock Canvas");
    }

    private static bool HasConfiguredCall(EventTrigger t)
    {
        if (t.triggers == null) return false;
        foreach (EventTrigger.Entry e in t.triggers)
        {
            if (e.callback == null) continue;
            for (int i = 0; i < e.callback.GetPersistentEventCount(); i++)
            {
                if (e.callback.GetPersistentTarget(i) != null &&
                    !string.IsNullOrEmpty(e.callback.GetPersistentMethodName(i)))
                    return true;
            }
        }
        return false;
    }

    private static int RemovePushButtons(Transform clock, bool inPrefabContents)
    {
        int count = 0;
        var toRemove = clock.GetComponentsInChildren<Transform>(true)
            .Where(t => t != clock && t.name.StartsWith(PushButtonName))
            .Select(t => t.gameObject).ToList();

        foreach (GameObject pb in toRemove)
        {
            if (pb == null) continue;

            // Na cena, so remove o que nao pertence ao prefab (o prefab ja foi tratado)
            if (!inPrefabContents && PrefabUtility.IsPartOfPrefabInstance(pb) &&
                PrefabUtility.GetOutermostPrefabInstanceRoot(pb) != pb &&
                !PrefabUtility.IsAddedGameObjectOverride(PrefabUtility.GetNearestPrefabInstanceRoot(pb)))
                continue;

            if (inPrefabContents)
                Object.DestroyImmediate(pb);
            else
                Undo.DestroyObjectImmediate(pb);
            count++;
        }
        return count;
    }
}

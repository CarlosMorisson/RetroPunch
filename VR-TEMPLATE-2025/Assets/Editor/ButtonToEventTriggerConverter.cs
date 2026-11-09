using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Substitui componentes Button por EventTrigger (PointerEnter),
/// copiando os eventos do OnClick do Button para o EventTrigger.
/// Uso: selecione os objetos na Hierarchy e use o menu Tools/Button -> EventTrigger.
/// </summary>
public static class ButtonToEventTriggerConverter
{
    private const EventTriggerType TriggerType = EventTriggerType.PointerEnter;

    [MenuItem("Tools/Button -> EventTrigger/Converter Selecionados")]
    private static void ConvertSelected() => Run(includeChildren: false);

    [MenuItem("Tools/Button -> EventTrigger/Converter Selecionados + Filhos")]
    private static void ConvertSelectedAndChildren() => Run(includeChildren: true);

    [MenuItem("Tools/Button -> EventTrigger/Converter Selecionados", true)]
    [MenuItem("Tools/Button -> EventTrigger/Converter Selecionados + Filhos", true)]
    private static bool Validate() => Selection.gameObjects.Length > 0;

    private static void Run(bool includeChildren)
    {
        Undo.SetCurrentGroupName("Button -> EventTrigger");
        int group = Undo.GetCurrentGroup();
        int count = 0;

        foreach (GameObject go in Selection.gameObjects)
        {
            Button[] buttons = includeChildren
                ? go.GetComponentsInChildren<Button>(true)
                : go.GetComponents<Button>();

            foreach (Button button in buttons)
            {
                if (Convert(button)) count++;
            }
        }

        Undo.CollapseUndoOperations(group);
        Debug.Log($"[Button -> EventTrigger] {count} botão(ões) convertido(s) para {TriggerType}.");
    }

    private static bool Convert(Button button)
    {
        GameObject go = button.gameObject;

        EventTrigger trigger = go.GetComponent<EventTrigger>();
        if (trigger == null)
            trigger = Undo.AddComponent<EventTrigger>(go);
        else
            Undo.RecordObject(trigger, "Button -> EventTrigger");

        var srcSO = new SerializedObject(button);
        var dstSO = new SerializedObject(trigger);

        SerializedProperty srcCalls = srcSO.FindProperty("m_OnClick.m_PersistentCalls.m_Calls");
        SerializedProperty delegates = dstSO.FindProperty("m_Delegates");

        // Procura uma entrada PointerEnter existente ou cria uma nova.
        SerializedProperty entry = null;
        for (int i = 0; i < delegates.arraySize; i++)
        {
            SerializedProperty e = delegates.GetArrayElementAtIndex(i);
            if (e.FindPropertyRelative("eventID").enumValueIndex == (int)TriggerType)
            {
                entry = e;
                break;
            }
        }
        if (entry == null)
        {
            delegates.arraySize++;
            entry = delegates.GetArrayElementAtIndex(delegates.arraySize - 1);
            entry.FindPropertyRelative("eventID").enumValueIndex = (int)TriggerType;
            entry.FindPropertyRelative("callback.m_PersistentCalls.m_Calls").arraySize = 0;
        }

        SerializedProperty dstCalls = entry.FindPropertyRelative("callback.m_PersistentCalls.m_Calls");
        for (int i = 0; i < srcCalls.arraySize; i++)
        {
            dstCalls.arraySize++;
            CopyCall(srcCalls.GetArrayElementAtIndex(i), dstCalls.GetArrayElementAtIndex(dstCalls.arraySize - 1));
        }

        dstSO.ApplyModifiedProperties();
        PrefabUtility.RecordPrefabInstancePropertyModifications(trigger);

        Debug.Log($"[Button -> EventTrigger] {GetPath(go.transform)}: {srcCalls.arraySize} evento(s) copiado(s).", go);

        Undo.DestroyObjectImmediate(button);
        EditorUtility.SetDirty(go);
        return true;
    }

    private static void CopyCall(SerializedProperty src, SerializedProperty dst)
    {
        string[] fields =
        {
            "m_Target", "m_TargetAssemblyTypeName", "m_MethodName", "m_Mode", "m_CallState",
            "m_Arguments.m_ObjectArgument", "m_Arguments.m_ObjectArgumentAssemblyTypeName",
            "m_Arguments.m_IntArgument", "m_Arguments.m_FloatArgument",
            "m_Arguments.m_StringArgument", "m_Arguments.m_BoolArgument",
        };

        foreach (string f in fields)
        {
            SerializedProperty s = src.FindPropertyRelative(f);
            SerializedProperty d = dst.FindPropertyRelative(f);
            if (s == null || d == null) continue;
            switch (s.propertyType)
            {
                case SerializedPropertyType.ObjectReference: d.objectReferenceValue = s.objectReferenceValue; break;
                case SerializedPropertyType.String: d.stringValue = s.stringValue; break;
                case SerializedPropertyType.Integer: d.intValue = s.intValue; break;
                case SerializedPropertyType.Float: d.floatValue = s.floatValue; break;
                case SerializedPropertyType.Boolean: d.boolValue = s.boolValue; break;
                case SerializedPropertyType.Enum: d.enumValueIndex = s.enumValueIndex; break;
            }
        }
    }

    private static string GetPath(Transform t)
    {
        string path = t.name;
        while (t.parent != null)
        {
            t = t.parent;
            path = t.name + "/" + path;
        }
        return path;
    }
}

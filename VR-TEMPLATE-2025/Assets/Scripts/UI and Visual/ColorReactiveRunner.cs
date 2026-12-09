using UnityEngine;

/// <summary>
/// Atualiza todos os <see cref="ColorReactiveRenderer"/> num unico LateUpdate
/// (em vez de ~1.550 chamadas de LateUpdate por frame). Se cria sozinho.
/// Roda depois dos LateUpdate padrao para pegar as cores ja atualizadas do frame.
/// </summary>
[DefaultExecutionOrder(1000)]
public class ColorReactiveRunner : MonoBehaviour
{
    private static ColorReactiveRunner instance;

    internal static void Ensure()
    {
        if (instance != null)
            return;

        var go = new GameObject(nameof(ColorReactiveRunner));
        DontDestroyOnLoad(go);
        instance = go.AddComponent<ColorReactiveRunner>();
    }

    private void OnDestroy()
    {
        if (instance == this)
            instance = null;
    }

    private void LateUpdate()
    {
        ColorReactiveRenderer.TickAll();
    }
}

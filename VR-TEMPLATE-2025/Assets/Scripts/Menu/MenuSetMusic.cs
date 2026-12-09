using UnityEngine;

public class MenuSetMusic : MonoBehaviour
{
    [Header("Music Name")]
    public AudioClip MusicToSet;

    public void SetMusic()
    {
        // HandleMusicButton também resolve o beatmap da música (antes só o clip era trocado e o mapa ficava o da música anterior)
        if (StageLoadController.Instance != null)
            StageLoadController.Instance.HandleMusicButton(MusicToSet);

        // Toca um trecho do meio da música escolhida
        if (MenuMusicPreview.Instance != null)
            MenuMusicPreview.Instance.Play(MusicToSet);
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Recorde de uma música dentro de um escopo (geral ou um modo).</summary>
[Serializable]
public class SongRecord
{
    public string song;
    public int bestScore;
    public float bestAccuracy;
    public int bestStreak;
    public int plays;
    public int clears;
}

/// <summary>Uma partida jogada (histórico curto, mais recente primeiro).</summary>
[Serializable]
public class SessionRecord
{
    public string song;
    public int score;
    public float accuracy;
    public bool cleared;
    public int difficulty;
    public long unixTime;
}

/// <summary>Estatísticas acumuladas de um escopo: geral ou um modo de jogo.</summary>
[Serializable]
public class ScopeStats
{
    public int sessions;
    public int clears;
    public int totalScore;
    public int hits;
    public int misses;
    public int bestScore;
    public int bestStreak;
    public float bestAccuracy;
    public float calories;
    public float playSeconds;
    public List<SongRecord> songs = new List<SongRecord>();
    public List<SessionRecord> recent = new List<SessionRecord>();

    /// <summary>Precisão real (acertos / cubos), não média de médias.</summary>
    public float Accuracy => hits + misses > 0 ? hits * 100f / (hits + misses) : 0f;

    public bool HasData => sessions > 0 || totalScore > 0;

    /// <summary>Músicas ordenadas pelo melhor score (desempate: precisão).</summary>
    public List<SongRecord> TopSongs(int count)
    {
        var list = new List<SongRecord>(songs);
        list.Sort((a, b) =>
        {
            int c = b.bestScore.CompareTo(a.bestScore);
            return c != 0 ? c : b.bestAccuracy.CompareTo(a.bestAccuracy);
        });
        if (list.Count > count) list.RemoveRange(count, list.Count - count);
        return list;
    }

    internal void Add(string song, int score, int hitCount, int missCount, int streak, float kcal, float seconds, bool cleared, int difficulty)
    {
        float accuracy = hitCount + missCount > 0 ? hitCount * 100f / (hitCount + missCount) : 0f;

        sessions++;
        if (cleared) clears++;
        totalScore += score;
        hits += hitCount;
        misses += missCount;
        calories += kcal;
        playSeconds += seconds;
        bestScore = Mathf.Max(bestScore, score);
        bestStreak = Mathf.Max(bestStreak, streak);
        bestAccuracy = Mathf.Max(bestAccuracy, accuracy);

        if (!string.IsNullOrEmpty(song))
        {
            SongRecord record = songs.Find(s => s.song == song);
            if (record == null)
            {
                record = new SongRecord { song = song };
                songs.Add(record);
            }
            record.plays++;
            if (cleared) record.clears++;
            record.bestScore = Mathf.Max(record.bestScore, score);
            record.bestAccuracy = Mathf.Max(record.bestAccuracy, accuracy);
            record.bestStreak = Mathf.Max(record.bestStreak, streak);
        }

        recent.Insert(0, new SessionRecord
        {
            song = song,
            score = score,
            accuracy = accuracy,
            cleared = cleared,
            difficulty = difficulty,
            unixTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        });
        if (recent.Count > PlayerStats.RecentLimit)
            recent.RemoveRange(PlayerStats.RecentLimit, recent.Count - PlayerStats.RecentLimit);
    }
}

/// <summary>
/// Estatísticas do jogador salvas no PlayerPrefs (JSON por escopo).
/// Escopos: 0 = Geral, 1 = Puncher, 2 = Pusher, 3 = Adapter (Shooter).
/// </summary>
public static class PlayerStats
{
    public const int Overall = 0;
    public const int ScopeCount = 4;
    public const int RecentLimit = 10;

    private const string KeyPrefix = "Stats_v1_";
    private static readonly string[] ScopeKeys = { "overall", "puncher", "pusher", "shooter" };

    // Chaves antigas (MenuShowValues/PointController): usadas só para migrar o total geral uma vez
    private const string LegacyScore = "MainTotalScore";
    private const string LegacyErrors = "MainTotalErrors";
    private const string LegacyCalories = "MainTotalCalories";
    private const string LegacyBestStreak = "BestConsecutive";
    private const string MigratedKey = KeyPrefix + "migrated";

    private static ScopeStats[] cache;
    private static UnityEngine.Object lastRecordedSource;

    /// <summary>Disparado depois que uma partida é registrada ou os dados são apagados.</summary>
    public static event Action OnChanged;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        cache = null;
        lastRecordedSource = null;
        OnChanged = null;
    }

    public static int ScopeOf(GameType mode) => (int)mode + 1;

    public static ScopeStats Get(int scope)
    {
        EnsureLoaded();
        return cache[Mathf.Clamp(scope, 0, ScopeCount - 1)];
    }

    public static ScopeStats Get(GameType mode) => Get(ScopeOf(mode));

    /// <summary>Registra uma partida no geral e no modo jogado.</summary>
    public static void RecordSession(GameType mode, string song, int score, int hits, int misses,
        int bestStreak, float calories, float seconds, bool cleared, Difficulty difficulty)
    {
        EnsureLoaded();
        Get(Overall).Add(song, score, hits, misses, bestStreak, calories, seconds, cleared, (int)difficulty);
        Get(mode).Add(song, score, hits, misses, bestStreak, calories, seconds, cleared, (int)difficulty);
        Save(Overall);
        Save(ScopeOf(mode));
        PlayerPrefs.Save();
        OnChanged?.Invoke();
    }

    /// <summary>
    /// Lê o resultado da partida atual (PointController, calorias, música, modo) e registra.
    /// Chamado pela tela de resultado; ignora chamadas repetidas da mesma partida, o tutorial e o AutoPlay.
    /// </summary>
    public static void RecordCurrentSession()
    {
        PointController points = PointController.Instance;
        StageLoadController stage = StageLoadController.Instance;
        if (points == null || stage == null || stage.IsTutorial) return;
        if (points == lastRecordedSource) return;
        if (UnityEngine.Object.FindFirstObjectByType<AutoPlayDirector>() != null) return;
        lastRecordedSource = points;

        int tolerance = stage.CurrentDifficulty != null ? stage.CurrentDifficulty.ErrorTolerance : int.MaxValue;
        bool cleared = tolerance <= 0 || points.GetConsecutiveErrors() < tolerance;

        float calories = VRCalorieEstimator.Instance != null ? VRCalorieEstimator.Instance.GetTotalCalories() : 0f;

        float seconds = Time.timeSinceLevelLoad;
        SongController song = SongController.Instance;
        if (song != null && song.audioSource != null && song.audioSource.clip != null)
            seconds = cleared ? song.audioSource.clip.length : song.audioSource.time;

        string songName = stage.ChooseMusic != null ? stage.ChooseMusic.name : "";
        int score = points.Accept;

        RecordSession(stage.gameType, songName, score, points.Accept, points.Errors,
            points.GetBestConsecutiveInScene(), calories, seconds, cleared, stage.difficulty);
    }

    public static void ResetAll()
    {
        for (int i = 0; i < ScopeCount; i++)
            PlayerPrefs.DeleteKey(KeyPrefix + ScopeKeys[i]);
        PlayerPrefs.SetInt(MigratedKey, 1); // não remigra os totais antigos depois de um reset
        PlayerPrefs.Save();
        cache = null;
        OnChanged?.Invoke();
    }

    private static void EnsureLoaded()
    {
        if (cache != null) return;

        cache = new ScopeStats[ScopeCount];
        for (int i = 0; i < ScopeCount; i++)
        {
            string json = PlayerPrefs.GetString(KeyPrefix + ScopeKeys[i], "");
            ScopeStats stats = null;
            if (!string.IsNullOrEmpty(json))
            {
                try { stats = JsonUtility.FromJson<ScopeStats>(json); }
                catch (Exception e) { Debug.LogWarning($"[PlayerStats] Dados corrompidos em {ScopeKeys[i]}: {e.Message}"); }
            }
            cache[i] = stats ?? new ScopeStats();
            cache[i].songs ??= new List<SongRecord>();
            cache[i].recent ??= new List<SessionRecord>();
        }

        MigrateLegacy();
    }

    // Os totais antigos não tinham modo nem música: entram só no Geral, uma única vez.
    private static void MigrateLegacy()
    {
        if (PlayerPrefs.GetInt(MigratedKey, 0) == 1) return;
        PlayerPrefs.SetInt(MigratedKey, 1);

        ScopeStats overall = cache[Overall];
        if (overall.HasData) return;

        int legacyScore = PlayerPrefs.GetInt(LegacyScore, 0);
        if (legacyScore <= 0) return;

        overall.totalScore = legacyScore;
        overall.hits = legacyScore;
        overall.misses = PlayerPrefs.GetInt(LegacyErrors, 0);
        overall.calories = PlayerPrefs.GetFloat(LegacyCalories, 0f);
        overall.bestStreak = PlayerPrefs.GetInt(LegacyBestStreak, 0);
        Save(Overall);
        PlayerPrefs.Save();
    }

    private static void Save(int scope)
    {
        PlayerPrefs.SetString(KeyPrefix + ScopeKeys[scope], JsonUtility.ToJson(cache[scope]));
    }
}

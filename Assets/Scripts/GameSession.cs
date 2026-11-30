using System;
using System.Collections.Generic;
using UnityEngine;

public enum GameMode { Vagues, Campagne, Personnalise }
public enum MissionObjective { EliminerTous, Survivre, AbattreLeChef }
public enum EnemyDifficulty { Facile, Normal, Difficile, Extreme }
public enum ArmorLevel { Aucune, Normale, Beaucoup, Toujours }

// Réglages d'une partie (mode choisi dans le menu). Statique : survit au rechargement de la scène
// quand on recommence ou qu'on passe à la mission suivante.
public static class GameSession
{
    public static GameMode Mode = GameMode.Vagues;
    public static int MissionIndex;
    public static CustomSettings Custom = CustomSettings.Load();

    public static readonly string[] EnemyWeaponNames = { "Fusil", "Pompe", "Pistolet", "Sniper" };
    public static readonly string[] PlayerWeaponNames = { "Pistolet", "Fusil", "Pompe", "Sniper" };

    public static MissionDef CurrentMission =>
        Mode == GameMode.Campagne ? Missions[Mathf.Clamp(MissionIndex, 0, Missions.Count - 1)]
      : Mode == GameMode.Personnalise ? Custom.ToMission()
      : null;

    // ------------------------------------------------------------------ Campagne

    public static readonly List<MissionDef> Missions = new List<MissionDef>
    {
        new MissionDef { spareMagazines = 3,
            title = "1. Premier contact",
            briefing = "Vous n'avez qu'un pistolet. Éliminez la patrouille armée de pistolets.",
            objective = MissionObjective.EliminerTous, totalEnemies = 6, maxAlive = 3,
            playerWeapons = new[] { "Pistolet" }, enemyWeapons = new[] { "Pistolet" },
            difficulty = EnemyDifficulty.Facile, armor = ArmorLevel.Aucune },
        new MissionDef { spareMagazines = 3,
            title = "2. Combat rapproché",
            briefing = "Toujours au pistolet, face à des ennemis armés de fusils à pompe. Gardez vos distances !",
            objective = MissionObjective.EliminerTous, totalEnemies = 8, maxAlive = 3,
            playerWeapons = new[] { "Pistolet" }, enemyWeapons = new[] { "Pompe" },
            difficulty = EnemyDifficulty.Normal, armor = ArmorLevel.Aucune },
        new MissionDef { spareMagazines = 2,
            title = "3. Tireurs d'élite",
            briefing = "Des snipers tiennent le quartier. Fusil et pistolet autorisés. Restez à couvert.",
            objective = MissionObjective.EliminerTous, totalEnemies = 6, maxAlive = 3,
            playerWeapons = new[] { "Pistolet", "Fusil" }, enemyWeapons = new[] { "Sniper" },
            difficulty = EnemyDifficulty.Normal, armor = ArmorLevel.Normale },
        new MissionDef { spareMagazines = 4,
            title = "4. Tenir la position",
            briefing = "Survivez 2 minutes face à des renforts sans fin. Toutes les armes sont disponibles.",
            objective = MissionObjective.Survivre, surviveSeconds = 120f, maxAlive = 5,
            playerWeapons = null, enemyWeapons = null,
            difficulty = EnemyDifficulty.Normal, armor = ArmorLevel.Normale, timeBetweenSpawns = 2.5f, startGrenades = 3 },
        new MissionDef { spareMagazines = 2,
            title = "5. Unité blindée",
            briefing = "Ennemis avec casque et gilet. Le sniper perce tout : à vous de bien l'utiliser.",
            objective = MissionObjective.EliminerTous, totalEnemies = 10, maxAlive = 4,
            playerWeapons = new[] { "Pistolet", "Sniper" }, enemyWeapons = new[] { "Fusil" },
            difficulty = EnemyDifficulty.Normal, armor = ArmorLevel.Toujours },
        new MissionDef { spareMagazines = 3,
            title = "6. Chasse au chef",
            briefing = "Un chef très résistant (casque rouge) est protégé par sa garde. Abattez le chef.",
            objective = MissionObjective.AbattreLeChef, totalEnemies = 7, maxAlive = 4,
            playerWeapons = new[] { "Pistolet", "Fusil", "Pompe" }, enemyWeapons = null,
            difficulty = EnemyDifficulty.Difficile, armor = ArmorLevel.Normale, bossHealthMultiplier = 8f },
        new MissionDef { spareMagazines = 4,
            title = "7. Assaut final",
            briefing = "Un seul pistolet contre une armée bien équipée. Les kits de soins seront vos alliés.",
            objective = MissionObjective.EliminerTous, totalEnemies = 18, maxAlive = 5,
            playerWeapons = new[] { "Pistolet" }, enemyWeapons = null,
            difficulty = EnemyDifficulty.Difficile, armor = ArmorLevel.Beaucoup, enemyHealthMultiplier = 1.25f, startGrenades = 3 },
    };

    const string DoneKey = "VRShooter.MissionDone.";
    public static bool IsMissionDone(int i) => PlayerPrefs.GetInt(DoneKey + i, 0) == 1;
    public static void MarkMissionDone(int i) { PlayerPrefs.SetInt(DoneKey + i, 1); PlayerPrefs.Save(); }

    // ------------------------------------------------------------------ Valeurs de difficulté

    public static float DamageMultiplier(EnemyDifficulty d)
    {
        switch (d) { case EnemyDifficulty.Facile: return 0.6f; case EnemyDifficulty.Difficile: return 1.4f; case EnemyDifficulty.Extreme: return 2f; default: return 1f; }
    }

    public static float AccuracyBonus(EnemyDifficulty d)
    {
        switch (d) { case EnemyDifficulty.Facile: return -15f; case EnemyDifficulty.Difficile: return 12f; case EnemyDifficulty.Extreme: return 25f; default: return 0f; }
    }

    // Chances (casque, gilet) ; -1 = réglage du prefab.
    public static Vector2 ArmorChances(ArmorLevel a)
    {
        switch (a) { case ArmorLevel.Aucune: return Vector2.zero; case ArmorLevel.Beaucoup: return new Vector2(0.75f, 0.7f); case ArmorLevel.Toujours: return Vector2.one; default: return new Vector2(-1f, -1f); }
    }

    public static string Label(EnemyDifficulty d) => d == EnemyDifficulty.Extreme ? "Extrême" : d.ToString();
    public static string Label(ArmorLevel a) => a.ToString();
}

[Serializable]
public class MissionDef
{
    public string title;
    public string briefing;
    public MissionObjective objective = MissionObjective.EliminerTous;
    public int totalEnemies = 8;
    public int maxAlive = 4;
    public float surviveSeconds = 90f;
    public float timeBetweenSpawns = 2f;
    public string[] playerWeapons;   // null = toutes
    public string[] enemyWeapons;    // null = toutes
    public EnemyDifficulty difficulty = EnemyDifficulty.Normal;
    public ArmorLevel armor = ArmorLevel.Normale;
    public float enemyHealthMultiplier = 1f;
    public float bossHealthMultiplier = 8f;
    public bool medkits = true;
    public bool grenades = true;
    public int startGrenades = 1;
    [Tooltip("Munitions limitées : chargeurs de rechange par arme (-1 = illimité).")]
    public int spareMagazines = -1;
    [Tooltip("Caisses de munitions à ramasser sur la carte (si munitions limitées).")]
    public bool ammoPickups = true;

    public static bool Allows(string[] list, string name)
    {
        if (list == null || list.Length == 0) return true;
        return Array.IndexOf(list, name) >= 0;
    }

    public string ObjectiveLabel()
    {
        switch (objective)
        {
            case MissionObjective.Survivre: return "Survivre " + Mathf.RoundToInt(surviveSeconds) + " s";
            case MissionObjective.AbattreLeChef: return "Abattre le chef";
            default: return "Éliminer " + totalEnemies + " ennemis";
        }
    }
}

// Mode personnalisé : réglages choisis par le joueur (sauvegardés).
[Serializable]
public class CustomSettings
{
    public int totalEnemies = 15;
    public int maxAlive = 4;
    public int healthPercent = 100;
    public EnemyDifficulty difficulty = EnemyDifficulty.Normal;
    public ArmorLevel armor = ArmorLevel.Normale;
    public bool[] enemyWeapons = { true, true, true, true };  // Fusil, Pompe, Pistolet, Sniper
    public bool playerAllWeapons = true;                        // sinon pistolet seul
    public bool medkits = true;
    public bool grenades = true;

    const string Key = "VRShooter.Custom";

    public static CustomSettings Load()
    {
        CustomSettings s = null;
        try { s = JsonUtility.FromJson<CustomSettings>(PlayerPrefs.GetString(Key, "")); } catch { }
        if (s == null) s = new CustomSettings();
        if (s.enemyWeapons == null || s.enemyWeapons.Length != 4) s.enemyWeapons = new[] { true, true, true, true };
        return s;
    }

    public void Save()
    {
        PlayerPrefs.SetString(Key, JsonUtility.ToJson(this));
        PlayerPrefs.Save();
    }

    public MissionDef ToMission()
    {
        List<string> w = new List<string>();
        for (int i = 0; i < 4; i++) if (enemyWeapons[i]) w.Add(GameSession.EnemyWeaponNames[i]);
        return new MissionDef
        {
            title = "Partie personnalisée",
            briefing = "",
            objective = MissionObjective.EliminerTous,
            totalEnemies = Mathf.Max(1, totalEnemies),
            maxAlive = Mathf.Clamp(maxAlive, 1, totalEnemies),
            playerWeapons = playerAllWeapons ? null : new[] { "Pistolet" },
            enemyWeapons = w.Count > 0 ? w.ToArray() : null,
            difficulty = difficulty,
            armor = armor,
            enemyHealthMultiplier = healthPercent / 100f,
            medkits = medkits,
            grenades = grenades,
            startGrenades = grenades ? 2 : 0,
        };
    }
}

// Domino Spark: persistent player progress (PlayerPrefs JSON) and the reward economy.

using System;
using System.Collections.Generic;
using DominoSpark.Simulation;
using UnityEngine;

namespace DominoSpark.Meta
{
    [Serializable]
    public sealed class PlayerProgress
    {
        public int Version = 1;
        public int Coins = 150;
        public int CurrentLevel = 1;
        public int HighestUnlocked = 1;
        public List<int> Stars = new List<int>();          // index = level id - 1
        public List<string> OwnedSets = new List<string> { DominoSet.IvoryGold.Id };
        public List<string> OwnedEnvironments = new List<string> { BoardEnvironment.GoldenTerrace.Id };
        public string SelectedSet = DominoSet.IvoryGold.Id;
        public string SelectedEnvironment = BoardEnvironment.GoldenTerrace.Id;
        // Added with the theme picker; older saves load it as empty -> default theme.
        public string SelectedTheme = ThemeLibrary.DefaultId;
        // Added with over-the-air themes: paid themes bought with coins.
        public List<string> OwnedThemes = new List<string>();
        public bool SoundOn = true;
        public bool HapticsOn = true;
        public int TotalCascades;
        public int PerfectClears;
    }

    public sealed class ProgressStore
    {
        public const string PrefsKey = "domino_spark_progress_v1";
        public PlayerProgress Data { get; private set; }

        public event Action<int> CoinsChanged;

        public static ProgressStore Load()
        {
            var store = new ProgressStore();
            string json = PlayerPrefs.GetString(PrefsKey, "");
            PlayerProgress data = null;
            if (!string.IsNullOrEmpty(json))
            {
                try { data = JsonUtility.FromJson<PlayerProgress>(json); }
                catch (Exception e) { Debug.LogWarning("Domino Spark: discarding unreadable save: " + e.Message); }
            }
            store.Data = data ?? new PlayerProgress();
            store.Sanitize();
            return store;
        }

        private void Sanitize()
        {
            var d = Data;
            if (d.Stars == null) d.Stars = new List<int>();
            if (d.OwnedThemes == null) d.OwnedThemes = new List<string>();
            if (d.OwnedSets == null || d.OwnedSets.Count == 0) d.OwnedSets = new List<string> { DominoSet.IvoryGold.Id };
            if (d.OwnedEnvironments == null || d.OwnedEnvironments.Count == 0)
                d.OwnedEnvironments = new List<string> { BoardEnvironment.GoldenTerrace.Id };
            if (!d.OwnedSets.Contains(d.SelectedSet)) d.SelectedSet = DominoSet.IvoryGold.Id;
            if (!d.OwnedEnvironments.Contains(d.SelectedEnvironment)) d.SelectedEnvironment = BoardEnvironment.GoldenTerrace.Id;
            d.HighestUnlocked = Mathf.Max(1, d.HighestUnlocked);
            d.CurrentLevel = Mathf.Clamp(d.CurrentLevel, 1, d.HighestUnlocked);
            d.Coins = Mathf.Max(0, d.Coins);
        }

        public void Save()
        {
            PlayerPrefs.SetString(PrefsKey, JsonUtility.ToJson(Data));
            PlayerPrefs.Save();
        }

        public void ResetAll()
        {
            Data = new PlayerProgress();
            Save();
            CoinsChanged?.Invoke(Data.Coins);
        }

        public int StarsFor(int levelId)
        {
            int i = levelId - 1;
            return i >= 0 && i < Data.Stars.Count ? Data.Stars[i] : 0;
        }

        public bool IsCleared(int levelId) => StarsFor(levelId) > 0;

        public void AddCoins(int amount)
        {
            if (amount == 0) return;
            Data.Coins = Mathf.Max(0, Data.Coins + amount);
            Save();
            CoinsChanged?.Invoke(Data.Coins);
        }

        public bool TrySpend(int amount)
        {
            if (Data.Coins < amount) return false;
            AddCoins(-amount);
            return true;
        }

        /// <summary>Records a clear and unlocks the next level. Returns true on a first clear.</summary>
        public bool RecordClear(int levelId, int stars, int levelCount)
        {
            int i = levelId - 1;
            while (Data.Stars.Count <= i) Data.Stars.Add(0);
            bool first = Data.Stars[i] == 0;
            Data.Stars[i] = Mathf.Max(Data.Stars[i], stars);
            Data.HighestUnlocked = Mathf.Clamp(Mathf.Max(Data.HighestUnlocked, levelId + 1), 1, levelCount);
            Data.TotalCascades++;
            if (stars == 3) Data.PerfectClears++;
            Save();
            return first;
        }

        /// <summary>
        /// Called when downloaded levels extend the catalogue: a player who had cleared
        /// the old last level gets the first new one unlocked.
        /// </summary>
        public bool ExtendUnlocks(int levelCount)
        {
            int before = Data.HighestUnlocked;
            while (Data.HighestUnlocked < levelCount && IsCleared(Data.HighestUnlocked)) Data.HighestUnlocked++;
            if (Data.HighestUnlocked == before) return false;
            Save();
            return true;
        }

        public bool Owns(ThemeDefinition t) => t != null && (t.IsFree || Data.OwnedThemes.Contains(t.id));

        public bool TryBuy(ThemeDefinition t)
        {
            if (Owns(t)) return true;
            if (!TrySpend(t.price)) return false;
            Data.OwnedThemes.Add(t.id);
            Save();
            return true;
        }

        public bool Owns(DominoSet s) => Data.OwnedSets.Contains(s.Id);
        public bool Owns(BoardEnvironment e) => Data.OwnedEnvironments.Contains(e.Id);

        public bool TryBuy(DominoSet s)
        {
            if (Owns(s)) return true;
            if (!TrySpend(s.Price)) return false;
            Data.OwnedSets.Add(s.Id);
            Save();
            return true;
        }

        public bool TryBuy(BoardEnvironment e)
        {
            if (Owns(e)) return true;
            if (!TrySpend(e.Price)) return false;
            Data.OwnedEnvironments.Add(e.Id);
            Save();
            return true;
        }
    }

    /// <summary>Stars and coin rewards. Pure functions, so they are easy to tune and test.</summary>
    public static class RewardCalculator
    {
        /// <summary>3 stars for a first-ignition clear, fewer for retries or a used bridge hint.</summary>
        public static int Stars(int ignitions, int bridgesPlacedByAd)
        {
            int stars = ignitions <= 1 ? 3 : ignitions <= 3 ? 2 : 1;
            if (bridgesPlacedByAd > 0) stars = Mathf.Min(stars, 2);
            return stars;
        }

        public static int Coins(LevelDefinition level, int stars, bool firstClear)
        {
            int baseCoins = 12 + 3 * level.Difficulty + 6 * Mathf.Max(0, level.Branches - 1) + 4 * level.Gates.Length;
            float mult = stars >= 3 ? 1f : stars == 2 ? 0.75f : 0.5f;
            int coins = Mathf.RoundToInt(baseCoins * mult);
            return firstClear ? coins : Mathf.Max(3, coins / 4);
        }

        /// <summary>
        /// Coins added when the 2x FEVER ad is watched. The base payout was already
        /// credited when the level was cleared, so the bonus is exactly one more base
        /// payout: the total earned is 2x, never 3x.
        /// </summary>
        public static int FeverBonus(int basePayout) => Math.Max(0, basePayout);

        /// <summary>Fever doubling is offered only for multi-branch clears.</summary>
        public static bool FeverEligible(LevelDefinition level) => level.IsMultiBranch;
    }
}

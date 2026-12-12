// Domino Spark: board look switch used for the playtest comparison.
//  Compact (new): two dominoes per tile, steeper camera, slimmer border, tall boards.
//  Classic (old): three dominoes per tile, 50 degree camera, full border.
// Stored in PlayerPrefs; the Settings panel of development builds can flip it.

using UnityEngine;

namespace DominoSpark.Visuals
{
    public static class LookSettings
    {
        private const string Key = "ds_look_compact";

        public static bool Compact
        {
            get => PlayerPrefs.GetInt(Key, 1) == 1;
            set { PlayerPrefs.SetInt(Key, value ? 1 : 0); PlayerPrefs.Save(); }
        }

        public static int DominoesPerTile => Compact ? 2 : 3;
        public static float CameraPitch => Compact ? 60f : 50f;
        /// <summary>Kit border thickness relative to the modelled border (0.52 per side).</summary>
        public static float BorderScale => Compact ? 0.6f : 1f;
    }
}

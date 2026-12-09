// Domino Spark: rewarded-ad seam. Real SDKs (AdMob, AppLovin MAX, Unity LevelPlay)
// plug in behind IAdService; the game only ever talks to this interface.

using System;
using System.Collections;
using UnityEngine;

namespace DominoSpark.Meta
{
    public enum AdOutcome { Rewarded, Skipped, NotAvailable }

    public static class AdPlacements
    {
        /// <summary>Rewarded #1: snap one tray tile into its verified slot and lock it.</summary>
        public const string PlaceBridge = "place_bridge";
        /// <summary>Rewarded #2: double the coins of a multi-branch clear.</summary>
        public const string FeverMultiplier = "fever_2x";
    }

    public interface IAdService
    {
        bool IsRewardedReady(string placement);
        void ShowRewarded(string placement, Action<AdOutcome> onDone);
    }

    /// <summary>
    /// Development stand-in: always "loaded", always rewards after a short
    /// simulated view. Swap for a real adapter before shipping.
    /// </summary>
    public sealed class StubAdService : IAdService
    {
        private readonly MonoBehaviour host;
        private readonly float viewSeconds;

        public StubAdService(MonoBehaviour host, float viewSeconds = 0.6f)
        {
            this.host = host;
            this.viewSeconds = viewSeconds;
        }

        public bool IsRewardedReady(string placement) => true;

        public void ShowRewarded(string placement, Action<AdOutcome> onDone)
        {
            if (host == null || !host.isActiveAndEnabled)
            {
                onDone?.Invoke(AdOutcome.Rewarded);
                return;
            }
            host.StartCoroutine(Simulate(placement, onDone));
        }

        private IEnumerator Simulate(string placement, Action<AdOutcome> onDone)
        {
            Debug.Log("[StubAdService] showing rewarded ad: " + placement);
            yield return new WaitForSecondsRealtime(viewSeconds);
            onDone?.Invoke(AdOutcome.Rewarded);
        }
    }
}

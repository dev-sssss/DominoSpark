// Domino Spark: short haptic taps. Android uses VibrationEffect one-shots (API 26+)
// with amplitude control; other platforms fall back to Handheld.Vibrate for
// heavy taps only, because that call is a long buzz.

using UnityEngine;

namespace DominoSpark.Meta
{
    public static class HapticsService
    {
        public static bool Enabled = true;

#if UNITY_ANDROID && !UNITY_EDITOR
        private static AndroidJavaObject vibrator;
        private static AndroidJavaClass effectClass;
        private static int sdk = -1;

        private static void EnsureAndroid()
        {
            if (sdk >= 0) return;
            try
            {
                using (var version = new AndroidJavaClass("android.os.Build$VERSION"))
                    sdk = version.GetStatic<int>("SDK_INT");
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                {
                    var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                    vibrator = activity.Call<AndroidJavaObject>("getSystemService", "vibrator");
                }
                if (sdk >= 26) effectClass = new AndroidJavaClass("android.os.VibrationEffect");
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("Domino Spark haptics unavailable: " + e.Message);
                sdk = 0;
                vibrator = null;
            }
        }

        private static void AndroidPulse(long ms, int amplitude)
        {
            EnsureAndroid();
            if (vibrator == null) return;
            if (effectClass != null)
            {
                using (var effect = effectClass.CallStatic<AndroidJavaObject>("createOneShot", ms, amplitude))
                    vibrator.Call("vibrate", effect);
            }
            else if (amplitude > 200)
            {
                // Pre-Oreo devices have no amplitude control: only heavy taps buzz.
                // Referencing Handheld.Vibrate also makes Unity add the VIBRATE permission.
                Handheld.Vibrate();
            }
        }
#endif

        public static void Light()
        {
            if (!Enabled) return;
#if UNITY_ANDROID && !UNITY_EDITOR
            AndroidPulse(12, 60);
#endif
        }

        public static void Medium()
        {
            if (!Enabled) return;
#if UNITY_ANDROID && !UNITY_EDITOR
            AndroidPulse(22, 140);
#endif
        }

        public static void Heavy()
        {
            if (!Enabled) return;
#if UNITY_ANDROID && !UNITY_EDITOR
            AndroidPulse(45, 255);
#elif UNITY_IOS && !UNITY_EDITOR
            Handheld.Vibrate();
#endif
        }
    }
}

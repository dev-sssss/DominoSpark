// Domino Spark: the HUD and every menu panel, built at runtime from UiKit.
// The HUD only raises events and displays what it is given; the level
// controller owns all game state.

using System;
using System.Collections.Generic;
using DominoSpark.Audio;
using DominoSpark.Meta;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DominoSpark.UI
{
    public enum HudMode { Build, Cascade, Result }

    [DisallowMultipleComponent]
    public sealed class DominoHUD : MonoBehaviour
    {
        public const float TopBarHeight = 150f;
        public const float BottomBarHeight = 300f;
        private const int LevelsPerPage = 20;

        public event Action IgnitePressed, ResetPressed, PlaceBridgePressed, NextPressed, RetryPressed, FeverPressed,
            ShopOpened, SettingsOpened, LevelsOpened, ResetProgressConfirmed, PanelClosed;
        public event Action<int> LevelChosen;
        public event Action<DominoSet> SetChosen;
        public event Action<BoardEnvironment> EnvironmentChosen;
        public event Action<bool> SoundToggled, HapticsToggled;

        public Canvas Canvas { get; private set; }
        public bool AnyPanelOpen => openPanel != null;

        private RectTransform safe, overlay, topBar, bottomBar;
        private Text levelLabel, coinsLabel, bridgesLabel, toastLabel, speedHint;
        private Image[] bestStars;
        private UiKit.ButtonRefs ignite, resetBtn, bridgeBtn;
        private Image igniteGlow;
        private CanvasGroup toastGroup, bottomGroup;
        private bool igniteReady;
        private float toastUntil;
        private int coinsShown, coinsTarget;
        private float coinsRollStart;
        private int coinsRollFrom;

        // panels
        private RectTransform openPanel;
        private RectTransform winPanel, failPanel, shopPanel, settingsPanel, levelsPanel;
        private Image[] winStars;
        private Text winCoins, winStats, failTitle, failReason, failProgress, soundLabel, hapticsLabel, resetLabel, levelsPageLabel;
        private UiKit.ButtonRefs feverBtn, nextBtn, failHintBtn;
        private RectTransform shopList, levelsGrid;
        private float winShownAt = -1f;
        private int winStarCount;
        private int starsChimed;
        private float resetArmedUntil;
        private int levelsPage;
        private ProgressStore shopStore;
        private int levelsCount;

        // ------------------------------------------------------------------
        // Construction
        // ------------------------------------------------------------------
        public static DominoHUD Create(Transform parent)
        {
            EnsureEventSystem();
            var go = new GameObject("DominoHUD", typeof(RectTransform));
            go.layer = 5;
            go.transform.SetParent(parent, false);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080f, 1920f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0f;
            go.AddComponent<GraphicRaycaster>();
            var hud = go.AddComponent<DominoHUD>();
            hud.Canvas = canvas;
            hud.Build();
            return hud;
        }

        public static void EnsureEventSystem()
        {
            if (EventSystem.current != null) return;
#if UNITY_2023_1_OR_NEWER
            if (UnityEngine.Object.FindFirstObjectByType<EventSystem>() != null) return;
#else
            if (UnityEngine.Object.FindObjectOfType<EventSystem>() != null) return;
#endif
            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
#if ENABLE_INPUT_SYSTEM && DOMINO_INPUT_SYSTEM
            es.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
#else
            es.AddComponent<StandaloneInputModule>();
#endif
        }

        private void Build()
        {
            safe = UiKit.Rect("SafeArea", transform).Stretch();
            safe.gameObject.AddComponent<SafeAreaFitter>();
            BuildTopBar();
            BuildBottomBar();
            winPanel = BuildWinPanel();
            failPanel = BuildFailPanel();
            shopPanel = BuildShopPanel();
            settingsPanel = BuildSettingsPanel();
            levelsPanel = BuildLevelsPanel();
            // Toasts live above every panel (e.g. "need more coins" over the shop).
            overlay = UiKit.Rect("Overlay", transform).Stretch();
            overlay.gameObject.AddComponent<SafeAreaFitter>();
            BuildToast();
            HideAll();
        }

        private void BuildTopBar()
        {
            topBar = UiKit.Rect("TopBar", safe).Anchor(new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0, TopBarHeight));

            var settings = UiKit.Button("Settings", topBar, null, 0, UiPalette.Ink, UiPalette.Cream, () => SettingsOpened?.Invoke());
            settings.Rect.Anchor(new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(28, -6), new Vector2(100, 100));
            var gearImg = UiKit.Image("Gear", settings.Rect, UiKit.Gear, UiPalette.Cream);
            gearImg.rectTransform.Stretch(18, 18, 18, 18);

            var levels = UiKit.Button("Levels", topBar, "LEVELS", 34, UiPalette.Ink, UiPalette.Cream, () => LevelsOpened?.Invoke());
            levels.Rect.Anchor(new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(146, -6), new Vector2(190, 100));

            var titlePill = UiKit.Image("TitlePill", topBar, UiKit.Rounded, new Color(UiPalette.Cream.r, UiPalette.Cream.g, UiPalette.Cream.b, 0.92f));
            titlePill.rectTransform.Anchor(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, -6), new Vector2(300, 124));
            levelLabel = UiKit.Text("Level", topBar, "LEVEL 1", 50, UiPalette.Ink);
            levelLabel.rectTransform.Anchor(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, 14), new Vector2(280, 64));
            var starRow = UiKit.Rect("BestStars", topBar).Anchor(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, -36), new Vector2(150, 40));
            bestStars = new Image[3];
            for (int i = 0; i < 3; i++)
            {
                bestStars[i] = UiKit.Image("Star" + i, starRow, UiKit.Star, UiPalette.Grey);
                bestStars[i].rectTransform.Anchor(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2((i - 1) * 46, 0), new Vector2(40, 40));
            }

            var shop = UiKit.Button("Shop", topBar, "SHOP", 34, UiPalette.Plum, UiPalette.Cream, () => ShopOpened?.Invoke());
            shop.Rect.Anchor(new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-28, -6), new Vector2(150, 100));

            var coins = UiKit.Button("Coins", topBar, null, 0, UiPalette.Ink, UiPalette.Cream, () => ShopOpened?.Invoke());
            coins.Rect.Anchor(new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-196, -6), new Vector2(230, 100));
            var coinIcon = UiKit.Image("CoinIcon", coins.Rect, UiKit.Circle, UiPalette.Sun);
            coinIcon.rectTransform.Anchor(new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(18, 0), new Vector2(56, 56));
            var coinInner = UiKit.Image("Inner", coinIcon.rectTransform, UiKit.Circle, new Color(1f, 0.72f, 0.12f));
            coinInner.rectTransform.Stretch(12, 12, 12, 12);
            coinsLabel = UiKit.Text("Amount", coins.Rect, "0", 40, UiPalette.Cream, TextAnchor.MiddleRight);
            coinsLabel.rectTransform.Stretch(80, 22, 8, 8);
        }

        private void BuildBottomBar()
        {
            bottomBar = UiKit.Rect("BottomBar", safe).Anchor(new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(0, BottomBarHeight));
            bottomGroup = bottomBar.gameObject.AddComponent<CanvasGroup>();

            var bridgesPill = UiKit.Image("BridgesPill", bottomBar, UiKit.Rounded, new Color(UiPalette.Ink.r, UiPalette.Ink.g, UiPalette.Ink.b, 0.82f));
            bridgesPill.rectTransform.Anchor(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 222), new Vector2(330, 60));
            bridgesLabel = UiKit.Text("Bridges", bridgesPill.rectTransform, "BRIDGES 0/0", 34, UiPalette.Cream);
            bridgesLabel.rectTransform.Stretch(10, 10, 4, 4);

            igniteGlow = UiKit.Image("IgniteGlow", bottomBar, UiKit.Glow, new Color(1f, 0.6f, 0.2f, 0.0f));
            igniteGlow.rectTransform.Anchor(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0.5f), new Vector2(0, 120), new Vector2(720, 330));

            ignite = UiKit.Button("Ignite", bottomBar, "IGNITE", 66, UiPalette.Coral, Color.white, () => IgnitePressed?.Invoke());
            ignite.Rect.Anchor(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0.5f), new Vector2(0, 120), new Vector2(420, 150));
            ignite.Label.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(0, -4);

            resetBtn = UiKit.Button("Reset", bottomBar, "RESET", 34, UiPalette.Ink, UiPalette.Cream, () => ResetPressed?.Invoke());
            resetBtn.Rect.Anchor(new Vector2(0, 0), new Vector2(0, 0), new Vector2(0, 0.5f), new Vector2(28, 120), new Vector2(190, 110));

            bridgeBtn = UiKit.Button("PlaceBridge", bottomBar, "PLACE 1\nBRIDGE", 30, UiPalette.Mint, UiPalette.Ink, () => PlaceBridgePressed?.Invoke());
            bridgeBtn.Rect.Anchor(new Vector2(1, 0), new Vector2(1, 0), new Vector2(1, 0.5f), new Vector2(-28, 120), new Vector2(210, 120));
            bridgeBtn.Label.rectTransform.Stretch(12, 46, 6, 6);
            AdBadge(bridgeBtn.Rect);

            var hintPill = UiKit.Image("SpeedHint", safe, UiKit.Rounded, new Color(UiPalette.Ink.r, UiPalette.Ink.g, UiPalette.Ink.b, 0.7f));
            hintPill.rectTransform.Anchor(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 60), new Vector2(420, 64));
            var hintText = UiKit.Text("Label", hintPill.rectTransform, "TAP TO SPEED UP", 30, UiPalette.Cream);
            hintText.rectTransform.Stretch(10, 10, 4, 4);
            speedHint = hintText;
        }

        private static void AdBadge(RectTransform parent)
        {
            var badge = UiKit.Image("AdBadge", parent, UiKit.Rounded, UiPalette.Ink);
            badge.rectTransform.Anchor(new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-10, 0), new Vector2(44, 44));
            var play = UiKit.Text("Play", badge.rectTransform, "AD", 20, UiPalette.Sun);
            play.rectTransform.Stretch();
        }

        private void BuildToast()
        {
            var bg = UiKit.Image("Toast", overlay, UiKit.Rounded, new Color(UiPalette.Ink.r, UiPalette.Ink.g, UiPalette.Ink.b, 0.9f));
            bg.rectTransform.Anchor(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -TopBarHeight - 20), new Vector2(900, 96));
            toastGroup = bg.gameObject.AddComponent<CanvasGroup>();
            toastGroup.blocksRaycasts = false;
            toastGroup.interactable = false;
            toastLabel = UiKit.Text("Message", bg.rectTransform, "", 36, UiPalette.Cream);
            toastLabel.rectTransform.Stretch(24, 24, 8, 8);
            toastGroup.alpha = 0f;
        }

        private RectTransform Modal(string name, string title, float height, out RectTransform card)
        {
            var dim = UiKit.Image(name, transform, null, UiPalette.Dim, true);
            dim.rectTransform.Stretch();
            card = UiKit.Image("Card", dim.rectTransform, UiKit.Rounded, UiPalette.Cream, true).rectTransform;
            card.Anchor(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(900, height));
            card.gameObject.AddComponent<FitScale>();
            var titleText = UiKit.Text("Title", card, title, 64, UiPalette.Ink);
            titleText.rectTransform.Anchor(new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -36), new Vector2(-60, 90));
            return dim.rectTransform;
        }

        private UiKit.ButtonRefs CloseButton(RectTransform card)
        {
            var b = UiKit.Button("Close", card, "X", 40, UiPalette.Ink, UiPalette.Cream, () => { HideAll(); PanelClosed?.Invoke(); });
            b.Rect.Anchor(new Vector2(1, 1), new Vector2(1, 1), new Vector2(1, 1), new Vector2(-24, -24), new Vector2(88, 88));
            return b;
        }

        private RectTransform BuildWinPanel()
        {
            var panel = Modal("WinPanel", "CASCADE COMPLETE!", 900, out var card);
            var row = UiKit.Rect("Stars", card).Anchor(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 0.5f), new Vector2(0, -250), new Vector2(560, 180));
            winStars = new Image[3];
            for (int i = 0; i < 3; i++)
            {
                winStars[i] = UiKit.Image("Star" + i, row, UiKit.Star, UiPalette.Sun);
                float size = i == 1 ? 190 : 150;
                winStars[i].rectTransform.Anchor(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2((i - 1) * 180, i == 1 ? 20 : 0), new Vector2(size, size));
            }
            winCoins = UiKit.Text("Coins", card, "+0", 60, UiPalette.Coral);
            winCoins.rectTransform.Anchor(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 0.5f), new Vector2(0, -410), new Vector2(700, 80));
            winStats = UiKit.Text("Stats", card, "", 32, UiPalette.InkSoft, TextAnchor.MiddleCenter, FontStyle.Normal);
            winStats.rectTransform.Anchor(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 0.5f), new Vector2(0, -490), new Vector2(780, 60));

            feverBtn = UiKit.Button("Fever", card, "2x FEVER COINS", 40, UiPalette.Sun, UiPalette.Ink, () => FeverPressed?.Invoke());
            feverBtn.Rect.Anchor(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 210), new Vector2(620, 120));
            feverBtn.Label.rectTransform.Stretch(12, 60, 6, 6);
            AdBadge(feverBtn.Rect);

            nextBtn = UiKit.Button("Next", card, "NEXT", 56, UiPalette.Coral, Color.white, () => NextPressed?.Invoke());
            nextBtn.Rect.Anchor(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 50), new Vector2(620, 130));
            return panel;
        }

        private RectTransform BuildFailPanel()
        {
            var panel = Modal("FailPanel", "SO CLOSE!", 720, out var card);
            failTitle = card.Find("Title").GetComponent<Text>();
            failReason = UiKit.Text("Reason", card, "", 40, UiPalette.Ink, TextAnchor.MiddleCenter, FontStyle.Normal);
            failReason.rectTransform.Anchor(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -150), new Vector2(780, 190));
            failProgress = UiKit.Text("Progress", card, "", 34, UiPalette.Coral);
            failProgress.rectTransform.Anchor(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -350), new Vector2(780, 60));

            var retry = UiKit.Button("Retry", card, "ADJUST & RETRY", 46, UiPalette.Coral, Color.white, () => RetryPressed?.Invoke());
            retry.Rect.Anchor(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 190), new Vector2(620, 124));
            failHintBtn = UiKit.Button("Hint", card, "PLACE 1 BRIDGE", 38, UiPalette.Mint, UiPalette.Ink, () => PlaceBridgePressed?.Invoke());
            failHintBtn.Rect.Anchor(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 50), new Vector2(620, 110));
            failHintBtn.Label.rectTransform.Stretch(12, 60, 6, 6);
            AdBadge(failHintBtn.Rect);
            return panel;
        }

        private RectTransform BuildShopPanel()
        {
            var panel = Modal("ShopPanel", "COLLECTION", 1500, out var card);
            CloseButton(card);
            shopList = UiKit.Rect("List", card).Stretch(40, 40, 150, 40);
            var layout = shopList.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 14;
            layout.childControlHeight = true;
            layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = true;
            return panel;
        }

        private RectTransform BuildSettingsPanel()
        {
            var panel = Modal("SettingsPanel", "SETTINGS", 800, out var card);
            CloseButton(card);
            var sound = UiKit.Button("Sound", card, "SOUND: ON", 44, UiPalette.Ink, UiPalette.Cream, () => SoundToggled?.Invoke(!soundOn));
            sound.Rect.Anchor(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -170), new Vector2(620, 120));
            soundLabel = sound.Label;
            var haptics = UiKit.Button("Haptics", card, "HAPTICS: ON", 44, UiPalette.Ink, UiPalette.Cream, () => HapticsToggled?.Invoke(!hapticsOn));
            haptics.Rect.Anchor(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -320), new Vector2(620, 120));
            hapticsLabel = haptics.Label;
            var reset = UiKit.Button("ResetProgress", card, "RESET PROGRESS", 40, UiPalette.Coral, Color.white, OnResetProgressTapped);
            reset.Rect.Anchor(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -470), new Vector2(620, 120));
            resetLabel = reset.Label;
            var ver = UiKit.Text("Version", card, "Domino Spark  v" + Application.version, 28, UiPalette.InkSoft, TextAnchor.MiddleCenter, FontStyle.Normal);
            ver.rectTransform.Anchor(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 40), new Vector2(700, 50));
            return panel;
        }

        private RectTransform BuildLevelsPanel()
        {
            var panel = Modal("LevelsPanel", "LEVELS", 1500, out var card);
            CloseButton(card);
            levelsGrid = UiKit.Rect("Grid", card).Stretch(50, 50, 160, 190);
            var grid = levelsGrid.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(140, 196);
            grid.spacing = new Vector2(22, 26);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 5;
            grid.childAlignment = TextAnchor.UpperCenter;

            var prev = UiKit.Button("Prev", card, "<", 56, UiPalette.Ink, UiPalette.Cream, () => ChangeLevelsPage(-1));
            prev.Rect.Anchor(new Vector2(0, 0), new Vector2(0, 0), new Vector2(0, 0), new Vector2(50, 50), new Vector2(150, 110));
            var next = UiKit.Button("Next", card, ">", 56, UiPalette.Ink, UiPalette.Cream, () => ChangeLevelsPage(1));
            next.Rect.Anchor(new Vector2(1, 0), new Vector2(1, 0), new Vector2(1, 0), new Vector2(-50, 50), new Vector2(150, 110));
            levelsPageLabel = UiKit.Text("Page", card, "1-20", 40, UiPalette.Ink);
            levelsPageLabel.rectTransform.Anchor(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 50), new Vector2(400, 110));
            return panel;
        }

        // ------------------------------------------------------------------
        // Display API
        // ------------------------------------------------------------------
        public float TopFraction => ScreenFraction(TopBarHeight);
        public float BottomFraction => ScreenFraction(BottomBarHeight);

        private float ScreenFraction(float refUnits)
        {
            if (Canvas == null || Screen.height <= 0) return 0.1f;
            return refUnits * Canvas.scaleFactor / Screen.height;
        }

        public void SetLevel(int id, int bestStars)
        {
            levelLabel.text = "LEVEL " + id;
            for (int i = 0; i < 3; i++) this.bestStars[i].color = i < bestStars ? UiPalette.Sun : new Color(0.72f, 0.69f, 0.64f, 0.6f);
        }

        public void SetCoins(int coins, bool animate)
        {
            coinsTarget = coins;
            if (!animate)
            {
                coinsShown = coins;
                coinsLabel.text = coins.ToString();
                coinsRollStart = -1f;
                return;
            }
            coinsRollFrom = coinsShown;
            coinsRollStart = Time.unscaledTime;
        }

        public void SetBridges(int filled, int total)
        {
            bridgesLabel.text = total > 0 ? $"BRIDGES {filled}/{total}" : "";
            bridgesLabel.transform.parent.gameObject.SetActive(total > 0);
        }

        public void SetIgniteReady(bool ready)
        {
            igniteReady = ready;
            ignite.Background.color = ready ? UiPalette.Coral : new Color(0.78f, 0.62f, 0.58f, 1f);
        }

        public void SetPlaceBridgeAvailable(bool available)
        {
            bridgeBtn.Button.interactable = available;
            failHintBtn.Button.interactable = available;
        }

        public void SetMode(HudMode mode)
        {
            bottomGroup.alpha = mode == HudMode.Build ? 1f : 0f;
            bottomGroup.interactable = mode == HudMode.Build;
            bottomGroup.blocksRaycasts = mode == HudMode.Build;
            speedHint.transform.parent.gameObject.SetActive(mode == HudMode.Cascade);
        }

        public void Toast(string message, float seconds = 2.4f)
        {
            toastLabel.text = message;
            toastUntil = Time.unscaledTime + seconds;
        }

        public void HideAll()
        {
            foreach (var p in new[] { winPanel, failPanel, shopPanel, settingsPanel, levelsPanel })
                if (p != null) p.gameObject.SetActive(false);
            openPanel = null;
            winShownAt = -1f;
        }

        private void Open(RectTransform panel)
        {
            HideAll();
            panel.gameObject.SetActive(true);
            panel.SetAsLastSibling();
            overlay.SetAsLastSibling();
            openPanel = panel;
        }

        public void ShowWin(int stars, int coins, bool feverOffered, string stats)
        {
            Open(winPanel);
            winStarCount = stars;
            starsChimed = 0;
            winShownAt = Time.unscaledTime;
            winCoins.text = "+" + coins + " COINS";
            winStats.text = stats;
            feverBtn.Rect.gameObject.SetActive(feverOffered);
            feverBtn.Button.interactable = feverOffered;
            feverBtn.Label.text = "2x FEVER COINS";
            for (int i = 0; i < 3; i++) winStars[i].rectTransform.localScale = Vector3.zero;
        }

        public void FeverClaimed(int totalCoins)
        {
            winCoins.text = "+" + totalCoins + " COINS  (2x FEVER!)";
            feverBtn.Button.interactable = false;
            feverBtn.Label.text = "FEVER CLAIMED";
        }

        public void ShowFail(string title, string reason, string progress)
        {
            Open(failPanel);
            failTitle.text = title;
            failReason.text = reason;
            failProgress.text = progress;
        }

        // Shop ---------------------------------------------------------------
        public void ShowShop(ProgressStore store)
        {
            shopStore = store;
            Open(shopPanel);
            RefreshShop();
        }

        public void RefreshShop()
        {
            if (shopStore == null || shopList == null) return;
            UiKit.Clear(shopList);
            Header(shopList, "DOMINO SETS");
            foreach (var s in DominoSet.All)
            {
                var set = s;
                bool owned = shopStore.Owns(set);
                bool selected = shopStore.Data.SelectedSet == set.Id;
                ShopRow(shopList, set.Name, set.Body, set.Pip, set.Price, owned, selected, () => SetChosen?.Invoke(set));
            }
            Header(shopList, "BOARDS");
            foreach (var e in BoardEnvironment.All)
            {
                var env = e;
                bool owned = shopStore.Owns(env);
                bool selected = shopStore.Data.SelectedEnvironment == env.Id;
                ShopRow(shopList, env.Name, env.TileA, env.SlotGlow, env.Price, owned, selected, () => EnvironmentChosen?.Invoke(env));
            }
        }

        private static void Header(Transform list, string text)
        {
            var t = UiKit.Text("Header", list, text, 40, UiPalette.Plum, TextAnchor.LowerLeft);
            var le = t.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = 76;
        }

        private void ShopRow(Transform list, string name, Color a, Color b, int price, bool owned, bool selected, Action onTap)
        {
            var row = UiKit.Image("Row", list, UiKit.Rounded, Color.white);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 130;
            var sw1 = UiKit.Image("SwatchA", row.rectTransform, UiKit.Rounded, a);
            sw1.rectTransform.Anchor(new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(22, 0), new Vector2(86, 86));
            var sw2 = UiKit.Image("SwatchB", sw1.rectTransform, UiKit.Circle, b);
            sw2.rectTransform.Anchor(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(38, 38));
            var label = UiKit.Text("Name", row.rectTransform, name, 40, UiPalette.Ink, TextAnchor.MiddleLeft);
            label.rectTransform.Stretch(130, 300, 10, 10);

            string text = selected ? "EQUIPPED" : owned ? "EQUIP" : price.ToString("N0");
            Color bg = selected ? UiPalette.Grey : owned ? UiPalette.Mint : UiPalette.Sun;
            var btn = UiKit.Button("Action", row.rectTransform, text, 36, bg, UiPalette.Ink, () => onTap());
            btn.Rect.Anchor(new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-18, 0), new Vector2(260, 96));
            btn.Button.interactable = !selected;
            if (!owned)
            {
                var coin = UiKit.Image("Coin", btn.Rect, UiKit.Circle, new Color(1f, 0.72f, 0.12f));
                coin.rectTransform.Anchor(new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(20, 0), new Vector2(40, 40));
                btn.Label.rectTransform.Stretch(60, 12, 6, 6);
            }
        }

        // Settings -----------------------------------------------------------
        private bool soundOn = true, hapticsOn = true;

        public void ShowSettings(bool sound, bool haptics)
        {
            Open(settingsPanel);
            SetSettings(sound, haptics);
            resetArmedUntil = 0f;
            resetLabel.text = "RESET PROGRESS";
        }

        public void SetSettings(bool sound, bool haptics)
        {
            soundOn = sound;
            hapticsOn = haptics;
            soundLabel.text = sound ? "SOUND: ON" : "SOUND: OFF";
            hapticsLabel.text = haptics ? "HAPTICS: ON" : "HAPTICS: OFF";
        }

        private void OnResetProgressTapped()
        {
            if (Time.unscaledTime < resetArmedUntil)
            {
                resetArmedUntil = 0f;
                resetLabel.text = "PROGRESS RESET";
                ResetProgressConfirmed?.Invoke();
                return;
            }
            resetArmedUntil = Time.unscaledTime + 3f;
            resetLabel.text = "TAP AGAIN TO CONFIRM";
        }

        // Levels -------------------------------------------------------------
        public void ShowLevels(ProgressStore store, int count, int current)
        {
            shopStore = store;
            levelsCount = count;
            levelsPage = Mathf.Max(0, (current - 1) / LevelsPerPage);
            Open(levelsPanel);
            RefreshLevels();
        }

        private void ChangeLevelsPage(int delta)
        {
            int pages = Mathf.Max(1, (levelsCount + LevelsPerPage - 1) / LevelsPerPage);
            levelsPage = Mathf.Clamp(levelsPage + delta, 0, pages - 1);
            RefreshLevels();
        }

        private void RefreshLevels()
        {
            if (shopStore == null) return;
            UiKit.Clear(levelsGrid);
            int start = levelsPage * LevelsPerPage + 1;
            int end = Mathf.Min(levelsCount, start + LevelsPerPage - 1);
            levelsPageLabel.text = $"{start}-{end}";
            for (int id = start; id <= end; id++)
            {
                int level = id;
                bool unlocked = level <= shopStore.Data.HighestUnlocked;
                int stars = shopStore.StarsFor(level);
                var b = UiKit.Button("L" + level, levelsGrid, unlocked ? level.ToString() : "", 48,
                    unlocked ? (stars > 0 ? UiPalette.Ink : UiPalette.Plum) : new Color(0.8f, 0.77f, 0.72f), UiPalette.Cream,
                    () => LevelChosen?.Invoke(level));
                b.Button.interactable = unlocked;
                if (b.Label != null) b.Label.rectTransform.Stretch(6, 6, 10, 60);
                if (!unlocked)
                {
                    var lockTxt = UiKit.Text("Lock", b.Rect, "LOCKED", 22, new Color(0.45f, 0.42f, 0.4f));
                    lockTxt.rectTransform.Stretch(4, 4, 60, 60);
                    continue;
                }
                for (int s = 0; s < 3; s++)
                {
                    var st = UiKit.Image("S" + s, b.Rect, UiKit.Star, s < stars ? UiPalette.Sun : new Color(1f, 1f, 1f, 0.2f));
                    st.rectTransform.Anchor(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2((s - 1) * 40, 16), new Vector2(38, 38));
                }
            }
        }

        // ------------------------------------------------------------------
        // Animation
        // ------------------------------------------------------------------
        private void Update()
        {
            float t = Time.unscaledTime;

            // IGNITE: breathing glow when every bridge is placed.
            float glowA = igniteReady ? 0.45f + Mathf.Sin(t * 4.2f) * 0.2f : 0f;
            igniteGlow.color = new Color(1f, 0.58f, 0.2f, Mathf.Lerp(igniteGlow.color.a, glowA, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 8f)));
            var press = ignite.Rect.GetComponent<ButtonPress>();
            if (press != null) press.Pulse = igniteReady ? 1f + Mathf.Sin(t * 4.2f) * 0.035f : 1f;

            // Toast fade.
            float target = t < toastUntil ? 1f : 0f;
            toastGroup.alpha = Mathf.MoveTowards(toastGroup.alpha, target, Time.unscaledDeltaTime * 4f);

            // Coin roll-up.
            if (coinsRollStart >= 0f)
            {
                float u = Mathf.Clamp01((t - coinsRollStart) / 0.8f);
                coinsShown = Mathf.RoundToInt(Mathf.Lerp(coinsRollFrom, coinsTarget, 1f - (1f - u) * (1f - u)));
                coinsLabel.text = coinsShown.ToString();
                if (u >= 1f) coinsRollStart = -1f;
            }

            // Win stars pop in one by one.
            if (winShownAt >= 0f)
            {
                for (int i = 0; i < 3; i++)
                {
                    float start = winShownAt + 0.25f + i * 0.28f;
                    float u = Mathf.Clamp01((t - start) / 0.35f);
                    float s = u <= 0f ? 0f : 1f + Mathf.Sin(u * Mathf.PI) * 0.35f * (1f - u);
                    bool earned = i < winStarCount;
                    winStars[i].color = earned ? UiPalette.Sun : new Color(0.75f, 0.72f, 0.66f, 0.5f);
                    winStars[i].rectTransform.localScale = Vector3.one * (u <= 0f ? 0f : Mathf.Lerp(0f, s, Mathf.Min(1f, u * 3f)));
                    if (earned && u > 0f && starsChimed <= i)
                    {
                        starsChimed = i + 1;
                        var a = ProceduralDominoAudio.Instance;
                        if (a != null) a.Star(i * 2);
                        HapticsService.Light();
                    }
                }
                if (feverBtn.Rect.gameObject.activeSelf && feverBtn.Button.interactable)
                {
                    var fp = feverBtn.Rect.GetComponent<ButtonPress>();
                    if (fp != null) fp.Pulse = 1f + Mathf.Sin(t * 5f) * 0.03f;
                }
            }
        }
    }
}

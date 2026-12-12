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

        public event Action SpeedUpPressed;
        public event Action IgnitePressed, ResetPressed, PlaceBridgePressed, NextPressed, RetryPressed, FeverPressed,
            ShopOpened, SettingsOpened, LevelsOpened, ResetProgressConfirmed, PanelClosed;
        public event Action<int> LevelChosen;
        public event Action<ThemeDefinition> ThemeChosen;
        public event Action ThemesOpened;
        public event Action<DominoSet> SetChosen;
        public event Action<BoardEnvironment> EnvironmentChosen;
        public event Action<bool> SoundToggled, HapticsToggled;
        public event Action LookToggled;

        public Canvas Canvas { get; private set; }
        public bool AnyPanelOpen => openPanel != null;

        private RectTransform safe, overlay, topBar, bottomBar;
        private Text levelLabel, coinsLabel, bridgesLabel, toastLabel, speedHint;
        private GameObject hintAdBadge;
        private bool cascadeMode, hintAvailable = true;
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
            // Five separated elements in a layout group so the level badge and the
            // coin pill can never overlap, whatever the coin count or screen width.
            topBar = UiKit.Rect("TopBar", safe).Anchor(new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0, TopBarHeight));
            var row = topBar.gameObject.AddComponent<HorizontalLayoutGroup>();
            row.childForceExpandWidth = false;
            row.childForceExpandHeight = false;
            row.childControlWidth = true;
            row.childControlHeight = true;
            row.spacing = 12f;
            row.padding = new RectOffset(24, 24, 18, 12);
            row.childAlignment = TextAnchor.MiddleCenter;

            var settings = UiKit.Button("Settings", topBar, null, 0, UiPalette.Sky, UiPalette.Cream, () => SettingsOpened?.Invoke());
            Fixed(settings.Rect, 96, 96);
            var gearImg = UiKit.Image("Gear", settings.Rect, UiKit.Gear, UiPalette.Cream);
            gearImg.rectTransform.Stretch(18, 18, 18, 18);

            var levels = UiKit.Button("Levels", topBar, "LEVELS", 34, UiPalette.Sky, UiPalette.Cream, () => LevelsOpened?.Invoke());
            Fixed(levels.Rect, 172, 92);

            // Centre badge: flexible width, LEVEL N on top and the three stars tucked on its bottom edge.
            var titlePill = UiKit.Image("TitlePill", topBar, UiKit.Rounded, new Color(UiPalette.Cream.r, UiPalette.Cream.g, UiPalette.Cream.b, 0.96f));
            UiKit.Pop(titlePill, 10f);
            var titleLe = Fixed(titlePill.rectTransform, 220, 116);
            titleLe.flexibleWidth = 1f;
            levelLabel = UiKit.Text("Level", titlePill.rectTransform, "LEVEL 1", 44, UiPalette.Ink);
            levelLabel.rectTransform.Anchor(new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -8), new Vector2(-16, 62));
            levelLabel.resizeTextForBestFit = true;
            levelLabel.resizeTextMinSize = 24;
            levelLabel.resizeTextMaxSize = 44;
            var starRow = UiKit.Rect("BestStars", titlePill.rectTransform).Anchor(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 6), new Vector2(150, 40));
            bestStars = new Image[3];
            for (int i = 0; i < 3; i++)
            {
                bestStars[i] = UiKit.Image("Star" + i, starRow, UiKit.Star, UiPalette.Grey);
                StarRim(bestStars[i]);
                bestStars[i].rectTransform.Anchor(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2((i - 1) * 44, 0), new Vector2(38, 38));
            }

            var coins = UiKit.Button("Coins", topBar, null, 0, UiPalette.Cream, UiPalette.Ink, () => ShopOpened?.Invoke());
            Fixed(coins.Rect, 210, 92);
            var coinIcon = UiKit.Image("CoinIcon", coins.Rect, UiKit.Circle, UiPalette.Sun);
            coinIcon.rectTransform.Anchor(new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(14, 0), new Vector2(54, 54));
            var coinInner = UiKit.Image("Inner", coinIcon.rectTransform, UiKit.Circle, new Color(1f, 0.72f, 0.12f));
            coinInner.rectTransform.Stretch(12, 12, 12, 12);
            coinsLabel = UiKit.Text("Amount", coins.Rect, "0", 40, UiPalette.Ink, TextAnchor.MiddleRight);
            coinsLabel.rectTransform.Stretch(74, 20, 8, 8);
            coinsLabel.resizeTextForBestFit = true;
            coinsLabel.resizeTextMinSize = 20;
            coinsLabel.resizeTextMaxSize = 38;

            var shop = UiKit.Button("Shop", topBar, "SHOP", 32, UiPalette.Plum, UiPalette.Cream, () => ShopOpened?.Invoke());
            Fixed(shop.Rect, 140, 92);
        }

        /// <summary>Dark rim around a star so it reads as a chunky sticker.</summary>
        private static void StarRim(Image star)
        {
            var rim = star.gameObject.AddComponent<Outline>();
            rim.effectColor = new Color(0.15f, 0.1f, 0.22f, 0.45f);
            rim.effectDistance = new Vector2(2f, -2f);
            var drop = star.gameObject.AddComponent<Shadow>();
            drop.effectColor = new Color(0.1f, 0.06f, 0.16f, 0.3f);
            drop.effectDistance = new Vector2(0f, -4f);
        }

        private static LayoutElement Fixed(RectTransform rect, float width, float height)
        {
            var le = rect.gameObject.AddComponent<LayoutElement>();
            le.minWidth = width;
            le.preferredWidth = width;
            le.minHeight = height;
            le.preferredHeight = height;
            return le;
        }

        private void BuildBottomBar()
        {
            bottomBar = UiKit.Rect("BottomBar", safe).Anchor(new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(0, BottomBarHeight));
            bottomGroup = bottomBar.gameObject.AddComponent<CanvasGroup>();

            // JOINS placed/total counter, tucked under the dock tray.
            var bridgesPill = UiKit.Image("JoinsPill", bottomBar, UiKit.Rounded, UiPalette.Plum);
            UiKit.Pop(bridgesPill, 8f);
            bridgesPill.rectTransform.Anchor(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 222), new Vector2(300, 56));
            bridgesLabel = UiKit.Text("Joins", bridgesPill.rectTransform, "JOINS 0/0", 32, UiPalette.Cream);
            bridgesLabel.rectTransform.Stretch(10, 10, 4, 4);

            igniteGlow = UiKit.Image("IgniteGlow", bottomBar, UiKit.Glow, new Color(1f, 0.6f, 0.2f, 0.0f));
            igniteGlow.rectTransform.Anchor(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0.5f), new Vector2(0, 110), new Vector2(700, 320));

            // Centre: coral IGNITE with a gold rim; becomes TAP TO SPEED UP during a cascade.
            var rim = UiKit.Image("IgniteRim", bottomBar, UiKit.Rounded, UiPalette.Sun);
            UiKit.Pop(rim, 14f, false);
            rim.rectTransform.Anchor(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0.5f), new Vector2(0, 110), new Vector2(432, 152));
            ignite = UiKit.Button("Ignite", bottomBar, "IGNITE", 66, UiPalette.Coral, Color.white, OnCentrePressed);
            ignite.Rect.Anchor(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0.5f), new Vector2(0, 110), new Vector2(416, 136));
            ignite.Label.resizeTextForBestFit = true;
            ignite.Label.resizeTextMinSize = 26;
            ignite.Label.resizeTextMaxSize = 62;

            resetBtn = UiKit.Button("Reset", bottomBar, "RESET", 42, UiPalette.Sky, UiPalette.Cream, () => ResetPressed?.Invoke());
            resetBtn.Rect.Anchor(new Vector2(0, 0), new Vector2(0, 0), new Vector2(0, 0.5f), new Vector2(28, 110), new Vector2(240, 112));

            bridgeBtn = UiKit.Button("Hint", bottomBar, "HINT", 42, UiPalette.Mint, Color.white, () => PlaceBridgePressed?.Invoke());
            bridgeBtn.Rect.Anchor(new Vector2(1, 0), new Vector2(1, 0), new Vector2(1, 0.5f), new Vector2(-28, 110), new Vector2(240, 112));
            bridgeBtn.Label.rectTransform.Stretch(12, 40, 6, 6);
            hintAdBadge = AdBadge(bridgeBtn.Rect);

            // Legacy speed pill kept as a hidden anchor so SetMode stays simple.
            var hintPill = UiKit.Image("SpeedHint", safe, UiKit.Rounded, new Color(UiPalette.Ink.r, UiPalette.Ink.g, UiPalette.Ink.b, 0.7f));
            hintPill.rectTransform.Anchor(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 60), new Vector2(420, 64));
            speedHint = UiKit.Text("Label", hintPill.rectTransform, "", 30, UiPalette.Cream);
            hintPill.gameObject.SetActive(false);
        }

        private void OnCentrePressed()
        {
            if (cascadeMode)
            {
                SpeedUpPressed?.Invoke();
                ignite.Label.text = "2x SPEED";
            }
            else
            {
                IgnitePressed?.Invoke();
            }
        }

        /// <summary>Free hints show a small HINT count; when they run out the AD badge appears.</summary>
        public void SetHintBadge(bool adRequired) { if (hintAdBadge != null) hintAdBadge.SetActive(adRequired); }

        private static GameObject AdBadge(RectTransform parent)
        {
            var badge = UiKit.Image("AdBadge", parent, UiKit.Rounded, UiPalette.Ink);
            badge.rectTransform.Anchor(new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-10, 0), new Vector2(44, 44));
            var play = UiKit.Text("Play", badge.rectTransform, "AD", 20, UiPalette.Sun);
            play.rectTransform.Stretch();
            return badge.gameObject;
        }

        private void BuildToast()
        {
            var bg = UiKit.Image("Toast", overlay, UiKit.Rounded, new Color(UiPalette.Ink.r, UiPalette.Ink.g, UiPalette.Ink.b, 0.94f));
            UiKit.Pop(bg, 8f, false);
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
            UiKit.Pop(card.GetComponent<Image>(), 18f, false);
            var titleText = UiKit.Text("Title", card, title, 64, UiPalette.Ink);
            titleText.rectTransform.Anchor(new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -36), new Vector2(-60, 90));
            return dim.rectTransform;
        }

        private UiKit.ButtonRefs CloseButton(RectTransform card)
        {
            var b = UiKit.Button("Close", card, "X", 44, UiPalette.Coral, Color.white, () => { HideAll(); PanelClosed?.Invoke(); });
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
                StarRim(winStars[i]);
                float size = i == 1 ? 190 : 150;
                winStars[i].rectTransform.Anchor(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2((i - 1) * 180, i == 1 ? 20 : 0), new Vector2(size, size));
            }
            // [coin] +amount row, sized to its content and centred on the card.
            var coinRow = UiKit.Rect("CoinRow", card).Anchor(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 0.5f), new Vector2(0, -410), new Vector2(0, 80));
            var rowLayout = coinRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            rowLayout.spacing = 16f;
            rowLayout.childAlignment = TextAnchor.MiddleCenter;
            rowLayout.childControlWidth = true;
            rowLayout.childControlHeight = true;
            rowLayout.childForceExpandWidth = false;
            var rowFit = coinRow.gameObject.AddComponent<ContentSizeFitter>();
            rowFit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            var rowCoin = UiKit.Image("Coin", coinRow, UiKit.Circle, UiPalette.Sun);
            Fixed(rowCoin.rectTransform, 64, 64);
            var rowCoinInner = UiKit.Image("Inner", rowCoin.rectTransform, UiKit.Circle, new Color(1f, 0.72f, 0.12f));
            rowCoinInner.rectTransform.Stretch(14, 14, 14, 14);
            winCoins = UiKit.Text("Coins", coinRow, "+0", 60, UiPalette.Coral);
            winCoins.horizontalOverflow = HorizontalWrapMode.Overflow;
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
            // Docked at the bottom over a light dim so the board (and the red fail marker) stays visible.
            panel.GetComponent<Image>().color = new Color(UiPalette.Dim.r, UiPalette.Dim.g, UiPalette.Dim.b, 0.28f);
            card.Anchor(new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0, 70), new Vector2(900, 720));
            failTitle = card.Find("Title").GetComponent<Text>();
            failReason = UiKit.Text("Reason", card, "", 40, UiPalette.Ink, TextAnchor.MiddleCenter, FontStyle.Normal);
            failReason.rectTransform.Anchor(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -150), new Vector2(780, 190));
            failProgress = UiKit.Text("Progress", card, "", 34, UiPalette.Coral);
            failProgress.rectTransform.Anchor(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -350), new Vector2(780, 60));

            var retry = UiKit.Button("Retry", card, "ADJUST & RETRY", 46, UiPalette.Coral, Color.white, () => RetryPressed?.Invoke());
            retry.Rect.Anchor(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 190), new Vector2(620, 124));
            failHintBtn = UiKit.Button("Hint", card, "HINT", 38, UiPalette.Mint, UiPalette.Ink, () => PlaceBridgePressed?.Invoke());
            failHintBtn.Rect.Anchor(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 50), new Vector2(620, 110));
            failHintBtn.Label.rectTransform.Stretch(12, 60, 6, 6);
            AdBadge(failHintBtn.Rect);
            return panel;
        }

        private RectTransform BuildShopPanel()
        {
            var panel = Modal("ShopPanel", "SHOP", 1760, out var card);
            CloseButton(card);
            shopList = UiKit.Rect("List", card).Stretch(40, 40, 140, 30);
            var layout = shopList.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 10;
            layout.childControlHeight = true;
            layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = true;
            return panel;
        }

        private RectTransform BuildSettingsPanel()
        {
            var panel = Modal("SettingsPanel", "SETTINGS", Debug.isDebugBuild ? 1100 : 950, out var card);
            CloseButton(card);
            var sound = UiKit.Button("Sound", card, "SOUND: ON", 44, UiPalette.Sky, UiPalette.Cream, () => SoundToggled?.Invoke(!soundOn));
            sound.Rect.Anchor(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -170), new Vector2(620, 120));
            soundLabel = sound.Label;
            var haptics = UiKit.Button("Haptics", card, "HAPTICS: ON", 44, UiPalette.Sky, UiPalette.Cream, () => HapticsToggled?.Invoke(!hapticsOn));
            haptics.Rect.Anchor(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -320), new Vector2(620, 120));
            hapticsLabel = haptics.Label;
            var themes = UiKit.Button("Themes", card, "THEMES", 44, UiPalette.Plum, UiPalette.Cream, () => ThemesOpened?.Invoke());
            // Only one theme for now, so there is nothing to pick.
            themes.Rect.gameObject.SetActive(!ThemeLibrary.JuicyOnly);
            themes.Rect.Anchor(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -470), new Vector2(620, 120));
            var reset = UiKit.Button("ResetProgress", card, "RESET PROGRESS", 40, UiPalette.Coral, Color.white, OnResetProgressTapped);
            reset.Rect.Anchor(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -620), new Vector2(620, 120));
            resetLabel = reset.Label;
            if (Debug.isDebugBuild)
            {
                // Development builds only: compare the old and new board look.
                bool compact = DominoSpark.Visuals.LookSettings.Compact;
                var look = UiKit.Button("Look", card, compact ? "LOOK: NEW (2 DOMINOES)" : "LOOK: OLD (3 DOMINOES)", 36,
                    UiPalette.Mint, Color.white, () => LookToggled?.Invoke());
                look.Rect.Anchor(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -770), new Vector2(620, 120));
            }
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

            var prev = UiKit.Button("Prev", card, "<", 56, UiPalette.Sky, UiPalette.Cream, () => ChangeLevelsPage(-1));
            prev.Rect.Anchor(new Vector2(0, 0), new Vector2(0, 0), new Vector2(0, 0), new Vector2(50, 50), new Vector2(150, 110));
            var next = UiKit.Button("Next", card, ">", 56, UiPalette.Sky, UiPalette.Cream, () => ChangeLevelsPage(1));
            next.Rect.Anchor(new Vector2(1, 0), new Vector2(1, 0), new Vector2(1, 0), new Vector2(-50, 50), new Vector2(150, 110));
            levelsPageLabel = UiKit.Text("Page", card, "1-20", 40, UiPalette.Ink);
            levelsPageLabel.rectTransform.Anchor(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 50), new Vector2(400, 110));
            if (Debug.isDebugBuild)
            {
                // Development builds only: unlock every level and jump five pages at a time for QA.
                var dev = UiKit.Button("DevUnlock", card, "DEV: ALL", 28, UiPalette.Plum, UiPalette.Cream, () => { devUnlockAll = !devUnlockAll; RefreshLevels(); });
                dev.Rect.Anchor(new Vector2(0, 1), new Vector2(0, 1), new Vector2(0, 1), new Vector2(40, -40), new Vector2(170, 80));
                var jump = UiKit.Button("DevJump", card, ">>", 40, UiPalette.Plum, UiPalette.Cream, () => ChangeLevelsPage(5));
                jump.Rect.Anchor(new Vector2(1, 0), new Vector2(1, 0), new Vector2(1, 0), new Vector2(-220, 50), new Vector2(110, 110));
            }
            return panel;
        }

        // ------------------------------------------------------------------
        // Display API
        // ------------------------------------------------------------------
        private bool devUnlockAll;

        public float TopFraction => ScreenFraction(TopBarHeight);
        public float BottomFraction => ScreenFraction(BottomBarHeight);

        private float ScreenFraction(float refUnits)
        {
            if (Canvas == null || Screen.height <= 0) return 0.1f;
            return refUnits * Canvas.scaleFactor / Screen.height;
        }

        public void SetLevel(int id, int bestStars)
        {
            // Every 10th level is a boss level (more slots, more decoys, bunched slots).
            bool boss = id >= 10 && id % 10 == 0;
            levelLabel.text = boss ? "BOSS " + id : "LEVEL " + id;
            levelLabel.color = boss ? UiPalette.Coral : UiPalette.Ink;
            for (int i = 0; i < 3; i++) this.bestStars[i].color = i < bestStars ? UiPalette.Sun : new Color(0.72f, 0.69f, 0.64f, 0.6f);
        }

        public void SetCoins(int coins, bool animate)
        {
            coinsTarget = coins;
            if (!animate)
            {
                coinsShown = coins;
                coinsLabel.text = coins.ToString("N0");
                coinsRollStart = -1f;
                return;
            }
            coinsRollFrom = coinsShown;
            coinsRollStart = Time.unscaledTime;
        }

        public void SetBridges(int filled, int total)
        {
            bridgesLabel.text = total > 0 ? $"JOINS {filled}/{total}" : "";
            bridgesLabel.transform.parent.gameObject.SetActive(total > 0);
        }

        public void SetIgniteReady(bool ready)
        {
            igniteReady = ready;
            ignite.Background.color = ready || cascadeMode ? UiPalette.Coral : new Color(0.78f, 0.62f, 0.58f, 1f);
        }

        public void SetPlaceBridgeAvailable(bool available)
        {
            hintAvailable = available;
            bridgeBtn.Button.interactable = available && !cascadeMode;
            failHintBtn.Button.interactable = available;
        }

        public void SetMode(HudMode mode)
        {
            cascadeMode = mode == HudMode.Cascade;
            bool visible = mode != HudMode.Result;
            bottomGroup.alpha = visible ? 1f : 0f;
            bottomGroup.interactable = visible;
            bottomGroup.blocksRaycasts = visible;
            resetBtn.Button.interactable = !cascadeMode;
            bridgeBtn.Button.interactable = !cascadeMode && hintAvailable;
            resetBtn.Rect.GetComponent<Image>().color = cascadeMode ? new Color(UiPalette.Sky.r, UiPalette.Sky.g, UiPalette.Sky.b, 0.45f) : UiPalette.Sky;
            if (cascadeMode)
            {
                ignite.Label.text = "TAP TO SPEED UP";
                ignite.Background.color = UiPalette.Coral;
            }
            else
            {
                ignite.Label.text = "IGNITE";
            }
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
            winCoins.text = "+" + coins.ToString("N0");
            winStats.text = stats;
            feverBtn.Rect.gameObject.SetActive(feverOffered);
            feverBtn.Button.interactable = feverOffered;
            feverBtn.Label.text = "2x FEVER COINS";
            for (int i = 0; i < 3; i++) winStars[i].rectTransform.localScale = Vector3.zero;
        }

        public void FeverClaimed(int totalCoins)
        {
            winCoins.text = "+" + totalCoins.ToString("N0") + "  2x FEVER!";
            feverBtn.Button.interactable = false;
            feverBtn.Rect.gameObject.SetActive(false);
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
            Header(shopList, "THEMES");
            string activeTheme = string.IsNullOrEmpty(shopStore.Data.SelectedTheme) ? ThemeLibrary.DefaultId : shopStore.Data.SelectedTheme;
            foreach (var t in ThemeLibrary.All)
            {
                var theme = t;
                bool themeOn = activeTheme == theme.id && shopStore.Data.SelectedSet == DominoSet.IvoryGold.Id &&
                               shopStore.Data.SelectedEnvironment == BoardEnvironment.GoldenTerrace.Id;
                ThemeRow(shopList, theme, themeOn, shopStore.Owns(theme), () => ThemeChosen?.Invoke(theme));
            }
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
            var t = UiKit.Text("Header", list, text, 38, UiPalette.Plum, TextAnchor.LowerLeft);
            var le = t.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = 64;
        }

        /// <summary>A theme with a live mini preview: backdrop, checker tiles, a domino and the accents.</summary>
        private void ThemeRow(Transform list, ThemeDefinition theme, bool selected, bool owned, Action onTap)
        {
            var p = theme.palette;
            var row = UiKit.Image("Theme_" + theme.id, list, UiKit.Rounded, Color.white);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 112;
            var preview = UiKit.Image("Preview", row.rectTransform, UiKit.Rounded, theme.C(p.backgroundTop));
            preview.rectTransform.Anchor(new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(14, 0), new Vector2(200, 88));
            var frame = UiKit.Image("Frame", preview.rectTransform, UiKit.Rounded, theme.C(p.frame));
            frame.rectTransform.Anchor(new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(10, 0), new Vector2(108, 72));
            for (int i = 0; i < 6; i++)
            {
                var tile = UiKit.Image("Tile" + i, frame.rectTransform, null, theme.C(((i + i / 3) & 1) == 0 ? p.tileA : p.tileB));
                tile.rectTransform.Anchor(new Vector2(0, 0), new Vector2(0, 0), new Vector2(0, 0), new Vector2(6 + (i % 3) * 32, 6 + (i / 3) * 30), new Vector2(31, 29));
            }
            var domino = UiKit.Image("Domino", preview.rectTransform, UiKit.Rounded, theme.C(p.dominoBody));
            domino.rectTransform.Anchor(new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-46, 0), new Vector2(30, 64));
            var pip = UiKit.Image("Pip", domino.rectTransform, UiKit.Circle, theme.C(p.dominoPip));
            pip.rectTransform.Anchor(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, 14), new Vector2(12, 12));
            var gem = UiKit.Image("Goal", preview.rectTransform, UiKit.Circle, theme.C(p.goal));
            gem.rectTransform.Anchor(new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-10, 16), new Vector2(24, 24));
            var emit = UiKit.Image("Emitter", preview.rectTransform, UiKit.Circle, theme.C(p.emitterA));
            emit.rectTransform.Anchor(new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-10, -16), new Vector2(24, 24));

            var label = UiKit.Text("Name", row.rectTransform, theme.IsRemote ? theme.name + "\n<size=24>NEW  |  DOWNLOADED</size>" : theme.name, 38, UiPalette.Ink, TextAnchor.MiddleLeft);
            label.rectTransform.Stretch(232, 250, 10, 10);
            string action = selected ? "ACTIVE" : owned ? "USE" : theme.price.ToString("N0");
            var btn = UiKit.Button("Action", row.rectTransform, action, 34, selected ? UiPalette.Grey : owned ? UiPalette.Mint : UiPalette.Sun, UiPalette.Ink, () => onTap());
            btn.Rect.Anchor(new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-16, 0), new Vector2(220, 86));
            btn.Button.interactable = !selected;
        }

        /// <summary>Recolours the whole HUD for a theme, instantly.</summary>
        public void ApplyTheme(ThemeDefinition theme)
        {
            var from = UiPalette.Snapshot();
            UiPalette.Apply(theme);
            UiTheming.Remap(transform, from, UiPalette.Snapshot());
            UiTheming.ApplyStyle(transform, theme != null ? theme.style.pillShape : "rounded",
                theme != null && theme.style.joinLook == "chrome_glass",
                theme != null && theme.style.joinLook == "neon_tube",
                theme != null ? theme.C(theme.palette.joinAccent) : Color.white);
            if (shopPanel != null && shopPanel.gameObject.activeSelf) RefreshShop();
        }

        private void ShopRow(Transform list, string name, Color a, Color b, int price, bool owned, bool selected, Action onTap)
        {
            var row = UiKit.Image("Row", list, UiKit.Rounded, Color.white);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 104;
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
                bool unlocked = level <= shopStore.Data.HighestUnlocked || devUnlockAll;
                int stars = shopStore.StarsFor(level);
                var b = UiKit.Button("L" + level, levelsGrid, unlocked ? level.ToString() : "", 48,
                    unlocked ? (stars > 0 ? UiPalette.Sky : UiPalette.Plum) : new Color(0.8f, 0.77f, 0.72f), UiPalette.Cream,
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
                    if (s < stars) StarRim(st);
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
                coinsLabel.text = coinsShown.ToString("N0");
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

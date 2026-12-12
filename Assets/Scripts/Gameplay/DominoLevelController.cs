// Domino Spark: DominoLevelController. The game loop and the only owner of game
// state: load a level, let the player place bridges, simulate the ignition,
// hand the result to the director, then score, reward and move on. It also
// runs the meta layer (coins, stars, unlocks, themes, settings) and the two
// rewarded-ad placements.

using System;
using DominoSpark.Audio;
using DominoSpark.Meta;
using DominoSpark.Meta.Remote;
using DominoSpark.Simulation;
using DominoSpark.UI;
using DominoSpark.Visuals;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DominoSpark.Gameplay
{
    public enum LevelState { Loading, Building, Cascading, Won, Failed }

    [DisallowMultipleComponent]
    public sealed class DominoLevelController : MonoBehaviour
    {
        public const string LevelResource = "Levels/domino_levels";

        [Header("Scene references (filled in by DominoWorldFactory)")]
        public ProceduralDominoBuilder Builder;
        public BoardGridManager Board;
        public TrayDragController Tray;
        public CascadeDirector Director;
        public CascadeCameraTracker CameraTracker;
        public CascadeFx Fx;
        public ProceduralDominoAudio Sound;
        public Light Sun;
        public Volume PostVolume;
        public DominoHUD Hud;

        [Header("Content")]
        [Tooltip("Optional: overrides Resources/" + LevelResource + ".json")]
        public TextAsset LevelFile;

        public LevelState State { get; private set; } = LevelState.Loading;
        public LevelDefinition Level { get; private set; }
        public LevelCatalog Catalog { get; private set; }
        public ProgressStore Progress { get; private set; }
        public IAdService Ads { get; set; }
        public CascadeResult LastResult { get; private set; }
        public RemoteContentManager Remote { get; private set; }

        private readonly ChainReactionEngine engine = new ChainReactionEngine();
        private int ignitions, adBridges, lastCoins;
        private bool feverUsed, adBusy, ignitePromptShown;

        // ------------------------------------------------------------------
        // Start-up
        // ------------------------------------------------------------------
        private void Awake()
        {
            Application.targetFrameRate = 60;
            PointerInput.ConfigureSingleTouch();
            Progress = ProgressStore.Load();
            if (Ads == null) Ads = new StubAdService(this);
        }

        private void Start()
        {
            if (Builder == null) Builder = GetComponentInChildren<ProceduralDominoBuilder>();
            Builder.EnsureInitialised();
            if (Board.Builder == null) Board.Builder = Builder;
            if (Tray.Board == null) Tray.Board = Board;
            if (Director.Board == null) Director.Board = Board;
            if (Director.Fx == null) Director.Fx = Fx;
            if (Director.CameraTracker == null) Director.CameraTracker = CameraTracker;
            if (Tray.Cam == null && CameraTracker != null) Tray.Cam = CameraTracker.Cam;
            if (CameraTracker != null) CameraTracker.Pitch = LookSettings.CameraPitch;

            var text = LevelFile != null ? LevelFile : Resources.Load<TextAsset>(LevelResource);
            // Development builds only: `-dsshowcase` opens the kit showcase level (Resources/Levels/kit_showcase.json).
            if (Debug.isDebugBuild && System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-dsshowcase") >= 0)
            {
                var showcase = Resources.Load<TextAsset>("Levels/kit_showcase");
                if (showcase != null) { text = showcase; Debug.Log("Domino Spark: kit showcase level"); }
            }
            // Development builds only: `-dsplaytest` opens the playtest pack (Resources/Levels/playtest.json).
            bool playtest = false;
            // The choice sticks (PlayerPrefs) so relaunching from the home screen keeps the pack; -dsnoplaytest clears it.
            var cli = System.Environment.GetCommandLineArgs();
            if (System.Array.IndexOf(cli, "-dsplaytest") >= 0) PlayerPrefs.SetInt("ds_playtest", 1);
            if (System.Array.IndexOf(cli, "-dsnoplaytest") >= 0) PlayerPrefs.SetInt("ds_playtest", 0);
            if (System.Array.IndexOf(cli, "-dslookold") >= 0) LookSettings.Compact = false;
            if (System.Array.IndexOf(cli, "-dslooknew") >= 0) LookSettings.Compact = true;
            if (CameraTracker != null) CameraTracker.Pitch = LookSettings.CameraPitch;
            if (Debug.isDebugBuild && PlayerPrefs.GetInt("ds_playtest", 0) == 1)
            {
                // The compact look plays the tall-board versions of the same three levels.
                var pack = Resources.Load<TextAsset>(LookSettings.Compact ? "Levels/playtest2" : "Levels/playtest");
                if (pack != null) { text = pack; playtest = true; Debug.Log("Domino Spark: playtest pack"); }
            }
            if (text == null)
            {
                Debug.LogError("Domino Spark: level file Resources/" + LevelResource + ".json is missing. Run Tools/generate_domino_levels.py.");
                enabled = false;
                return;
            }
            Catalog = LevelCatalog.Parse(text.text);
            if (!Catalog.RulesMatchEngine(out string mismatch))
                Debug.LogError("Domino Spark: level file was generated with different cascade rules: " + mismatch);

            // Over-the-air content already on disk joins the bundle before the first level loads.
            Remote = RemoteContentManager.Create(transform);
            int remoteLevels = LevelCatalogMerge.Merge(Catalog, Remote.LoadInstalledLevels());
            if (remoteLevels > 0) Debug.Log($"Domino Spark: {remoteLevels} downloaded levels merged (catalogue now {Catalog.Count})");
            Progress.ExtendUnlocks(Catalog.Count);
            Remote.RegisterInstalledThemes();
            Remote.LevelsAdded += OnRemoteLevelsAdded;
            Remote.ThemesChanged += OnRemoteThemesChanged;

            if (Hud == null) Hud = DominoHUD.Create(transform);
            WireHud();
            Tray.PlacementsChanged += UpdateBuildUi;
            Progress.CoinsChanged += c => Hud.SetCoins(c, true);

            HapticsService.Enabled = Progress.Data.HapticsOn;
            if (Sound != null) Sound.Muted = !Progress.Data.SoundOn;
            Hud.SetCoins(Progress.Data.Coins, false);
            int startLevel = playtest ? 1 : Progress.Data.CurrentLevel;
            if (Debug.isDebugBuild) ReadDevArgs(ref startLevel);
            ApplyTheme();
            StartLevel(Mathf.Clamp(startLevel, 1, Catalog.Count));
            Remote.RequestCheck("start");
            if (Debug.isDebugBuild && Array.IndexOf(Environment.GetCommandLineArgs(), "-dsautosolve") >= 0)
                StartCoroutine(DevAutoSolve());
        }

        private void OnRemoteLevelsAdded(System.Collections.Generic.List<LevelDefinition> levels)
        {
            int before = Catalog.Count;
            int added = LevelCatalogMerge.Merge(Catalog, levels);
            if (added == 0) return;
            Progress.ExtendUnlocks(Catalog.Count);
            Debug.Log($"Domino Spark: {added} new levels available ({before + 1}-{Catalog.Count})");
            if (Hud != null) Hud.Toast($"{added} NEW LEVELS!  {before + 1}-{Catalog.Count}", 3f);
        }

        private void OnRemoteThemesChanged(RemoteCheckResult r)
        {
            // A retired or broken active theme falls back to Juicy Toybox via ThemeLibrary.Resolve.
            if (ThemeLibrary.Find(Progress.Data.SelectedTheme) == null)
            {
                Progress.Data.SelectedTheme = ThemeLibrary.DefaultId;
                Progress.Save();
            }
            ApplyTheme();
            Hud.RefreshShop();
            if (r.NewThemes.Count > 0 && Hud != null) Hud.Toast($"NEW THEME: {r.NewThemes[0].Theme.name.ToUpperInvariant()}", 3f);
        }

        // Development builds only: `-dslevel N` and `-dstheme id` (on Android via
        // `am start ... -e unity "-dslevel 96 -dstheme neon_electro_pop"`) jump straight
        // to a level and theme for screenshot verification.
        private void ReadDevArgs(ref int level)
        {
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] == "-dslevel" && int.TryParse(args[i + 1], out int n)) level = n;
                else if (args[i] == "-dstheme") Progress.Data.SelectedTheme = args[i + 1];
            }
        }

        private void WireHud()
        {
            Hud.IgnitePressed += Ignite;
            Hud.ResetPressed += () => { if (State == LevelState.Building) Tray.ReturnAllToTray(); };
            Hud.PlaceBridgePressed += PlaceBridge;
            Hud.RetryPressed += Retry;
            Hud.NextPressed += NextLevel;
            Hud.FeverPressed += ClaimFever;
            Hud.SpeedUpPressed += () => { if (State == LevelState.Cascading) Director.FastForward(); };
            Hud.ShopOpened += () => { if (CanOpenMenu) Hud.ShowShop(Progress); };
            Hud.SettingsOpened += () => { if (CanOpenMenu) Hud.ShowSettings(Progress.Data.SoundOn, Progress.Data.HapticsOn); };
            Hud.LevelsOpened += () => { if (CanOpenMenu) Hud.ShowLevels(Progress, Catalog.Count, Level != null ? Level.Id : 1); };
            Hud.PanelClosed += OnPanelClosed;
            Hud.LevelChosen += id =>
            {
                if (id > Progress.Data.HighestUnlocked && !Debug.isDebugBuild) return;
                Hud.HideAll();
                StartLevel(id);
            };
            Hud.SetChosen += ChooseSet;
            Hud.EnvironmentChosen += ChooseEnvironment;
            Hud.ThemeChosen += ChooseTheme;
            Hud.ThemesOpened += () => Hud.ShowShop(Progress);
            Hud.SoundToggled += on =>
            {
                Progress.Data.SoundOn = on;
                Progress.Save();
                if (Sound != null) Sound.Muted = !on;
                Hud.SetSettings(Progress.Data.SoundOn, Progress.Data.HapticsOn);
            };
            Hud.LookToggled += () =>
            {
                // Development builds: flip old/new board look and reload so everything rebuilds.
                LookSettings.Compact = !LookSettings.Compact;
                UnityEngine.SceneManagement.SceneManager.LoadScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex);
            };
            Hud.HapticsToggled += on =>
            {
                Progress.Data.HapticsOn = on;
                Progress.Save();
                HapticsService.Enabled = on;
                if (on) HapticsService.Medium();
                Hud.SetSettings(Progress.Data.SoundOn, Progress.Data.HapticsOn);
            };
            Hud.ResetProgressConfirmed += () =>
            {
                Progress.ResetAll();
                HapticsService.Enabled = Progress.Data.HapticsOn;
                if (Sound != null) Sound.Muted = !Progress.Data.SoundOn;
                Hud.SetCoins(Progress.Data.Coins, false);
                ApplyTheme();
                Hud.HideAll();
                StartLevel(1);
            };
        }

        private bool CanOpenMenu => State == LevelState.Building || State == LevelState.Won || State == LevelState.Failed;

        private void OnPanelClosed()
        {
            // Closing a menu over a result returns to that result.
            if (State == LevelState.Won || State == LevelState.Failed) ShowResult();
        }

        // ------------------------------------------------------------------
        // Level flow
        // ------------------------------------------------------------------
        public void StartLevel(int id)
        {
            Director.Abort();
            Hud.HideAll();
            State = LevelState.Loading;
            Level = Catalog.Get(id) ?? Catalog.Levels[0];
            Board.Build(Level);
            Tray.Setup(Level);
            Tray.Interactable = true;
            CameraTracker.ShowBuild(Board.WorldBounds, Tray.BoardAndTrayBounds, true);
            if (Fx != null) Fx.ClearAll();

            ignitions = 0;
            adBridges = 0;
            lastCoins = 0;
            feverUsed = false;
            ignitePromptShown = false;
            LastResult = null;
            Progress.Data.CurrentLevel = Level.Id;
            Progress.Save();

            Hud.SetLevel(Level.Id, Progress.StarsFor(Level.Id));
            Hud.SetMode(HudMode.Build);
            State = LevelState.Building;
            if (Remote != null && Catalog.Count - Level.Id <= RemoteLevelConfig.LookaheadLevels) Remote.RequestCheck("near last level");
            UpdateBuildUi();
            ShowIntroToast();
        }

        private void ShowIntroToast()
        {
            string msg = null;
            switch (Level.Id)
            {
                case 1: msg = "Drag the joins from the dock onto the glowing slots, or tap one then tap a slot"; break;
                case 2: msg = "Tap a placed join to rotate it"; break;
                case 6: msg = "T-splits send the wave down two paths at once"; break;
                case 11: msg = "Boosters launch the wave over a chasm"; break;
                case 21: msg = "Switches drop the lasers of their colour. Reach the switch first!"; break;
                case 41: msg = "Firecrackers blast stone and push the wave all four ways"; break;
                case 61: msg = "Race! A firecracker's fuse delays its branch by 3 beats"; break;
                case 31: msg = "THE ELBOW TURN: capacitors hold the wave for 1.2 s, then fire"; break;
                case 35: msg = "TRIPLE BRANCH SPLIT: spring ramps leap three tiles ahead"; break;
                case 42: msg = "CATAPULT CHASM: aim the springs across the gaps"; break;
                case 48: msg = "OVERPASS CROSSROADS: two waves can cross on an overpass"; break;
                case 55: msg = "SYNCHRONIZED FUSE: time the branches with capacitors"; break;
                case 58: msg = "Pulse joins shove the lines on either side"; break;
                case 64: msg = "WARP PORTAL LEAP: portals send the wave to their twin"; break;
                case 72: msg = "COLOR SPECTRUM GATE: prisms colour the wave; coloured goals need a match"; break;
                case 81: msg = "OVERDRIVE BARRIER: overdrive rails smash one cracked stone"; break;
                case 90: msg = "TURNTABLE LOOP-BACK: turntables let a wave pass, turn, then pass again"; break;
                case 102: msg = "GRAND CASCADE MATRIX: everything at once!"; break;
            }
            if (msg != null) Hud.Toast(msg, 4f);
        }

        private void UpdateBuildUi()
        {
            if (Level == null) return;
            int total = Board.SlotCount;
            int filled = Board.FilledCount;
            bool ready = Board.AllSlotsFilled;
            Hud.SetBridges(filled, total);
            Hud.SetIgniteReady(ready && State == LevelState.Building);
            Hud.SetPlaceBridgeAvailable(!adBusy && Ads.IsRewardedReady(AdPlacements.PlaceBridge) && HasUnlockedSolutionStep());
            if (ready && State == LevelState.Building && !ignitePromptShown && Level.Id <= 3)
            {
                ignitePromptShown = true;
                Hud.Toast("All bridges placed. Press IGNITE!", 2.5f);
            }
        }

        private bool HasUnlockedSolutionStep()
        {
            if (Level == null) return false;
            foreach (var step in Level.Solution)
            {
                var occupant = Board.PieceInSlot(step.Slot);
                if (occupant == null || !occupant.Locked) return true;
            }
            return false;
        }

        // Development builds only: `-dsautosolve` places every verified solution piece one by one,
        // then ignites, logging DSDEMO markers so a capture script can screenshot each stage.
        private System.Collections.IEnumerator DevAutoSolve()
        {
            yield return new WaitForSeconds(4f);
            Debug.Log("DSDEMO board_ready");
            yield return new WaitForSeconds(3f);
            while (State == LevelState.Building && Tray.AutoPlaceOne(Level))
            {
                UpdateBuildUi();
                yield return new WaitForSeconds(0.9f);
            }
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-dsautofail") >= 0) Tray.DevBreakOne(Level);
            Debug.Log("DSDEMO placed");
            yield return new WaitForSeconds(4f);
            Debug.Log("DSDEMO ignite");
            Ignite();
            while (State == LevelState.Cascading) yield return null;
            yield return new WaitForSeconds(1.5f);
            Debug.Log("DSDEMO done state=" + State);
        }

        public void Ignite()
        {
            if (State != LevelState.Building || Hud.AnyPanelOpen) return;
            if (!Board.AllSlotsFilled)
            {
                int missing = Board.SlotCount - Board.FilledCount;
                Hud.Toast(missing == 1 ? "Place the last bridge first" : $"Place {missing} more bridges first", 2f);
                if (Sound != null) Sound.Thud();
                HapticsService.Light();
                return;
            }
            ignitions++;
            State = LevelState.Cascading;
            Tray.Interactable = false;
            Hud.SetMode(HudMode.Cascade);
            Hud.SetIgniteReady(false);
            HapticsService.Medium();

            LastResult = engine.Simulate(Board.Board, Board.CurrentPlacements());
            Director.Play(LastResult, OnCascadeDone);
        }

        private void OnCascadeDone(CascadeResult result)
        {
            Hud.SetMode(HudMode.Result);
            if (result.Success)
            {
                State = LevelState.Won;
                int stars = RewardCalculator.Stars(ignitions, adBridges);
                bool first = Progress.RecordClear(Level.Id, stars, Catalog.Count);
                lastCoins = RewardCalculator.Coins(Level, stars, first);
                Progress.AddCoins(lastCoins);
                if (Sound != null) Sound.Coin();
                Hud.SetLevel(Level.Id, Progress.StarsFor(Level.Id));
                CameraTracker.ShowBoard();
            }
            else
            {
                State = LevelState.Failed;
            }
            ShowResult();
        }

        private void ShowResult()
        {
            var r = LastResult;
            if (r == null) return;
            if (State == LevelState.Won)
            {
                int stars = RewardCalculator.Stars(ignitions, adBridges);
                bool feverOffer = RewardCalculator.FeverEligible(Level) && !feverUsed && Ads.IsRewardedReady(AdPlacements.FeverMultiplier);
                string stats = $"{r.Targets} pieces  |  {Level.Branches} branch{(Level.Branches == 1 ? "" : "es")}  |  {Level.Gates.Length} gate{(Level.Gates.Length == 1 ? "" : "s")}";
                Hud.ShowWin(stars, feverUsed ? lastCoins * 2 : lastCoins, feverOffer, stats);
                if (feverUsed) Hud.FeverClaimed(lastCoins * 2);
            }
            else if (State == LevelState.Failed)
            {
                int pct = r.Targets == 0 ? 0 : Mathf.FloorToInt(100f * r.Cleared / r.Targets);
                Hud.ShowFail(FailTitle(pct), FailReason(r), $"{r.Cleared}/{r.Targets} toppled ({pct}%)");
                Hud.SetPlaceBridgeAvailable(!adBusy && Ads.IsRewardedReady(AdPlacements.PlaceBridge) && HasUnlockedSolutionStep());
            }
        }

        private static string FailTitle(int pct) => pct >= 80 ? "SO CLOSE!" : pct >= 40 ? "NEARLY THERE" : "CHAIN BROKEN";

        private string FailReason(CascadeResult r)
        {
            var tiles = r.EffectiveTiles ?? Level.Board.Tiles;
            switch (r.Reason)
            {
                case FailureReason.GateBlocked:
                {
                    int color = r.FailCell >= 0 ? tiles[r.FailCell].Color : 0;
                    string name = GatePalette.Names[Mathf.Clamp(color, 0, GatePalette.Names.Length - 1)].ToUpperInvariant();
                    return $"A {name} laser gate was still closed. The wave must reach the {name} switch first!";
                }
                case FailureReason.DeadEnd:
                    return "The wave hit a domino from a side it can't topple. Try rotating a bridge.";
                case FailureReason.StoneBlocked:
                    return "Heavy stone stopped the wave. Only a firecracker blast can clear it.";
                case FailureReason.Fizzled:
                    return "The wave ran off into empty space. Check where each bridge points.";
                case FailureReason.TickLimit:
                    return "The cascade ran out of time.";
                default:
                    return "Some pieces were never reached. Every domino and crystal must fall in one cascade.";
            }
        }

        public void Retry()
        {
            if (State != LevelState.Failed && State != LevelState.Won) return;
            Hud.HideAll();
            Director.Abort();
            Board.ResetVisuals();
            if (Fx != null) Fx.ClearAll();
            State = LevelState.Building;
            Tray.Interactable = true;
            Hud.SetMode(HudMode.Build);
            CameraTracker.ShowBuild(Board.WorldBounds, Tray.BoardAndTrayBounds, false);
            UpdateBuildUi();
        }

        public void NextLevel()
        {
            if (State != LevelState.Won) return;
            int next = Level.Id >= Catalog.Count ? 1 : Level.Id + 1;
            StartLevel(next);
        }

        // ------------------------------------------------------------------
        // Rewarded ads
        // ------------------------------------------------------------------
        public void PlaceBridge()
        {
            if (adBusy) return;
            if (State == LevelState.Failed) Retry();
            if (State != LevelState.Building) return;
            if (!HasUnlockedSolutionStep())
            {
                Hud.Toast("Every bridge is already locked in", 2f);
                return;
            }
            adBusy = true;
            UpdateBuildUi();
            Tray.Interactable = false;
            Ads.ShowRewarded(AdPlacements.PlaceBridge, outcome =>
            {
                adBusy = false;
                if (State == LevelState.Building) Tray.Interactable = true;
                if (outcome == AdOutcome.Rewarded && State == LevelState.Building && Tray.AutoPlaceOne(Level))
                {
                    adBridges++;
                    Hud.Toast("Bridge locked into its verified slot", 2f);
                }
                else if (outcome == AdOutcome.NotAvailable)
                {
                    Hud.Toast("No video available right now", 2f);
                }
                UpdateBuildUi();
            });
        }

        public void ClaimFever()
        {
            if (State != LevelState.Won || feverUsed || adBusy || !RewardCalculator.FeverEligible(Level)) return;
            adBusy = true;
            Ads.ShowRewarded(AdPlacements.FeverMultiplier, outcome =>
            {
                adBusy = false;
                if (outcome != AdOutcome.Rewarded || feverUsed || State != LevelState.Won) return;
                feverUsed = true;
                Progress.AddCoins(RewardCalculator.FeverBonus(lastCoins));
                if (Sound != null) Sound.Coin();
                HapticsService.Medium();
                Hud.FeverClaimed(lastCoins * 2);
            });
        }

        // ------------------------------------------------------------------
        // Meta: themes
        // ------------------------------------------------------------------
        private void ChooseSet(DominoSet set)
        {
            if (!Progress.Owns(set))
            {
                if (!Progress.TryBuy(set))
                {
                    Hud.Toast($"You need {set.Price - Progress.Data.Coins:N0} more coins", 2f);
                    if (Sound != null) Sound.Thud();
                    return;
                }
                Hud.Toast($"Unlocked {set.Name}!", 2f);
                if (Sound != null) Sound.Coin();
            }
            Progress.Data.SelectedSet = set.Id;
            Progress.Save();
            ApplyTheme();
            Hud.RefreshShop();
        }

        private void ChooseEnvironment(BoardEnvironment env)
        {
            if (!Progress.Owns(env))
            {
                if (!Progress.TryBuy(env))
                {
                    Hud.Toast($"You need {env.Price - Progress.Data.Coins:N0} more coins", 2f);
                    if (Sound != null) Sound.Thud();
                    return;
                }
                Hud.Toast($"Unlocked {env.Name}!", 2f);
                if (Sound != null) Sound.Coin();
            }
            Progress.Data.SelectedEnvironment = env.Id;
            Progress.Save();
            ApplyTheme();
            Hud.RefreshShop();
        }

        /// <summary>Picks a theme from the THEMES picker: free themes switch instantly, paid ones are bought with coins.</summary>
        public void ChooseTheme(ThemeDefinition theme)
        {
            if (theme == null) return;
            if (!Progress.Owns(theme))
            {
                if (!Progress.TryBuy(theme))
                {
                    Hud.Toast($"You need {theme.price - Progress.Data.Coins:N0} more coins", 2f);
                    if (Sound != null) Sound.Thud();
                    return;
                }
                Hud.Toast($"Unlocked {theme.name}!", 2f);
                if (Sound != null) Sound.Coin();
            }
            Progress.Data.SelectedTheme = theme.id;
            // The theme supplies its own dominoes and board; shop skins can still override afterwards.
            Progress.Data.SelectedSet = DominoSet.IvoryGold.Id;
            Progress.Data.SelectedEnvironment = BoardEnvironment.GoldenTerrace.Id;
            Progress.Save();
            ApplyTheme();
            // Tile and join materials are chosen when the board is built, so rebuild it.
            if (State == LevelState.Building && Level != null)
            {
                StartLevel(Level.Id);
                Hud.ShowShop(Progress);
            }
            Hud.RefreshShop();
        }

        public void ApplyTheme()
        {
            var theme = ThemeLibrary.Resolve(Progress.Data.SelectedTheme);
            // Default ("ivory_gold"/"golden_terrace") selections mean "use the theme's own look".
            var set = Progress.Data.SelectedSet == DominoSet.IvoryGold.Id ? theme.ToDominoSet() : DominoSet.Find(Progress.Data.SelectedSet);
            var env = Progress.Data.SelectedEnvironment == BoardEnvironment.GoldenTerrace.Id ? theme.ToEnvironment() : BoardEnvironment.Find(Progress.Data.SelectedEnvironment);
            Builder.ApplyTheme(set, env, theme);
            Hud.ApplyTheme(theme);
            ThemeLibrary.SetActive(theme);
            if (CameraTracker != null)
            {
                CameraTracker.Cam.clearFlags = CameraClearFlags.SolidColor;
                CameraTracker.Cam.backgroundColor = env.Background;
            }
            if (Sun != null)
            {
                Sun.color = env.Sun;
                Sun.intensity = env.SunIntensity;
                Sun.transform.rotation = Quaternion.Euler(env.SunEuler);
            }
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = env.AmbientSky;
            RenderSettings.ambientEquatorColor = env.AmbientEquator;
            RenderSettings.ambientGroundColor = env.AmbientGround;
            if (PostVolume != null && PostVolume.profile != null && PostVolume.profile.TryGet(out Bloom bloom))
            {
                bloom.intensity.overrideState = true;
                bloom.intensity.value = env.Bloom;
                bloom.threshold.overrideState = true;
                bloom.threshold.value = theme.post.bloomThreshold;
            }
            if (PostVolume != null && PostVolume.profile != null && PostVolume.profile.TryGet(out Vignette vignette))
            {
                vignette.intensity.overrideState = true;
                vignette.intensity.value = theme.post.vignette;
            }
            if (PostVolume != null && PostVolume.profile != null && PostVolume.profile.TryGet(out ColorAdjustments grade))
            {
                grade.saturation.overrideState = true;
                grade.saturation.value = theme.post.saturation;
                grade.contrast.overrideState = true;
                grade.contrast.value = theme.post.contrast;
            }
        }

        // ------------------------------------------------------------------
        // Per-frame
        // ------------------------------------------------------------------
        private void Update()
        {
            if (Hud == null || CameraTracker == null) return;
            CameraTracker.TopUiFraction = Hud.TopFraction + 0.01f;
            CameraTracker.BottomUiFraction = Hud.BottomFraction + 0.01f;

            if (State == LevelState.Cascading && Director.IsPlaying)
            {
                var input = PointerInput.Read();
                if (input.Down && !PointerOverUi(input.Position)) Director.FastForward();
            }

            if (PointerInput.BackPressed() && Hud.AnyPanelOpen && (State == LevelState.Building || State == LevelState.Won || State == LevelState.Failed))
            {
                Hud.HideAll();
                OnPanelClosed();
            }
        }

        private static bool PointerOverUi(Vector2 pos)
        {
            var es = EventSystem.current;
            if (es == null) return false;
            var data = new PointerEventData(es) { position = pos };
            var hits = new System.Collections.Generic.List<RaycastResult>();
            es.RaycastAll(data, hits);
            return hits.Count > 0;
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused && Progress != null) Progress.Save();
        }
    }
}

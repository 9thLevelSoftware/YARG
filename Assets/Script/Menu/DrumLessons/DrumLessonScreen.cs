using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Chart;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Input;
using YARG.Localization;
using YARG.Menu.DrumChartEditing;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Player;
using YARG.Settings;
using YARG.Song;

namespace YARG.Menu.DrumLessons
{
    /// <summary>
    /// Lessons on drum technique: shows an exercise as sheet music, plays it, and listens to the player play it.
    /// </summary>
    public class DrumLessonScreen : DrumOverlay
    {
        private enum State
        {
            Idle,
            Loading,
            /// <summary>The game plays the exercise.</summary>
            Listening,
            /// <summary>The player plays the exercise.</summary>
            Playing,
            /// <summary>The result is there, but the player may still be hitting the drums.</summary>
            Ending,
        }

        private class Row
        {
            public DrumExercise Exercise;
            public RectTransform Transform;
            public Image Background;
            public TextMeshProUGUI Name;
            public TextMeshProUGUI Tempo;
        }

        private const string LOCALIZATION_KEY = "Menu.DrumLessons";

        private const float ROW_HEIGHT = 40f;
        private const float ROW_GAP = 4f;
        private const float SCROLL_SPEED = 60f;

        // Every hit is shown on a scale from this much too early to this much too late
        private const double TIMING_RANGE = 0.13;
        private const int MAX_TIMING_DOTS = 100;

        // How long to wait for late hits, and then until the pads work as menu buttons again
        private const double END_WAIT = 0.25;
        private const float MENU_WAIT = 1.2f;

        // The audio's position is only known roughly at any one time, so many of them are averaged. If one is further
        // off than this, the audio was held up.
        private const double MAX_CLOCK_ERROR = 0.06;
        private const double CLOCK_START = 0.1;

        // Long before an exercise, when the sticks only wait
        private const double WAIT_TIME = -10;
        private const int MAX_CLOCK_SAMPLES = 1000;

        private static readonly Color OnTimeColor = new(0.1f, 0.65f, 0.3f, 1f);
        private static readonly Color EarlyColor = new(0.2f, 0.5f, 0.95f, 1f);
        private static readonly Color LateColor = new(0.95f, 0.55f, 0f, 1f);
        private static readonly Color MissedColor = new(0.85f, 0.15f, 0.15f, 1f);
        private static readonly Color LearnedColor = new(0.4f, 0.9f, 0.55f, 1f);
        private static readonly Color StripColor = new(0.03f, 0.035f, 0.06f, 1f);

        private readonly List<Row> _rows = new();
        private readonly Dictionary<DrumLessonUnit, TextMeshProUGUI> _unitLabels = new();
        private readonly List<Image> _dots = new();
        private readonly Dictionary<(uint Tick, FourLaneDrumPad Pad), Image> _noteDots = new();
        private readonly Dictionary<(uint Tick, FourLaneDrumPad Pad), Color> _noteColors = new();
        private readonly int[] _roundRobin = new int[(int) DrumsAction.Kick + 1];

        private RectTransform _viewport;
        private RectTransform _list;
        private TextMeshProUGUI _title;
        private TextMeshProUGUI _text;
        private TextMeshProUGUI _headline;
        private TextMeshProUGUI _feedback;
        private TextMeshProUGUI _tempoLabel;
        private TextMeshProUGUI _playLabel;
        private TextMeshProUGUI _listenLabel;
        private RectTransform _strip;
        private DrumSheetView _sheet;
        private DrumKitView _kit;

        private NavigationScheme _navigationScheme;
        private YargPlayer _player;
        private DrumLessonProgress _progress;
        private bool _canSave;

        private DrumExercise _exercise;
        private DrumExerciseGrader _grader;
        private StemMixer _mixer;
        private State _state;
        // What was started last: listening or playing
        private State _requestedState;
        // The tempo of what is playing
        private int _tempo;
        private int _session;
        private int _dotCount;
        private float _menuTime;

        // The input time at which the audio was at its start
        private double _clock;
        private int _clockSamples;

        private Guid ProfileId => _player?.Profile.Id ?? Guid.Empty;

        /// <summary>How much later than the game plays something the player hears it.</summary>
        private static double AudioDelay
        {
            get
            {
                int delay = SettingsManager.Settings.AudioCalibration.Value;
                if (SettingsManager.Settings.AccountForHardwareLatency.Value)
                {
                    delay += GlobalAudioHandler.PlaybackLatency;
                }

                return delay / 1000.0;
            }
        }

        public static DrumLessonScreen Create(Transform parent, TMP_FontAsset font)
        {
            var screen = Create<DrumLessonScreen>("Drum Lessons", parent, font);
            screen.Build();
            return screen;
        }

        public void Open()
        {
            _player = PlayerContainer.Players.FirstOrDefault(i => i.DeviceInfo is not null && !i.Profile.IsBot &&
                i.Profile.GameMode is GameMode.FourLaneDrums or GameMode.FiveLaneDrums or GameMode.EliteDrums);
            _canSave = DrumLessonProgressContainer.TryLoad(ProfileId, out _progress);
            if (!_canSave)
            {
                ToastManager.ToastError(Localize.Key(LOCALIZATION_KEY, "Damaged"));
            }

            if (_player is not null)
            {
                _player.DeviceInfo.ActivateGameplayBindings();
                _player.DeviceInfo.SubscribeToGameplayInputs(OnInput);
            }

            _kit.SetColors((_player?.ColorProfile ?? ColorProfile.Default).FourLaneDrums);
            Show();
            Navigator.Instance.PushScheme(_navigationScheme = CreateMenuScheme()).Forget();

            // The layout is needed to scroll to the exercise
            Canvas.ForceUpdateCanvases();
            Select(_progress.GetNext(DateTime.UtcNow));
        }

        public void Close()
        {
            gameObject.SetActive(false);
        }

        private void OnDisable()
        {
            if (_progress is null)
            {
                return;
            }

            StopAudio();
            _state = State.Idle;
            SetLabels(State.Idle);
            _player?.DeviceInfo?.UnsubscribeFromGameplayInputs(OnInput);
            _player = null;
            _progress = null;
            if (Navigator.Instance != null)
            {
                Navigator.Instance.RemoveScheme(_navigationScheme);
            }
        }

        private NavigationScheme CreateMenuScheme() => new(new()
        {
            new NavigationScheme.Entry(MenuAction.Green, "Menu.DrumLessons.Play", Play),
            new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", Close),
            new NavigationScheme.Entry(MenuAction.Yellow, "Menu.DrumLessons.Listen", Listen),
            new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Previous", () => SelectOther(-1)),
            new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Next", () => SelectOther(1)),
            new NavigationScheme.Entry(MenuAction.Left, "Menu.DrumLessons.Slower", () => ChangeTempo(-1)),
            new NavigationScheme.Entry(MenuAction.Right, "Menu.DrumLessons.Faster", () => ChangeTempo(1)),
        }, false);

        private void SetScheme(NavigationScheme scheme)
        {
            Navigator.Instance.ReplaceScheme(_navigationScheme, scheme);
            _navigationScheme = scheme;
        }

        #region Choosing an exercise
        private void Select(DrumExercise exercise)
        {
            if (_state is not (State.Idle or State.Ending))
            {
                Stop();
            }

            _exercise = exercise;
            _title.text = GetName(exercise);
            _text.text = Localize.Key(LOCALIZATION_KEY, "Exercise", exercise.Id, "Text");
            _headline.text = Localize.Key(LOCALIZATION_KEY, _player is null ? "NoDrums"
                : _progress.IsReviewDue(exercise, DateTime.UtcNow) ? "Review" : "Ready");
            _headline.color = Color.white;
            _feedback.text = Localize.Key(LOCALIZATION_KEY, _player is null ? "NoDrumsHint" : "ReadyHint");

            _sheet.SetChart(exercise.CreateChart(exercise.StartTempo), exercise.CreateSyncTrack(exercise.StartTempo),
                exercise.TickEnd - 1, exercise.GetStickings());
            _sheet.ClearMarks();
            _sheet.Render(0);
            _kit.SetExercise(exercise);
            _kit.SetTempo(exercise, exercise.StartTempo);
            _kit.Render(WAIT_TIME);
            ClearDots();
            RefreshProgress();
            ScrollToSelected();
        }

        private void SelectOther(int offset)
        {
            var exercises = DrumLessonPlan.Exercises;
            int index = exercises.TakeWhile(i => i != _exercise).Count();
            Select(exercises[Mathf.Clamp(index + offset, 0, exercises.Count - 1)]);
        }

        private void ChangeTempo(int steps)
        {
            if (_state is State.Idle or State.Ending)
            {
                _progress.ChangeTempo(_exercise, steps);
                RefreshProgress();
            }
        }

        private void RefreshProgress()
        {
            foreach (var row in _rows)
            {
                bool isLearned = _progress.IsLearned(row.Exercise);
                int best = _progress.Exercises.TryGetValue(row.Exercise.Id, out var progress) ? progress.BestTempo : 0;
                row.Background.color = row.Exercise == _exercise ? SelectedColor : ButtonColor;
                row.Name.color = row.Tempo.color = isLearned && row.Exercise != _exercise ? LearnedColor : Color.white;
                row.Tempo.text = _progress.IsReviewDue(row.Exercise, DateTime.UtcNow)
                    ? Localize.Key(LOCALIZATION_KEY, "ReviewTag")
                    : $"{best}/{row.Exercise.GoalTempo}";
            }

            foreach (var (unit, label) in _unitLabels)
            {
                label.text = Localize.KeyFormat((LOCALIZATION_KEY, "UnitProgress"),
                    Localize.Key(LOCALIZATION_KEY, "Unit", unit.Id),
                    unit.Exercises.Count(_progress.IsLearned), unit.Exercises.Count);
            }

            _tempoLabel.text = Localize.KeyFormat((LOCALIZATION_KEY, "Tempo"), _progress.Get(_exercise).Tempo, _exercise.GoalTempo);
        }

        private void ScrollToSelected()
        {
            var row = _rows.Find(i => i.Exercise == _exercise).Transform;
            float height = _viewport.rect.height;
            float top = -row.anchoredPosition.y;
            float position = Mathf.Clamp(_list.anchoredPosition.y, top + ROW_HEIGHT * 2 - height, top - ROW_HEIGHT * 2);
            _list.anchoredPosition = new Vector2(0f, Mathf.Clamp(position, 0f, Mathf.Max(0f, _list.rect.height - height)));
        }

        private static string GetName(DrumExercise exercise)
        {
            return Localize.Key(LOCALIZATION_KEY, "Exercise", exercise.Id, "Name");
        }
        #endregion

        #region Playing
        private void Play()
        {
            if (_player is null)
            {
                ToastManager.ToastWarning(Localize.Key(LOCALIZATION_KEY, "NoDrums"));
                return;
            }

            StartAudio(State.Playing).Forget();
        }

        private void Listen()
        {
            StartAudio(State.Listening).Forget();
        }

        private async UniTaskVoid StartAudio(State state)
        {
            // The button of what is going on stops it, and the other one switches over
            bool isRunning = _state is State.Loading or State.Listening or State.Playing;
            if (isRunning && _requestedState == state)
            {
                Stop();
                return;
            }

            StopAudio();
            _state = State.Loading;
            _requestedState = state;
            int session = _session;
            var exercise = _exercise;
            int tempo = _progress.Get(exercise).Tempo;

            // From here on, hitting a pad must not press a menu button
            SetScheme(new NavigationScheme(new(), false));
            SetLabels(state);

            StemMixer mixer = null;
            try
            {
                await UniTask.RunOnThreadPool(() =>
                {
                    var wav = DrumExerciseAudio.CreateWav(exercise, tempo, hasDrums: state == State.Listening);
                    mixer = GlobalAudioHandler.LoadCustomFile("Drum Lesson", new MemoryStream(wav), 1f, 1.0);
                });
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Failed to load a drum lesson");
            }

            if (session != _session)
            {
                mixer?.Dispose();
                return;
            }

            if (mixer is null)
            {
                ToastManager.ToastError(Localize.Key(LOCALIZATION_KEY, "AudioFailed"));
                Stop();
                return;
            }

            _tempo = tempo;
            _grader = new DrumExerciseGrader(exercise, tempo);
            _kit.SetTempo(exercise, tempo);
            _clockSamples = 0;
            _sheet.ClearMarks();
            ClearDots();
            _headline.color = Color.white;
            _headline.text = string.Empty;
            _feedback.text = Localize.Key(LOCALIZATION_KEY, state == State.Playing ? "PlayHint" : "ListenHint");
            _mixer = mixer;
            _mixer.Play();
            _state = state;
        }

        /// <summary>
        /// Stops playing without a result.
        /// </summary>
        private void Stop()
        {
            StopAudio();
            _state = State.Idle;
            SetLabels(State.Idle);
            SetScheme(CreateMenuScheme());
            _headline.text = string.Empty;
            _feedback.text = Localize.Key(LOCALIZATION_KEY, _player is null ? "NoDrumsHint" : "ReadyHint");
        }

        private void StopAudio()
        {
            _session++;
            _mixer?.Dispose();
            _mixer = null;
        }

        private void SetLabels(State state)
        {
            _playLabel.text = Localize.Key(LOCALIZATION_KEY, state == State.Playing ? "Stop" : "Play");
            _listenLabel.text = Localize.Key(LOCALIZATION_KEY, state == State.Listening ? "Stop" : "Listen");
        }

        private void Update()
        {
            if (_progress is null || _exercise is null)
            {
                return;
            }

            if (_state == State.Ending && Time.unscaledTime >= _menuTime)
            {
                _state = State.Idle;
                SetScheme(CreateMenuScheme());
            }

            // While no menu buttons work, Escape has to be handled here
            bool isEscapePressed = Keyboard.current?.escapeKey.wasPressedThisFrame ?? false;
            if (isEscapePressed && _state == State.Ending)
            {
                Close();
                return;
            }

            if (isEscapePressed && _state is (State.Loading or State.Listening or State.Playing))
            {
                Stop();
                return;
            }

            bool isRunning = _state is State.Listening or State.Playing;
            _sheet.ShowCursor(isRunning);
            if (!isRunning)
            {
                _sheet.Render(0);
                _kit.Render(WAIT_TIME);
                return;
            }

            UpdateClock();
            if (_clockSamples == 0)
            {
                return;
            }

            double time = GetExerciseTime(InputManager.CurrentInputTime);
            double tick = _exercise.GetTick(time, _tempo);
            _sheet.Render(Math.Clamp(tick, 0, _exercise.TickEnd - 1));
            _kit.Render(time);

            if (time < 0)
            {
                // Counts the beats of the measure, like a drummer would
                int beats = (int) (_exercise.MeasureTicks / _exercise.BeatTicks);
                int beat = Mathf.FloorToInt((float) (tick / _exercise.BeatTicks));
                _headline.text = beat < -DrumExerciseAudio.GetCountInBeats(_exercise)
                    ? string.Empty
                    : ((beat % beats + beats) % beats + 1).ToString();
            }
            else
            {
                _headline.text = string.Empty;
                if (_state == State.Playing)
                {
                    _feedback.text = Localize.Key(LOCALIZATION_KEY, "Legend");
                }
            }

            if (_state == State.Playing)
            {
                foreach (uint missed in _grader.GetMissed(time))
                {
                    _sheet.SetMark(missed, MissedColor);
                }
            }

            if (time > _exercise.GetTime(_exercise.TickEnd, _tempo) + END_WAIT)
            {
                if (_state == State.Playing)
                {
                    Finish();
                }
                else
                {
                    Stop();
                }
            }
        }

        /// <summary>
        /// Finds how the time of inputs relates to the position of the audio.
        /// </summary>
        private void UpdateClock()
        {
            double position = _mixer.GetPosition();
            double sample = InputManager.CurrentInputTime - position;
            if (position < CLOCK_START)
            {
                return;
            }

            if (_clockSamples > 0 && Math.Abs(sample - _clock) > MAX_CLOCK_ERROR)
            {
                _clockSamples = 0;
            }

            _clockSamples = Math.Min(_clockSamples + 1, MAX_CLOCK_SAMPLES);
            _clock = _clockSamples == 1 ? sample : _clock + (sample - _clock) / _clockSamples;
        }

        /// <summary>When an input was for the player, in seconds from the first note of the exercise.</summary>
        private double GetExerciseTime(double inputTime)
        {
            return inputTime - _clock - AudioDelay - DrumExerciseAudio.GetCountInTime(_exercise, _tempo);
        }

        private void OnInput(ref GameInput input)
        {
            if (input.Axis <= 0f || GetAction(input) is not { } action || GetPad(action) is not { } pad)
            {
                return;
            }

            if (SettingsManager.Settings.AlwaysOnDrumSFX.Value)
            {
                PlaySound(action, input.Axis);
            }

            if (_state != State.Playing || _clockSamples == 0)
            {
                return;
            }

            double time = GetExerciseTime(input.Time) - _player.Profile.InputCalibrationSeconds;
            var judgement = _grader.AddHit(time, pad, input.Axis, out var tick);
            if (tick is { } hitTick)
            {
                var color = judgement switch
                {
                    DrumHitJudgement.Early => EarlyColor,
                    DrumHitJudgement.Late  => LateColor,
                    _                      => OnTimeColor,
                };
                var note = (hitTick, _exercise.IsForAnyPad ? FourLaneDrumPad.RedDrum : pad);
                SetDot(note, time - _exercise.GetTime(hitTick, _tempo), color);

                // Notes at the same time share a mark, which shows the worst of them
                _noteColors[note] = color;
                foreach (var (other, otherColor) in _noteColors)
                {
                    if (other.Tick == hitTick && otherColor != OnTimeColor)
                    {
                        color = otherColor;
                    }
                }

                _sheet.SetMark(hitTick, color);
            }
        }

        private DrumsAction? GetAction(GameInput input)
        {
            if (_player.Profile.GameMode != GameMode.EliteDrums)
            {
                var action = input.GetAction<DrumsAction>();
                return action <= DrumsAction.Kick ? action : null;
            }

            // These kits send every hit once for each way to play it
            return input.GetAction<EliteDrumsAction>() switch
            {
                EliteDrumsAction.Kick                 => DrumsAction.Kick,
                EliteDrumsAction.FourLaneRedDrum      => DrumsAction.RedDrum,
                EliteDrumsAction.FourLaneYellowDrum   => DrumsAction.YellowDrum,
                EliteDrumsAction.FourLaneBlueDrum     => DrumsAction.BlueDrum,
                EliteDrumsAction.FourLaneGreenDrum    => DrumsAction.GreenDrum,
                EliteDrumsAction.FourLaneYellowCymbal => DrumsAction.YellowCymbal,
                EliteDrumsAction.FourLaneBlueCymbal   => DrumsAction.BlueCymbal,
                EliteDrumsAction.FourLaneGreenCymbal  => DrumsAction.GreenCymbal,
                _                                     => null,
            };
        }

        private static FourLaneDrumPad? GetPad(DrumsAction action) => action switch
        {
            DrumsAction.Kick         => FourLaneDrumPad.Kick,
            DrumsAction.RedDrum      => FourLaneDrumPad.RedDrum,
            DrumsAction.YellowDrum   => FourLaneDrumPad.YellowDrum,
            DrumsAction.BlueDrum     => FourLaneDrumPad.BlueDrum,
            DrumsAction.GreenDrum    => FourLaneDrumPad.GreenDrum,
            DrumsAction.YellowCymbal => FourLaneDrumPad.YellowCymbal,
            DrumsAction.BlueCymbal   => FourLaneDrumPad.BlueCymbal,
            DrumsAction.GreenCymbal  => FourLaneDrumPad.GreenCymbal,
            _                        => null,
        };

        private void PlaySound(DrumsAction action, float velocity)
        {
            // The same sounds as during songs: one set for each strength, with a few to take turns between for each pad
            const float SOFT = 0.35f;
            const float MEDIUM = 0.7f;
            var first = velocity > MEDIUM ? DrumSfxSample.Vel2Pad0Smp0
                : velocity > SOFT ? DrumSfxSample.Vel1Pad0Smp0
                : DrumSfxSample.Vel0Pad0Smp0;
            int pad = (int) action;
            var sample = (DrumSfxSample) ((int) first + pad * DrumSampleChannel.ROUND_ROBIN_MAX_INDEX + _roundRobin[pad]);
            GlobalAudioHandler.PlayDrumSoundEffect(sample, velocity);
            _roundRobin[pad] = (_roundRobin[pad] + 1) % DrumSampleChannel.ROUND_ROBIN_MAX_INDEX;
        }
        #endregion

        #region Result
        private void Finish()
        {
            StopAudio();
            _state = State.Ending;
            _menuTime = Time.unscaledTime + MENU_WAIT;
            SetLabels(State.Idle);

            var result = _grader.GetResult();
            string advice = result is { Advice: DrumLessonAdvice.WeakPad, WeakestPad: { } weakPad }
                ? Localize.KeyFormat((LOCALIZATION_KEY, "Advice", result.Advice), Localize.Key(LOCALIZATION_KEY, "Pad", weakPad))
                : Localize.Key(LOCALIZATION_KEY, "Advice", result.Advice);
            if (result.Advice == DrumLessonAdvice.NothingPlayed)
            {
                _headline.text = Localize.Key(LOCALIZATION_KEY, "NothingPlayed");
                _feedback.text = advice;
                return;
            }

            var step = _progress.AddAttempt(_exercise, result.IsPassed, DateTime.UtcNow);
            if (_canSave && !DrumLessonProgressContainer.Save(ProfileId, _progress))
            {
                ToastManager.ToastError(Localize.Key(LOCALIZATION_KEY, "SaveFailed"));
            }

            int tempo = _progress.Get(_exercise).Tempo;
            _headline.color = result.IsPassed ? LearnedColor : Color.white;
            _headline.text = Localize.KeyFormat((LOCALIZATION_KEY, result.IsPassed ? "Passed" : "Failed", step), tempo);

            var stats = new List<string>
            {
                Localize.KeyFormat((LOCALIZATION_KEY, "Stats", "Notes"), result.Hits, result.Notes),
                Localize.KeyFormat((LOCALIZATION_KEY, "Stats", "Spread"),
                    ToMilliseconds(result.Spread), ToMilliseconds(result.SpreadLimit)),
                ToMilliseconds(result.AverageOffset) == 0
                    ? Localize.Key(LOCALIZATION_KEY, "Stats", "OnTime")
                    : Localize.KeyFormat((LOCALIZATION_KEY, "Stats", result.AverageOffset < 0 ? "Early" : "Late"),
                        ToMilliseconds(Math.Abs(result.AverageOffset))),
            };
            if (result.Extras > 0)
            {
                stats.Insert(1, Localize.KeyFormat((LOCALIZATION_KEY, "Stats", "Extras"), result.Extras));
            }

            if (result.WeakestPad is { } weakest)
            {
                stats.Add(Localize.KeyFormat((LOCALIZATION_KEY, "Stats", "Weakest"),
                    Localize.Key(LOCALIZATION_KEY, "Pad", weakest)));
            }

            if (result.Dynamics is { } dynamics)
            {
                stats.Add(Localize.KeyFormat((LOCALIZATION_KEY, "Stats", "Dynamics"), Mathf.RoundToInt((float) dynamics * 100f)));
            }

            if (result.Graces > 0)
            {
                stats.Add(Localize.KeyFormat((LOCALIZATION_KEY, "Stats", "Graces"), result.GracesHit, result.Graces));
            }

            _feedback.text = $"{advice}\n{string.Join("   |   ", stats)}";
            RefreshProgress();

            static int ToMilliseconds(double seconds) => (int) Math.Round(seconds * 1000);
        }

        private void SetDot((uint, FourLaneDrumPad) note, double offset, Color color)
        {
            // If a note is hit again, the first hit was only its grace note
            if (!_noteDots.TryGetValue(note, out var dot))
            {
                dot = _dots[_dotCount++ % MAX_TIMING_DOTS];
                _noteDots.Add(note, dot);
            }

            float x = Mathf.Clamp01((float) (offset / TIMING_RANGE + 1) / 2f);
            dot.color = new Color(color.r, color.g, color.b, 0.6f);
            dot.rectTransform.anchorMin = new Vector2(x, 0.15f);
            dot.rectTransform.anchorMax = new Vector2(x, 0.85f);
            dot.gameObject.SetActive(true);
        }

        private void ClearDots()
        {
            _dotCount = 0;
            _noteDots.Clear();
            _noteColors.Clear();
            foreach (var dot in _dots)
            {
                dot.gameObject.SetActive(false);
            }
        }
        #endregion

        #region Building
        private void Build()
        {
            BuildList();

            const float LEFT = 0.3f;
            const float RIGHT = 0.98f;
            _title = CreateText("Title", transform, string.Empty, 40f);
            _title.alignment = TextAlignmentOptions.Left;
            SetAnchors(_title.rectTransform, new(LEFT, 0.92f), new(RIGHT, 0.985f));

            _text = CreateText("Text", transform, string.Empty, 22f);
            _text.alignment = TextAlignmentOptions.TopLeft;
            SetAnchors(_text.rectTransform, new(LEFT, 0.815f), new(RIGHT, 0.915f));

            _sheet = DrumSheetView.Create(transform, Font);
            SetAnchors((RectTransform) _sheet.transform, new(LEFT, 0.335f), new(0.7f, 0.8f));
            _kit = DrumKitView.Create(transform);
            SetAnchors((RectTransform) _kit.transform, new(0.71f, 0.335f), new(RIGHT, 0.8f));

            var strip = CreateImage("Timing", transform, StripColor);
            strip.raycastTarget = false;
            _strip = strip.rectTransform;
            SetAnchors(_strip, new(LEFT + 0.08f, 0.285f), new(RIGHT - 0.08f, 0.32f));

            var middle = CreateImage("Middle", _strip, Color.white);
            middle.raycastTarget = false;
            SetAnchors(middle.rectTransform, new(0.5f, 0f), new(0.5f, 1f));
            middle.rectTransform.sizeDelta = new Vector2(3f, 0f);
            for (int i = 0; i < MAX_TIMING_DOTS; i++)
            {
                var dot = CreateImage("Hit", _strip, OnTimeColor);
                dot.raycastTarget = false;
                SetAnchors(dot.rectTransform, Vector2.zero, Vector2.zero);
                dot.rectTransform.sizeDelta = new Vector2(5f, 0f);
                _dots.Add(dot);
            }

            var early = CreateText("Early", transform, Localize.Key(LOCALIZATION_KEY, "Early"), 22f);
            SetAnchors(early.rectTransform, new(LEFT, 0.285f), new(LEFT + 0.075f, 0.32f));
            early.color = EarlyColor;
            var late = CreateText("Late", transform, Localize.Key(LOCALIZATION_KEY, "Late"), 22f);
            SetAnchors(late.rectTransform, new(RIGHT - 0.075f, 0.285f), new(RIGHT, 0.32f));
            late.color = LateColor;

            _headline = CreateText("Headline", transform, string.Empty, 34f);
            SetAnchors(_headline.rectTransform, new(LEFT, 0.215f), new(RIGHT, 0.275f));
            _feedback = CreateText("Feedback", transform, string.Empty, 24f);
            SetAnchors(_feedback.rectTransform, new(LEFT, 0.11f), new(RIGHT, 0.21f));

            _listenLabel = AddButton("Listen", 0.3f, 0.4f, ButtonColor, Listen);
            _playLabel = AddButton("Play", 0.41f, 0.51f, ConfirmColor, Play);
            AddButton("Next", 0.52f, 0.62f, ButtonColor, () => SelectOther(1));
            AddButton("Slower", 0.64f, 0.72f, ButtonColor, () => ChangeTempo(-1));
            _tempoLabel = CreateText("Tempo", transform, string.Empty, 26f);
            SetAnchors(_tempoLabel.rectTransform, new(0.725f, 0.02f), new(0.885f, 0.095f));
            AddButton("Faster", 0.89f, 0.98f, ButtonColor, () => ChangeTempo(1));

            TextMeshProUGUI AddButton(string key, float left, float right, Color color, Action onClick)
            {
                var button = CreateButton(key, transform, Localize.Key(LOCALIZATION_KEY, key), color, onClick);
                SetAnchors((RectTransform) button.transform, new(left, 0.02f), new(right, 0.095f));
                return button.GetComponentInChildren<TextMeshProUGUI>();
            }
        }

        private void BuildList()
        {
            var title = CreateText("List Title", transform, Localize.Key(LOCALIZATION_KEY, "Title"), 40f);
            title.alignment = TextAlignmentOptions.Left;
            SetAnchors(title.rectTransform, new(0.02f, 0.92f), new(0.28f, 0.985f));

            var viewport = CreateImage("List", transform, StripColor);
            viewport.gameObject.AddComponent<RectMask2D>();
            _viewport = viewport.rectTransform;
            SetAnchors(_viewport, new(0.02f, 0.02f), new(0.28f, 0.91f));

            _list = CreateObject("Rows", _viewport);
            _list.anchorMin = new Vector2(0f, 1f);
            _list.anchorMax = Vector2.one;
            _list.pivot = new Vector2(0.5f, 1f);

            float y = ROW_GAP;
            foreach (var unit in DrumLessonPlan.Units)
            {
                var label = CreateText(unit.Id, _list, string.Empty, 24f);
                label.alignment = TextAlignmentOptions.BottomLeft;
                label.fontStyle = FontStyles.Bold;
                Place(label.rectTransform);
                _unitLabels.Add(unit, label);

                foreach (var exercise in unit.Exercises)
                {
                    var button = CreateButton(exercise.Id, _list, GetName(exercise), ButtonColor, () => Select(exercise));
                    var name = button.GetComponentInChildren<TextMeshProUGUI>();
                    name.alignment = TextAlignmentOptions.Left;
                    name.fontSizeMax = 22f;
                    SetAnchors(name.rectTransform, new(0.03f, 0.1f), new(0.75f, 0.9f));
                    var tempo = CreateText("Tempo", button.transform, string.Empty, 20f);
                    tempo.alignment = TextAlignmentOptions.Right;
                    SetAnchors(tempo.rectTransform, new(0.76f, 0.1f), new(0.97f, 0.9f));

                    var rowTransform = (RectTransform) button.transform;
                    Place(rowTransform);
                    _rows.Add(new Row
                    {
                        Exercise = exercise,
                        Transform = rowTransform,
                        Background = button.GetComponent<Image>(),
                        Name = name,
                        Tempo = tempo,
                    });
                }
            }

            _list.sizeDelta = new Vector2(0f, y);

            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = _viewport;
            scroll.content = _list;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = SCROLL_SPEED;

            void Place(RectTransform row)
            {
                row.anchorMin = new Vector2(0f, 1f);
                row.anchorMax = Vector2.one;
                row.pivot = new Vector2(0.5f, 1f);
                row.anchoredPosition = new Vector2(0f, -y);
                row.sizeDelta = new Vector2(-2f * ROW_GAP, ROW_HEIGHT);
                y += ROW_HEIGHT + ROW_GAP;
            }
        }
        #endregion
    }
}

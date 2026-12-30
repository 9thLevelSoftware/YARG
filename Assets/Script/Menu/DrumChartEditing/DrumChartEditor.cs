using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Chart;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Core.Song;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Menu.HighwayConfiguration;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Settings;
using YARG.Song;

namespace YARG.Menu.DrumChartEditing
{
    /// <summary>
    /// Lets the player change a song's drum chart. Time runs upwards, as it does on the highway.
    /// </summary>
    /// <remarks>
    /// The interface is built in code, on top of the music library, so that the library's prefab stays the same as
    /// upstream's.
    /// </remarks>
    public class DrumChartEditor : MonoBehaviour, IScrollHandler
    {
        private enum Brush
        {
            Normal,
            Ghost,
            Accent,
            OpenHiHat,
            ClosedHiHat,
            Erase,
        }

        private class NoteView
        {
            public Image Border;
            public Image Body;
            public TextMeshProUGUI Label;
        }

        private const string LOCALIZATION_KEY = "Menu.DrumChartEditor";

        // The menu's button bar covers the bottom of the content area
        private const float BOTTOM_BAR_HEIGHT = 108f;

        // Above the canvases of the music library, which go up to 106, and below dialogs and toasts
        private const int SORTING_ORDER = 107;

        // How far up the grid the current position is, so that some of what was just played stays visible
        private const float PLAYHEAD = 0.15f;

        private const float MIN_NOTE_HEIGHT = 9f;
        private const float MAX_NOTE_HEIGHT = 18f;
        private const float MIN_LINE_DISTANCE = 7f;

        private const float DEFAULT_BEAT_HEIGHT = 120f;
        private const float MIN_BEAT_HEIGHT = 40f;
        private const float MAX_BEAT_HEIGHT = 480f;

        // The audio stops a moment before the length it reports, and slowed down audio stops even earlier. This close to
        // the end, a position that stays the same for a while means that the song is over.
        private const double END_RANGE = 1;
        private const float END_WAIT = 0.25f;

        // Just after a seek, how far the audio may get ahead of the clock, and for how long that is checked
        private const double AUDIO_LEEWAY = 0.03;
        private const float SEEK_WAIT = 0.25f;

        private const int MAX_UNDO = 100;

        private static readonly Color PanelColor = new(0.07f, 0.08f, 0.13f, 1f);
        private static readonly Color GridColor = new(0.03f, 0.035f, 0.06f, 1f);
        private static readonly Color ButtonColor = new(0.2f, 0.24f, 0.36f, 1f);
        private static readonly Color SelectedColor = new(0.85f, 0.55f, 0.1f, 1f);
        private static readonly Color ConfirmColor = new(0.09f, 0.55f, 0.42f, 1f);
        private static readonly Color MeasureColor = new(1f, 1f, 1f, 0.6f);
        private static readonly Color BeatColor = new(1f, 1f, 1f, 0.25f);
        private static readonly Color SnapColor = new(1f, 1f, 1f, 0.08f);
        private static readonly Color PlayheadColor = new(1f, 0.3f, 0.3f, 1f);
        private static readonly Color BoxColor = new(0.5f, 0.6f, 0.9f, 0.35f);

        // Left to right as on a usual right-handed kit, apart from the kick
        private static readonly (FourLaneDrumPad Pad, DrumsHighwayItem Item)[] Lanes =
        {
            (FourLaneDrumPad.Kick,         DrumsHighwayItem.Kick),
            (FourLaneDrumPad.YellowCymbal, DrumsHighwayItem.YellowCymbal),
            (FourLaneDrumPad.RedDrum,      DrumsHighwayItem.Red),
            (FourLaneDrumPad.GreenCymbal,  DrumsHighwayItem.GreenCymbal),
            (FourLaneDrumPad.YellowDrum,   DrumsHighwayItem.YellowDrum),
            (FourLaneDrumPad.BlueDrum,     DrumsHighwayItem.BlueDrum),
            (FourLaneDrumPad.BlueCymbal,   DrumsHighwayItem.BlueCymbal),
            (FourLaneDrumPad.GreenDrum,    DrumsHighwayItem.GreenDrum),
        };

        private static readonly Difficulty[] Difficulties =
        {
            Difficulty.Expert, Difficulty.Hard, Difficulty.Medium, Difficulty.Easy,
        };

        private static readonly int[] Snaps = { 4, 8, 12, 16, 24, 32, 48 };
        private static readonly int[] Speeds = { 100, 75, 50, 25 };

        private readonly Dictionary<Brush, Image> _brushButtons = new();
        private readonly List<NoteView> _noteViews = new();
        private readonly List<Image> _lineViews = new();
        private readonly List<string> _undo = new();

        private TMP_FontAsset _font;
        private GameObject _laneView;
        private DrumSheetView _sheet;
        private RectTransform _grid;
        private RectTransform _lineRoot;
        private RectTransform _noteRoot;
        private RectTransform _box;
        private RectTransform _timelinePosition;
        private TextMeshProUGUI _title;
        private TextMeshProUGUI _position;
        private TextMeshProUGUI _playLabel;
        private TextMeshProUGUI _speedLabel;
        private TextMeshProUGUI _difficultyLabel;
        private TextMeshProUGUI _snapLabel;
        private TextMeshProUGUI _viewLabel;
        private Button _undoButton;
        private Button _softSnareButton;

        private SongEntry _song;
        private SongChart _chart;
        // The chart as the song has it, and with the player's changes
        private InstrumentTrack<DrumNote> _originalTrack;
        private InstrumentTrack<DrumNote> _track;
        private DrumChartEdits _edits;
        private List<uint> _softSnares;
        private StemMixer _mixer;
        private NavigationScheme _navigationScheme;

        // Goes up whenever the editor opens or closes, so that a song that took too long to load isn't used
        private int _session;
        private bool _isDirty;
        private bool _isPlaying;
        private bool _isSheet;
        private double _tick;
        // Where and when the audio was last told to play from
        private double _playStart;
        private float _playStartClock;
        private float _seekEnd;
        private double _lastAudioPosition;
        private float _lastAudioMove;
        private double _length;
        private float _beatHeight = DEFAULT_BEAT_HEIGHT;
        private Brush _brush;
        private Difficulty _difficulty;
        private int _snapIndex = 3;
        private int _speedIndex;

        private InstrumentDifficulty<DrumNote> Notes => _track.GetDifficulty(_difficulty);
        // Shrinks when zoomed out, so that notes close together stay apart
        private float NoteHeight => Mathf.Clamp(_beatHeight * 0.2f, MIN_NOTE_HEIGHT, MAX_NOTE_HEIGHT);
        private float PixelsPerTick => _beatHeight / _chart.Resolution;
        private uint SnapTicks => Math.Max(1, _chart.Resolution * 4 / (uint) Snaps[_snapIndex]);
        private double AudioOffset => _song.SongOffsetSeconds +
            (SettingsManager.Settings.UseSongOffsetCalibration.Value
                ? SongOffsetContainer.GetOffsetMilliseconds(_song.Hash.ToString()) / 1000.0
                : 0);

        public static DrumChartEditor Create(Transform parent, TMP_FontAsset font)
        {
            var panel = CreateImage("Drum Chart Editor", parent, PanelColor);
            SetAnchors(panel.rectTransform, Vector2.zero, Vector2.one);
            panel.rectTransform.offsetMin = new Vector2(0f, BOTTOM_BAR_HEIGHT);

            // The parent may arrange its children, which must not affect an overlay
            panel.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;

            var canvas = panel.gameObject.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = SORTING_ORDER;
            panel.gameObject.AddComponent<GraphicRaycaster>();

            panel.gameObject.SetActive(false);
            var editor = panel.gameObject.AddComponent<DrumChartEditor>();
            editor._font = font;
            editor.Build();
            return editor;
        }

        public void Open(SongEntry song)
        {
            if (!DrumChartEditContainer.TryLoad(song, out var edits))
            {
                DialogManager.Instance.ShowMessage(Localize.Key("Menu.MusicLibrary.Popup.Item.EditDrumChart"),
                    Localize.KeyFormat((LOCALIZATION_KEY, "Damaged"), DrumChartEditContainer.GetPath(song)));
                return;
            }

            _song = song;
            _edits = edits;
            _undo.Clear();
            _isDirty = false;
            _tick = 0;

            _title.text = $"{song.Name} - {song.Artist}";
            _position.text = Localize.Key(LOCALIZATION_KEY, "Loading");
            transform.SetAsLastSibling();
            gameObject.SetActive(true);

            // Unity ignores this on a canvas that isn't active in a scene yet
            var canvas = GetComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = SORTING_ORDER;

            _navigationScheme = new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", Close),
            }, false);
            Navigator.Instance.PushScheme(_navigationScheme).Forget();

            LoadSong(++_session).Forget();
        }

        public void Close()
        {
            gameObject.SetActive(false);
        }

        private async UniTaskVoid LoadSong(int session)
        {
            var song = _song;
            SongChart chart = null;
            StemMixer mixer = null;
            bool censor = SettingsManager.Settings.CensorMatureContent.Value;
            try
            {
                await UniTask.RunOnThreadPool(() =>
                {
                    chart = song.LoadChart();
                    mixer = song.LoadAudio(1f, 1.0, censor);
                });
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Failed to load a song into the drum chart editor");
            }

            if (session != _session)
            {
                mixer?.Dispose();
                return;
            }

            _mixer = mixer;
            if (chart is null || !Difficulties.Any(i => chart.ProDrums.TryGetDifficulty(i, out _)))
            {
                ToastManager.ToastError(Localize.Key(LOCALIZATION_KEY, "LoadFailed"));
                Close();
                return;
            }

            _length = Math.Max(chart.GetEndTime(), mixer != null ? mixer.Length - AudioOffset : 0);
            _difficulty = Difficulties.First(i => chart.ProDrums.TryGetDifficulty(i, out _));
            _softSnares = DrumChartEdits.FindSoftSnares(chart);
            _originalTrack = chart.ProDrums;
            _chart = chart;
            _speedIndex = 0;
            _speedLabel.text = Localize.KeyFormat((LOCALIZATION_KEY, "Speed"), Speeds[0]);
            _snapLabel.text = Localize.KeyFormat((LOCALIZATION_KEY, "Snap"), Snaps[_snapIndex]);
            SetBrush(Brush.Normal);
            ApplyEdits();
        }

        private void OnDisable()
        {
            if (_song is null)
            {
                return;
            }

            // However the editor was closed, the player's work is kept
            _session++;
            if (_isDirty && !DrumChartEditContainer.Save(_song, _edits))
            {
                ToastManager.ToastError(Localize.Key(LOCALIZATION_KEY, "SaveFailed"));
            }

            _mixer?.Dispose();
            _mixer = null;
            _isPlaying = false;
            _playLabel.text = Localize.Key(LOCALIZATION_KEY, "Play");
            _chart = null;
            _song = null;
            HideViews(0, 0);

            if (Navigator.Instance != null)
            {
                Navigator.Instance.RemoveScheme(_navigationScheme);
            }
        }

        private void Update()
        {
            if (_chart is null)
            {
                return;
            }

            var keyboard = Keyboard.current;
            if (keyboard != null)
            {
                if (keyboard.spaceKey.wasPressedThisFrame)
                {
                    TogglePlay();
                }

                if (keyboard.ctrlKey.isPressed && keyboard.zKey.wasPressedThisFrame)
                {
                    Undo();
                }
            }

            if (_isPlaying)
            {
                UpdatePlayback();
            }

            Render();
        }

        public void OnScroll(PointerEventData eventData)
        {
            // Handling this here also keeps the library behind the editor from scrolling
            if (_chart is null || eventData.scrollDelta.y == 0f)
            {
                return;
            }

            // Time runs up in the lanes, but down the page in sheet music
            int direction = Math.Sign(eventData.scrollDelta.y);
            MoveTo(_isSheet ? _sheet.GetLineStart(_tick, -direction) : _tick + direction * (double) _chart.Resolution);
        }

        #region Playback
        private void TogglePlay()
        {
            SetPlaying(!_isPlaying);
        }

        private void SetPlaying(bool playing)
        {
            if (_mixer is null || playing == _isPlaying)
            {
                return;
            }

            if (playing)
            {
                SeekAudio();
                _mixer.Play();
            }
            else
            {
                _mixer.Pause();
            }

            _isPlaying = playing;
            _playLabel.text = Localize.Key(LOCALIZATION_KEY, playing ? "Pause" : "Play");
        }

        private void UpdatePlayback()
        {
            float clock = Time.realtimeSinceStartup;
            double position = _mixer.GetPosition();
            if (position != _lastAudioPosition)
            {
                _lastAudioPosition = position;
                _lastAudioMove = clock;
            }

            // Just after a seek, the audio can report a position from before or well past where it really is
            double start = GetAudioTime(_playStart);
            position = Math.Max(position, start);
            if (clock < _seekEnd)
            {
                double furthest = start + (clock - _playStartClock) * Speeds[_speedIndex] / 100 + AUDIO_LEEWAY;
                position = Math.Min(position, furthest);
            }
            _tick = Math.Max(_playStart, TimeToTick(position - AudioOffset));

            if (position >= _mixer.Length ||
                (position >= _mixer.Length - END_RANGE && clock - _lastAudioMove >= END_WAIT))
            {
                SetPlaying(false);
            }
        }

        private void MoveTo(double tick)
        {
            _tick = Math.Clamp(tick, 0, TimeToTick(_length));
            if (_isPlaying)
            {
                SeekAudio();
            }
        }

        private void SeekAudio()
        {
            _mixer.SetPosition(GetAudioTime(_tick));
            StartClock();
            _seekEnd = _playStartClock + SEEK_WAIT;
        }

        private void StartClock()
        {
            _playStart = _tick;
            _playStartClock = _lastAudioMove = Time.realtimeSinceStartup;
        }

        private double GetAudioTime(double tick)
        {
            double time = _chart.SyncTrack.TickToTime((uint) tick) + AudioOffset;
            return Math.Clamp(time, 0, Math.Max(0, _mixer.Length - 0.1));
        }

        private void NextSpeed()
        {
            if (_mixer is null)
            {
                return;
            }

            _speedIndex = (_speedIndex + 1) % Speeds.Length;
            StartClock();
            _mixer.SetPlaybackSpeed(Speeds[_speedIndex] / 100f, 0f, false);
            _speedLabel.text = Localize.KeyFormat((LOCALIZATION_KEY, "Speed"), Speeds[_speedIndex]);
        }

        private uint TimeToTick(double time)
        {
            return _chart.SyncTrack.TimeToTick(Math.Max(0, time));
        }
        #endregion

        #region Editing
        private void OnGridClicked(Vector2 point)
        {
            if (_chart is null)
            {
                return;
            }

            var pad = Lanes[GetLane(point.x)].Pad;
            ChangeNote(pad, FindNoteAt(point.y, pad), GetTick(point.y));
        }

        private void OnSheetClicked(Vector2 point)
        {
            if (_chart is not null && _sheet.TryGetPosition(point, out var note, out double tick, out var pad))
            {
                ChangeNote(pad, note, tick);
            }
        }

        /// <summary>
        /// Uses the brush on a note, or adds one on the grid if there is none.
        /// </summary>
        private void ChangeNote(FourLaneDrumPad pad, DrumNote note, double position)
        {
            if (_brush == Brush.Erase && note is null || !CanPaint(pad))
            {
                return;
            }

            BeginChange();
            uint tick = note?.Tick ?? GetSnappedTick(position);
            if (note is null)
            {
                _edits.AddNote(_difficulty, tick, pad);
            }

            Paint(tick, pad);
            ApplyEdits();
        }

        private void ShowBox(RectTransform parent, Vector2 start, Vector2 end)
        {
            _box.SetParent(parent, false);
            _box.gameObject.SetActive(_chart is not null);
            _box.anchoredPosition = Vector2.Min(start, end);
            _box.sizeDelta = Vector2.Max(start, end) - Vector2.Min(start, end);
        }

        private void OnGridDragged(Vector2 start, Vector2 end)
        {
            _box.gameObject.SetActive(false);
            if (_chart is null)
            {
                return;
            }

            int firstLane = GetLane(Mathf.Min(start.x, end.x));
            int lastLane = GetLane(Mathf.Max(start.x, end.x));
            double firstTick = GetTick(Mathf.Min(start.y, end.y));
            double lastTick = GetTick(Mathf.Max(start.y, end.y));

            var notes = new List<(uint Tick, FourLaneDrumPad Pad)>();
            foreach (var chord in Notes.Notes.Where(i => i.Tick >= firstTick && i.Tick <= lastTick))
            {
                foreach (var note in chord.AllNotes)
                {
                    int lane = GetLane((FourLaneDrumPad) note.Pad);
                    if (lane >= firstLane && lane <= lastLane && CanPaint(Lanes[lane].Pad))
                    {
                        notes.Add((note.Tick, Lanes[lane].Pad));
                    }
                }
            }

            ChangeNotes(notes);
        }

        private void OnSheetDragged(Vector2 start, Vector2 end)
        {
            _box.gameObject.SetActive(false);
            if (_chart is not null)
            {
                ChangeNotes(_sheet.GetNotesIn(start, end)
                    .Select(i => (i.Tick, (FourLaneDrumPad) i.Pad))
                    .Where(i => CanPaint(i.Item2))
                    .ToList());
            }
        }

        private void ChangeNotes(List<(uint Tick, FourLaneDrumPad Pad)> notes)
        {
            if (notes.Count == 0)
            {
                return;
            }

            BeginChange();
            foreach (var (tick, pad) in notes)
            {
                Paint(tick, pad);
            }
            ApplyEdits();
        }

        private bool CanPaint(FourLaneDrumPad pad)
        {
            return _brush is not (Brush.OpenHiHat or Brush.ClosedHiHat) || pad == FourLaneDrumPad.YellowCymbal;
        }

        private void Paint(uint tick, FourLaneDrumPad pad)
        {
            switch (_brush)
            {
                case Brush.Normal:
                    _edits.SetDynamics(tick, pad, DrumNoteType.Neutral,
                        pad == FourLaneDrumPad.YellowCymbal ? HiHatState.Unmarked : null);
                    break;
                case Brush.Ghost:
                    _edits.SetDynamics(tick, pad, DrumNoteType.Ghost);
                    break;
                case Brush.Accent:
                    _edits.SetDynamics(tick, pad, DrumNoteType.Accent);
                    break;
                case Brush.OpenHiHat:
                    _edits.SetDynamics(tick, pad, null, HiHatState.Open);
                    break;
                case Brush.ClosedHiHat:
                    _edits.SetDynamics(tick, pad, null, HiHatState.Closed);
                    break;
                case Brush.Erase:
                    _edits.RemoveNote(_difficulty, tick, pad);
                    break;
            }
        }

        private void MarkSoftSnares()
        {
            if (_chart is null)
            {
                return;
            }

            BeginChange();
            foreach (uint tick in GetUnmarkedSoftSnares())
            {
                _edits.SetDynamics(tick, FourLaneDrumPad.RedDrum, DrumNoteType.Ghost);
            }
            ApplyEdits();
        }

        private List<uint> GetUnmarkedSoftSnares()
        {
            if (_softSnares.Count == 0)
            {
                return _softSnares;
            }

            // The animations follow the Expert chart
            var unmarked = _track.GetDifficulty(Difficulty.Expert).Notes
                .Where(i => FindNote(i, FourLaneDrumPad.RedDrum) is { IsNeutral: true })
                .Select(i => i.Tick)
                .ToHashSet();
            return _softSnares.Where(unmarked.Contains).ToList();
        }

        private void ResetEdits()
        {
            if (_chart is null || _edits.IsEmpty)
            {
                return;
            }

            BeginChange();
            _edits = new DrumChartEdits();
            ApplyEdits();
        }

        private void BeginChange()
        {
            _undo.Add(_edits.ToJson());
            if (_undo.Count > MAX_UNDO)
            {
                _undo.RemoveAt(0);
            }

            _isDirty = true;
        }

        private void Undo()
        {
            if (_chart is null || _undo.Count == 0)
            {
                return;
            }

            _edits = DrumChartEdits.FromJson(_undo[^1]);
            _undo.RemoveAt(_undo.Count - 1);
            ApplyEdits();
        }

        private void ApplyEdits()
        {
            _track = new InstrumentTrack<DrumNote>(_originalTrack);
            _edits.ApplyTo(_track, _chart.SyncTrack);
            _sheet.SetChart(Notes, _chart.SyncTrack, TimeToTick(_length));

            _difficultyLabel.text = Localize.KeyFormat((LOCALIZATION_KEY, "Difficulty"), _difficulty.ToLocalizedName());
            SetInteractable(_undoButton, _undo.Count > 0);

            int softSnares = GetUnmarkedSoftSnares().Count;
            SetInteractable(_softSnareButton, softSnares > 0);
            _softSnareButton.GetComponentInChildren<TextMeshProUGUI>().text =
                Localize.KeyFormat((LOCALIZATION_KEY, "SoftSnares"), softSnares);
        }

        private void SetBrush(Brush brush)
        {
            _brush = brush;
            foreach (var (other, image) in _brushButtons)
            {
                image.color = other == brush ? SelectedColor : ButtonColor;
            }
        }

        private void NextDifficulty()
        {
            if (_chart is null)
            {
                return;
            }

            int index = Array.IndexOf(Difficulties, _difficulty);
            do
            {
                index = (index + 1) % Difficulties.Length;
            } while (!_track.TryGetDifficulty(Difficulties[index], out _));

            _difficulty = Difficulties[index];
            ApplyEdits();
        }

        private void NextSnap()
        {
            _snapIndex = (_snapIndex + 1) % Snaps.Length;
            _snapLabel.text = Localize.KeyFormat((LOCALIZATION_KEY, "Snap"), Snaps[_snapIndex]);
        }

        private void ToggleView()
        {
            _isSheet = !_isSheet;
            _sheet.gameObject.SetActive(_isSheet);
            _laneView.SetActive(!_isSheet);
            _viewLabel.text = Localize.Key(LOCALIZATION_KEY, _isSheet ? "ShowLanes" : "ShowSheet");
        }

        private void Zoom(float factor)
        {
            if (_isSheet)
            {
                _sheet.Zoom(factor);
                return;
            }

            _beatHeight = Mathf.Clamp(_beatHeight * factor, MIN_BEAT_HEIGHT, MAX_BEAT_HEIGHT);
        }
        #endregion

        #region Positions
        private int GetLane(float x)
        {
            return Mathf.Clamp((int) (x / _grid.rect.width * Lanes.Length), 0, Lanes.Length - 1);
        }

        private static int GetLane(FourLaneDrumPad pad)
        {
            return Array.FindIndex(Lanes, i => i.Pad == pad);
        }

        private float GetY(double tick)
        {
            return (float) ((tick - _tick) * PixelsPerTick) + _grid.rect.height * PLAYHEAD;
        }

        private double GetTick(float y)
        {
            return Math.Max(0, _tick + (y - _grid.rect.height * PLAYHEAD) / PixelsPerTick);
        }

        private uint GetSnappedTick(double tick)
        {
            // The grid starts over at each time signature
            var timeSignature = GetTimeSignature((uint) tick);
            double steps = Math.Round((tick - timeSignature.Tick) / SnapTicks);
            return timeSignature.Tick + (uint) steps * SnapTicks;
        }

        private TimeSignatureChange GetTimeSignature(uint tick)
        {
            var timeSignatures = _chart.SyncTrack.TimeSignatures;
            return timeSignatures[Math.Max(0, timeSignatures.FindLastIndex(i => i.Tick <= tick))];
        }

        private DrumNote FindNoteAt(float y, FourLaneDrumPad pad)
        {
            DrumNote nearest = null;
            float nearestDistance = NoteHeight * 0.6f;
            foreach (var chord in Notes.Notes)
            {
                float distance = Mathf.Abs(GetY(chord.Tick) - y);
                if (distance < nearestDistance && FindNote(chord, pad) is { } note)
                {
                    nearest = note;
                    nearestDistance = distance;
                }
            }

            return nearest;
        }

        private static DrumNote FindNote(DrumNote chord, FourLaneDrumPad pad)
        {
            foreach (var note in chord.AllNotes)
            {
                if (note.Pad == (int) pad)
                {
                    return note;
                }
            }

            return null;
        }
        #endregion

        #region Rendering
        private void Render()
        {
            if (_isSheet)
            {
                _sheet.Render(_tick);
            }
            else
            {
                double firstTick = GetTick(-NoteHeight);
                double lastTick = GetTick(_grid.rect.height + NoteHeight);
                HideViews(RenderLines(firstTick, lastTick), RenderNotes(firstTick, lastTick));
            }

            double time = _chart.SyncTrack.TickToTime((uint) _tick);
            float progress = _length > 0 ? Mathf.Clamp01((float) (time / _length)) : 0f;
            _timelinePosition.anchorMin = new Vector2(0f, progress);
            _timelinePosition.anchorMax = new Vector2(1f, progress);

            var timeSignature = GetTimeSignature((uint) _tick);
            uint measure = timeSignature.MeasureCount + ((uint) _tick - timeSignature.Tick) / GetMeasureTicks(timeSignature) + 1;
            int section = _chart.Sections.FindLastIndex(i => i.Tick <= _tick);
            _position.text = Localize.KeyFormat((LOCALIZATION_KEY, "Position"), measure, FormatTime(time), FormatTime(_length),
                section >= 0 ? _chart.Sections[section].Name : string.Empty);
        }

        private int RenderLines(double firstTick, double lastTick)
        {
            int count = 0;
            var timeSignatures = _chart.SyncTrack.TimeSignatures;
            for (int i = 0; i < timeSignatures.Count; i++)
            {
                var timeSignature = timeSignatures[i];
                double end = i + 1 < timeSignatures.Count ? Math.Min(lastTick, timeSignatures[i + 1].Tick - 1.0) : lastTick;
                if (timeSignature.Tick > lastTick || end < firstTick)
                {
                    continue;
                }

                uint beatTicks = GetBeatTicks(timeSignature);
                uint measureTicks = GetMeasureTicks(timeSignature);
                AddLines(SnapTicks, SnapColor, tick => tick % beatTicks != 0);
                AddLines(beatTicks, BeatColor, tick => tick % measureTicks != 0);
                AddLines(measureTicks, MeasureColor, _ => true);

                void AddLines(uint step, Color color, Func<uint, bool> isShown)
                {
                    if (step * PixelsPerTick < MIN_LINE_DISTANCE)
                    {
                        return;
                    }

                    uint first = firstTick > timeSignature.Tick ? (uint) (firstTick - timeSignature.Tick) / step * step : 0;
                    for (uint tick = first; timeSignature.Tick + tick <= end; tick += step)
                    {
                        if (!isShown(tick))
                        {
                            continue;
                        }

                        if (count == _lineViews.Count)
                        {
                            var line = CreateImage("Line", _lineRoot, Color.white);
                            line.raycastTarget = false;
                            _lineViews.Add(line);
                        }

                        var view = _lineViews[count++];
                        view.gameObject.SetActive(true);
                        view.color = color;
                        view.rectTransform.anchorMin = Vector2.zero;
                        view.rectTransform.anchorMax = new Vector2(1f, 0f);
                        view.rectTransform.sizeDelta = new Vector2(0f, 2f);
                        view.rectTransform.anchoredPosition = new Vector2(0f, GetY(timeSignature.Tick + tick));
                    }
                }
            }

            return count;
        }

        private int RenderNotes(double firstTick, double lastTick)
        {
            int count = 0;
            foreach (var chord in Notes.Notes)
            {
                if (chord.Tick < firstTick)
                {
                    continue;
                }

                if (chord.Tick > lastTick)
                {
                    break;
                }

                foreach (var note in chord.AllNotes)
                {
                    int lane = GetLane((FourLaneDrumPad) note.Pad);
                    if (lane < 0)
                    {
                        continue;
                    }

                    if (count == _noteViews.Count)
                    {
                        _noteViews.Add(CreateNoteView());
                    }

                    RenderNote(_noteViews[count++], note, lane);
                }
            }

            return count;
        }

        private void RenderNote(NoteView view, DrumNote note, int lane)
        {
            // Ghosts are small and accents have a white border, as on the highway
            float width = _grid.rect.width / Lanes.Length * (note.IsGhost ? 0.4f : 0.85f);
            float height = note.IsGhost ? NoteHeight * 0.7f : NoteHeight;
            var color = ColorProfile.Default.FourLaneDrums
                .GetFretColor(DrumsHighwaySpecs.PRO_DRUMS_SPECS[Lanes[lane].Item].ColorIndex).ToUnityColor();

            view.Border.gameObject.SetActive(true);
            view.Border.color = note.IsAccent ? Color.white : color;
            view.Border.rectTransform.anchorMin = view.Border.rectTransform.anchorMax = new((lane + 0.5f) / Lanes.Length, 0f);
            view.Border.rectTransform.sizeDelta = new Vector2(width, height);
            view.Border.rectTransform.anchoredPosition = new Vector2(0f, GetY(note.Tick));
            view.Body.color = color;

            // The usual signs in drum notation
            view.Label.text = note.IsOpenHiHat ? "O" : note.IsClosedHiHat ? "+" : string.Empty;
        }

        private NoteView CreateNoteView()
        {
            var border = CreateImage("Note", _noteRoot, Color.white);
            border.raycastTarget = false;
            var body = CreateImage("Body", border.transform, Color.white);
            body.raycastTarget = false;
            SetAnchors(body.rectTransform, Vector2.zero, Vector2.one);
            body.rectTransform.offsetMin = new Vector2(2f, 2f);
            body.rectTransform.offsetMax = new Vector2(-2f, -2f);

            var label = CreateText("Label", border.transform, string.Empty, 24f);
            label.enableAutoSizing = false;
            label.fontSize = 22f;
            label.fontStyle = FontStyles.Bold;
            label.color = Color.black;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            SetAnchors(label.rectTransform, Vector2.zero, Vector2.one);
            return new NoteView { Border = border, Body = body, Label = label };
        }

        private void HideViews(int lineCount, int noteCount)
        {
            for (int i = lineCount; i < _lineViews.Count; i++)
            {
                _lineViews[i].gameObject.SetActive(false);
            }

            for (int i = noteCount; i < _noteViews.Count; i++)
            {
                _noteViews[i].Border.gameObject.SetActive(false);
            }
        }

        private uint GetBeatTicks(TimeSignatureChange timeSignature)
        {
            return Math.Max(1, _chart.Resolution * 4 / timeSignature.Denominator);
        }

        private uint GetMeasureTicks(TimeSignatureChange timeSignature)
        {
            return Math.Max(1, _chart.Resolution * 4 * timeSignature.Numerator / timeSignature.Denominator);
        }

        private static string FormatTime(double time)
        {
            var span = TimeSpan.FromSeconds(Math.Max(0, time));
            return $"{(int) span.TotalMinutes}:{span.Seconds:00}";
        }
        #endregion

        #region Interface
        private void Build()
        {
            _title = CreateText("Title", transform, string.Empty, 34f);
            SetAnchors(_title.rectTransform, new(0.02f, 0.93f), new(0.98f, 0.99f));

            _position = CreateText("Position", transform, string.Empty, 24f);
            SetAnchors(_position.rectTransform, new(0.02f, 0.885f), new(0.66f, 0.925f));

            var laneView = CreateObject("Lane View", transform);
            SetAnchors(laneView, Vector2.zero, Vector2.one);
            _laneView = laneView.gameObject;

            var grid = CreateImage("Grid", laneView, GridColor);
            grid.gameObject.AddComponent<RectMask2D>();
            _grid = grid.rectTransform;
            SetAnchors(_grid, new(0.02f, 0.07f), new(0.63f, 0.88f));

            var surface = grid.gameObject.AddComponent<DrumChartEditorSurface>();
            surface.Clicked = OnGridClicked;
            surface.Dragging = (start, end) => ShowBox(_grid, start, end);
            surface.Dragged = OnGridDragged;

            _lineRoot = CreateObject("Lines", _grid);
            SetAnchors(_lineRoot, Vector2.zero, Vector2.one);

            for (int i = 0; i < Lanes.Length; i++)
            {
                if (i > 0)
                {
                    var divider = CreateImage("Divider", _grid, BeatColor);
                    divider.raycastTarget = false;
                    SetAnchors(divider.rectTransform, new((float) i / Lanes.Length, 0f), new((float) i / Lanes.Length, 1f));
                    divider.rectTransform.sizeDelta = new Vector2(2f, 0f);
                }

                const float LEFT = 0.02f;
                const float WIDTH = 0.61f / 8;
                var label = CreateText("Lane", laneView, Localize.Key(LOCALIZATION_KEY, "Lane", Lanes[i].Pad), 24f);
                label.color = ColorProfile.Default.FourLaneDrums
                    .GetFretColor(DrumsHighwaySpecs.PRO_DRUMS_SPECS[Lanes[i].Item].ColorIndex).ToUnityColor();
                SetAnchors(label.rectTransform, new(LEFT + i * WIDTH, 0.02f), new(LEFT + (i + 1) * WIDTH, 0.065f));
            }

            var playhead = CreateImage("Playhead", _grid, PlayheadColor);
            playhead.raycastTarget = false;
            SetAnchors(playhead.rectTransform, new(0f, PLAYHEAD), new(1f, PLAYHEAD));
            playhead.rectTransform.sizeDelta = new Vector2(0f, 3f);

            _noteRoot = CreateObject("Notes", _grid);
            SetAnchors(_noteRoot, Vector2.zero, Vector2.one);

            var box = CreateImage("Box", _grid, BoxColor);
            box.raycastTarget = false;
            _box = box.rectTransform;
            _box.anchorMin = _box.anchorMax = _box.pivot = Vector2.zero;
            _box.gameObject.SetActive(false);

            _sheet = DrumSheetView.Create(transform, _font);
            SetAnchors((RectTransform) _sheet.transform, new(0.02f, 0.02f), new(0.63f, 0.88f));
            _sheet.Surface.Clicked = OnSheetClicked;
            _sheet.Surface.Dragging = (start, end) => ShowBox((RectTransform) _sheet.transform, start, end);
            _sheet.Surface.Dragged = OnSheetDragged;
            _sheet.gameObject.SetActive(false);

            BuildTimeline();
            BuildButtons();
        }

        private void BuildTimeline()
        {
            var timeline = CreateImage("Timeline", transform, ButtonColor);
            SetAnchors(timeline.rectTransform, new(0.64f, 0.07f), new(0.66f, 0.88f));

            var position = CreateImage("Position", timeline.transform, PlayheadColor);
            position.raycastTarget = false;
            _timelinePosition = position.rectTransform;
            SetAnchors(_timelinePosition, Vector2.zero, new(1f, 0f));
            _timelinePosition.sizeDelta = new Vector2(8f, 10f);

            var surface = timeline.gameObject.AddComponent<DrumChartEditorSurface>();
            surface.Clicked = Seek;
            surface.Dragging = (_, point) => Seek(point);

            void Seek(Vector2 point)
            {
                if (_chart is not null)
                {
                    MoveTo(TimeToTick(Mathf.Clamp01(point.y / timeline.rectTransform.rect.height) * _length));
                }
            }
        }

        private void BuildButtons()
        {
            const float LEFT = 0.68f;
            const float MIDDLE = 0.83f;
            const float RIGHT = 0.98f;
            const float GAP = 0.005f;
            const float ROW = 0.072f;
            float top = 0.92f;

            foreach (Brush brush in Enum.GetValues(typeof(Brush)))
            {
                bool isLeft = (int) brush % 2 == 0;
                var button = AddButton(brush.ToString(), Localize.Key(LOCALIZATION_KEY, "Brush", brush), isLeft, () => SetBrush(brush));
                _brushButtons.Add(brush, (Image) button.targetGraphic);
                if (!isLeft)
                {
                    top -= ROW;
                }
            }

            top -= 0.02f;
            _playLabel = GetLabel(AddButton("Play", Localize.Key(LOCALIZATION_KEY, "Play"), true, TogglePlay));
            _speedLabel = GetLabel(AddButton("Speed", string.Empty, false, NextSpeed));
            top -= ROW;
            _snapLabel = GetLabel(AddButton("Snap", string.Empty, true, NextSnap));
            _difficultyLabel = GetLabel(AddButton("Difficulty", string.Empty, false, NextDifficulty));
            top -= ROW;
            AddButton("Zoom Out", Localize.Key(LOCALIZATION_KEY, "ZoomOut"), true, () => Zoom(1f / 1.5f));
            AddButton("Zoom In", Localize.Key(LOCALIZATION_KEY, "ZoomIn"), false, () => Zoom(1.5f));
            top -= ROW;
            _undoButton = AddButton("Undo", Localize.Key(LOCALIZATION_KEY, "Undo"), true, Undo);
            AddButton("Reset", Localize.Key(LOCALIZATION_KEY, "Reset"), false, ResetEdits);
            top -= ROW;
            _softSnareButton = AddButton("Soft Snares", string.Empty, true, MarkSoftSnares);
            _viewLabel = GetLabel(AddButton("View", Localize.Key(LOCALIZATION_KEY, "ShowSheet"), false, ToggleView));
            top -= ROW;

            var hint = CreateText("Hint", transform, Localize.Key(LOCALIZATION_KEY, "Hint"), 22f);
            SetAnchors(hint.rectTransform, new(LEFT, 0.12f), new(RIGHT, top - 0.01f));

            var done = CreateButton("Done", transform, Localize.Key(LOCALIZATION_KEY, "Done"), ConfirmColor, Close);
            SetAnchors((RectTransform) done.transform, new(LEFT, 0.03f), new(RIGHT, 0.1f));

            Button AddButton(string name, string text, bool isLeft, Action onClick)
            {
                var button = CreateButton(name, transform, text, ButtonColor, onClick);
                SetAnchors((RectTransform) button.transform,
                    new(isLeft ? LEFT : MIDDLE + GAP, top - ROW + 0.01f),
                    new(isLeft ? MIDDLE - GAP : RIGHT, top));
                return button;
            }

            static TextMeshProUGUI GetLabel(Button button) => button.GetComponentInChildren<TextMeshProUGUI>(true);
        }

        private static void SetInteractable(Button button, bool interactable)
        {
            button.interactable = interactable;
            button.GetComponentInChildren<TextMeshProUGUI>().alpha = interactable ? 1f : 0.3f;
        }

        private static RectTransform CreateObject(string name, Transform parent)
        {
            var rectTransform = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rectTransform.gameObject.layer = parent.gameObject.layer;
            rectTransform.SetParent(parent, false);
            return rectTransform;
        }

        private static Image CreateImage(string name, Transform parent, Color color)
        {
            var image = CreateObject(name, parent).gameObject.AddComponent<Image>();
            image.color = color;
            return image;
        }

        private TextMeshProUGUI CreateText(string name, Transform parent, string text, float maxSize)
        {
            var label = CreateObject(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
            label.font = _font;
            label.text = text;
            label.enableAutoSizing = true;
            label.fontSizeMin = 12f;
            label.fontSizeMax = maxSize;
            label.alignment = TextAlignmentOptions.Center;
            label.raycastTarget = false;
            return label;
        }

        private Button CreateButton(string name, Transform parent, string text, Color color, Action onClick)
        {
            var image = CreateImage(name, parent, color);
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            // Otherwise the space bar would also press the button that was clicked last
            button.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
            button.onClick.AddListener(() =>
            {
                EventSystem.current.SetSelectedGameObject(null);
                onClick();
            });

            var label = CreateText("Label", image.transform, text, 26f);
            SetAnchors(label.rectTransform, new(0.06f, 0.1f), new(0.94f, 0.9f));
            return button;
        }

        private static void SetAnchors(RectTransform rectTransform, Vector2 min, Vector2 max)
        {
            rectTransform.anchorMin = min;
            rectTransform.anchorMax = max;
            rectTransform.offsetMin = Vector2.zero;
            rectTransform.offsetMax = Vector2.zero;
        }
        #endregion
    }
}

using System;
using System.IO;
using YARG.Core.Chart;
using YARG.Core.Logging;
using YARG.Core.Replays;
using YARG.Core.Song;
using YARG.Helpers;

namespace YARG.Song
{
    /// <summary>
    /// Keeps the player's changes to drum charts, in one file for each song.
    /// </summary>
    public static class DrumChartEditContainer
    {
        private const string FOLDER_NAME = "drumChartEdits";
        private const string REPLAY_EXTENSION = ".drumedits.json";

        public static string GetPath(SongEntry song)
        {
            return Path.Combine(PathHelper.PersistentDataPath, FOLDER_NAME, song.Hash + ".json");
        }

        /// <returns>The player's changes, or null if there are none or they can't be read.</returns>
        public static DrumChartEdits Load(SongEntry song)
        {
            return TryRead(GetPath(song), out var edits) ? edits : null;
        }

        /// <returns>False if there are changes, but they can't be read.</returns>
        public static bool TryLoad(SongEntry song, out DrumChartEdits edits)
        {
            bool success = TryRead(GetPath(song), out edits);
            edits ??= new DrumChartEdits();
            return success;
        }

        public static bool Save(SongEntry song, DrumChartEdits edits)
        {
            string path = GetPath(song);
            try
            {
                if (edits.IsEmpty)
                {
                    File.Delete(path);
                    return true;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(path));
            }
            catch (DirectoryNotFoundException)
            {
                // Nothing was ever saved, so there is nothing to delete
                return true;
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Failed to save drum chart edits");
                return false;
            }

            return TryWrite(path, edits);
        }

        /// <summary>
        /// Keeps the changes a replay was played with beside it, since the song's own may change later.
        /// </summary>
        public static void SaveForReplay(ReplayInfo replay, DrumChartEdits edits)
        {
            if (edits is { IsEmpty: false })
            {
                TryWrite(GetReplayPath(replay), edits);
            }
        }

        /// <returns>The changes the replay was played with, or null if there were none.</returns>
        public static DrumChartEdits LoadForReplay(ReplayInfo replay)
        {
            return TryRead(GetReplayPath(replay), out var edits) ? edits : null;
        }

        private static string GetReplayPath(ReplayInfo replay)
        {
            return Path.ChangeExtension(replay.FilePath, REPLAY_EXTENSION);
        }

        private static bool TryWrite(string path, DrumChartEdits edits)
        {
            return AtomicDataFile.TryWrite(path, edits.ToJson(), written => TryRead(written, out _));
        }

        private static bool TryRead(string path, out DrumChartEdits edits)
        {
            edits = null;
            if (!File.Exists(path))
            {
                return true;
            }

            try
            {
                edits = DrumChartEdits.FromJson(File.ReadAllText(path));
                return true;
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Failed to read drum chart edits");
                return false;
            }
        }
    }
}

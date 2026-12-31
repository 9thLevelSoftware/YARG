using System;
using System.IO;
using YARG.Core.Chart;
using YARG.Core.Logging;
using YARG.Helpers;

namespace YARG.Song
{
    /// <summary>
    /// Keeps what a player has learned in the drum lessons, in one file for each profile.
    /// </summary>
    public static class DrumLessonProgressContainer
    {
        private const string FOLDER_NAME = "drumLessons";

        private static string GetPath(Guid profile)
        {
            return Path.Combine(PathHelper.PersistentDataPath, FOLDER_NAME, profile + ".json");
        }

        /// <returns>False if there is progress, but it can't be read. It must not be replaced then.</returns>
        public static bool TryLoad(Guid profile, out DrumLessonProgress progress)
        {
            string path = GetPath(profile);
            bool success = TryRead(path, out progress);
            progress ??= new DrumLessonProgress();
            return success;
        }

        public static bool Save(Guid profile, DrumLessonProgress progress)
        {
            string path = GetPath(profile);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Failed to save drum lesson progress");
                return false;
            }

            return AtomicDataFile.TryWrite(path, progress.ToJson(), written => TryRead(written, out _));
        }

        private static bool TryRead(string path, out DrumLessonProgress progress)
        {
            progress = null;
            if (!File.Exists(path))
            {
                return true;
            }

            try
            {
                progress = DrumLessonProgress.FromJson(File.ReadAllText(path));
                return true;
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Failed to read drum lesson progress");
                return false;
            }
        }
    }
}

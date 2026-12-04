using System;
using System.IO;

namespace VirtualDesktop.Unlock
{
    public sealed class ScreenshotPreferences
    {
        public static string DefaultPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Virtual Desktop Unlock", "ScreenshotGameNames.enabled"); } }
        private readonly string path;
        public ScreenshotPreferences(string path) { this.path = path; }
        // Missing preferences use game names by default. Keep the legacy enabled
        // marker for older helpers, and persist an explicit opt-out separately.
        public bool Enabled { get { return !File.Exists(path + ".disabled"); } }
        public bool CropEnabled { get { return !File.Exists(path + ".crop.disabled"); } }
        public void SetCropEnabled(bool enabled)
        {
            string marker=path+".crop.disabled";
            if(enabled) {if(File.Exists(marker))File.Delete(marker);return;}
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(marker)));
            using(File.Open(marker,FileMode.OpenOrCreate,FileAccess.Write,FileShare.Read|FileShare.Delete)) { }
        }
        public void SetEnabled(bool enabled)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            string create = enabled ? path : path + ".disabled";
            string remove = enabled ? path + ".disabled" : path;
            using (File.Open(create, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read | FileShare.Delete)) { }
            if (File.Exists(remove)) File.Delete(remove);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace So8uj.MouseShare
{
    /// <summary>Saved in %APPDATA%\so8uj\MouseShare. The password is encrypted for this Windows user.</summary>
    internal sealed class Settings
    {
        public bool IsMain = true;
        public bool Running;
        public string Password = "";
        public string Address = "";
        public string LastAddress = "";
        public List<string> Order = new List<string>();

        private static string FilePath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    @"so8uj\MouseShare\settings.txt");
            }
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int i = line.IndexOf('=');
                    if (i < 0) continue;
                    string k = line.Substring(0, i), v = line.Substring(i + 1);
                    if (k == "main") s.IsMain = v == "1";
                    else if (k == "running") s.Running = v == "1";
                    else if (k == "address") s.Address = v;
                    else if (k == "last") s.LastAddress = v;
                    else if (k == "screen") s.Order.Add(v);
                    else if (k == "password")
                        s.Password = Encoding.UTF8.GetString(ProtectedData.Unprotect(
                            Convert.FromBase64String(v), null, DataProtectionScope.CurrentUser));
                }
            }
            catch (IOException) { }
            catch (FormatException) { }
            catch (CryptographicException) { }
            if (s.Password.Length == 0) s.Password = NewPassword();
            return s;
        }

        public void Save()
        {
            List<string> lines = new List<string>();
            lines.Add("main=" + (IsMain ? "1" : "0"));
            lines.Add("running=" + (Running ? "1" : "0"));
            lines.Add("address=" + Address);
            lines.Add("last=" + LastAddress);
            lines.Add("password=" + Convert.ToBase64String(ProtectedData.Protect(
                Encoding.UTF8.GetBytes(Password), null, DataProtectionScope.CurrentUser)));
            foreach (string name in Order) lines.Add("screen=" + name);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, lines.ToArray());
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public static void WriteLog(string text)
        {
            try
            {
                string path = Path.Combine(Path.GetDirectoryName(FilePath), "log.txt");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                if (File.Exists(path) && new FileInfo(path).Length > 200000) File.Delete(path);
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + text + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public static string NewPassword()
        {
            const string chars = "abcdefghjkmnpqrstuvwxyz23456789";   // no look-alike characters
            byte[] b = new byte[10];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            StringBuilder sb = new StringBuilder();
            foreach (byte x in b) sb.Append(chars[x % chars.Length]);
            return sb.ToString();
        }

        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunName = "so8ujMouseShare";

        public static bool StartsWithWindows
        {
            get
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue(RunName) != null;
            }
            set
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value)
                        k.SetValue(RunName, "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\" --minimized");
                    else k.DeleteValue(RunName, false);
                }
            }
        }
    }
}

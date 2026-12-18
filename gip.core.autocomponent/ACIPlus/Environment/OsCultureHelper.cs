// Copyright (c) 2024, gipSoft d.o.o.
// Licensed under the GNU GPLv3 License. See LICENSE file in the project root for full license information.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace gip.core.autocomponent
{
    /// <summary>
    /// Detects the culture (regional format) configured in the operating system.
    /// On Linux .NET only reads the POSIX environment variables (LANG, LC_*), which are
    /// often missing when an application is started from an IDE or launcher that does not
    /// export the desktop session locale. This helper additionally reads the desktop
    /// configuration (KDE Plasma, GNOME) and the system locale files as fallbacks.
    /// When running under Wine, the host Linux configuration is read through the Z: drive
    /// (WINE_HOST_HOME / WINE_HOST_XDG_* environment variables).
    /// </summary>
    public static class OsCultureHelper
    {
        private static readonly object _Lock = new object();
        private static CultureInfo _DetectedCulture;
        private static bool _Detected;

        /// <summary>
        /// Returns the culture configured in the operating system. Returns null if no
        /// culture could be detected (or if detection is not applicable on the platform).
        /// </summary>
        public static CultureInfo GetOsCulture()
        {
            lock (_Lock)
            {
                if (!_Detected)
                {
                    _DetectedCulture = DetectOsCulture();
                    _Detected = true;
                }
                return _DetectedCulture;
            }
        }

        /// <summary>
        /// Detects the OS culture and applies it as the current culture for the calling
        /// thread and as the default culture for all threads (CurrentCulture and CurrentUICulture).
        /// </summary>
        /// <returns>The detected culture or null if no culture was detected.</returns>
        public static CultureInfo ApplyOsCulture()
        {
            CultureInfo culture = GetOsCulture();
            if (culture != null && !string.IsNullOrEmpty(culture.Name))
            {
                CultureInfo.DefaultThreadCurrentCulture = culture;
                CultureInfo.DefaultThreadCurrentUICulture = culture;
                CultureInfo.CurrentCulture = culture;
                CultureInfo.CurrentUICulture = culture;
            }
            return culture;
        }

        private static bool IsRunningUnderWine()
        {
            return Environment.IsRunningUnderWine();
        }

        private static CultureInfo DetectOsCulture()
        {
            try
            {
                if (OperatingSystem.IsBrowser() || OperatingSystem.IsAndroid() || OperatingSystem.IsIOS())
                    return null;

                // Under Wine the process reports Windows, but the regional setting is configured
                // in the host Linux desktop session.
                if (IsRunningUnderWine())
                    return DetectLinuxCulture();

                if (OperatingSystem.IsLinux())
                    return DetectLinuxCulture();

                if (OperatingSystem.IsMacOS())
                    return DetectMacOsCulture();

                // Windows: CultureInfo.CurrentCulture already reflects the user's regional settings.
                return CultureInfo.CurrentCulture;
            }
            catch
            {
                return null;
            }
        }

        private static CultureInfo DetectLinuxCulture()
        {
            // The desktop configuration is the authoritative source for the regional format
            // configured by the user. Environment variables can be stale or intentionally set
            // to a different locale by an IDE or launcher (e.g. a debug session inheriting
            // LANG/LC_* from a different environment than the desktop session).
            CultureInfo culture = DetectKdeCulture();
            if (culture != null)
                return culture;

            // gsettings is a Linux binary and cannot be executed from a Wine process.
            if (!IsRunningUnderWine())
            {
                culture = DetectGnomeCulture();
                if (culture != null)
                    return culture;
            }

            culture = DetectFromEnvironment();
            if (culture != null)
                return culture;

            return DetectSystemLocale();
        }

        private static CultureInfo DetectMacOsCulture()
        {
            CultureInfo culture = DetectFromEnvironment();
            if (culture != null)
                return culture;

            string output = RunProcess("/usr/bin/defaults", "read -g AppleLocale");
            if (string.IsNullOrWhiteSpace(output))
                output = RunProcess("defaults", "read -g AppleLocale");
            culture = TryParseLocale(CleanProcessOutput(output));
            if (culture != null)
                return culture;

            return CultureInfo.CurrentCulture;
        }

        private static CultureInfo DetectFromEnvironment()
        {
            return TryParseLocale(System.Environment.GetEnvironmentVariable("LC_ALL"))
                ?? TryParseLocale(System.Environment.GetEnvironmentVariable("LC_NUMERIC"))
                ?? TryParseLocale(System.Environment.GetEnvironmentVariable("LC_MONETARY"))
                ?? TryParseLocale(System.Environment.GetEnvironmentVariable("LANG"));
        }

        private static CultureInfo DetectKdeCulture()
        {
            foreach (string configDir in GetConfigDirectories())
            {
                CultureInfo culture = ParseKdeLocalerc(CombineUnixPath(configDir, "plasma-localerc"));
                if (culture != null)
                    return culture;

                culture = ParseLocaleShellScript(CombineUnixPath(configDir, "plasma-locale-settings.sh"));
                if (culture != null)
                    return culture;
            }

            return null;
        }

        private static List<string> GetConfigDirectories()
        {
            var configDirs = new List<string>();

            if (IsRunningUnderWine())
            {
                // Wine 12+ prefixes host environment variables with WINE_HOST_ so that they
                // do not collide with Windows variables. HOME is not passed through directly.
                string wineXdgConfigHome = System.Environment.GetEnvironmentVariable("WINE_HOST_XDG_CONFIG_HOME");
                if (!string.IsNullOrWhiteSpace(wineXdgConfigHome))
                    AddConfigDirectory(configDirs, wineXdgConfigHome);

                string wineHome = GetWineHostHome();
                if (!string.IsNullOrWhiteSpace(wineHome))
                    AddConfigDirectory(configDirs, CombineUnixPath(wineHome, ".config"));

                // Older Wine versions or custom setups may pass HOME/XDG_CONFIG_HOME directly.
                string wineXdg = System.Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
                if (!string.IsNullOrWhiteSpace(wineXdg))
                    AddConfigDirectory(configDirs, wineXdg);

                string wineDirectHome = System.Environment.GetEnvironmentVariable("HOME");
                if (!string.IsNullOrWhiteSpace(wineDirectHome))
                    AddConfigDirectory(configDirs, CombineUnixPath(wineDirectHome, ".config"));

                return configDirs;
            }

            string xdgConfigHome = System.Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            if (!string.IsNullOrWhiteSpace(xdgConfigHome))
                AddConfigDirectory(configDirs, xdgConfigHome);

            string home = System.Environment.GetEnvironmentVariable("HOME");
            if (string.IsNullOrWhiteSpace(home))
                home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(home))
                AddConfigDirectory(configDirs, CombineUnixPath(home, ".config"));

            return configDirs;
        }

        private static void AddConfigDirectory(List<string> configDirs, string directory)
        {
            if (!string.IsNullOrWhiteSpace(directory)
                && !configDirs.Exists(d => string.Equals(d, directory, StringComparison.Ordinal)))
                configDirs.Add(directory);
        }

        private static string GetWineHostHome()
        {
            string wineHome = System.Environment.GetEnvironmentVariable("WINE_HOST_HOME");
            if (!string.IsNullOrWhiteSpace(wineHome))
                return wineHome;

            string home = System.Environment.GetEnvironmentVariable("HOME");
            if (!string.IsNullOrWhiteSpace(home))
                return home;

            return TryGetUnixHomeFromPasswd();
        }

        private static string TryGetUnixHomeFromPasswd()
        {
            string userName = System.Environment.GetEnvironmentVariable("USER")
                ?? System.Environment.GetEnvironmentVariable("USERNAME");
            if (string.IsNullOrWhiteSpace(userName))
                return null;

            try
            {
                string passwdPath = ToHostPath("/etc/passwd");
                if (string.IsNullOrEmpty(passwdPath) || !File.Exists(passwdPath))
                    return null;

                foreach (string line in File.ReadAllLines(passwdPath))
                {
                    string[] parts = line.Split(':');
                    if (parts.Length >= 6 && string.Equals(parts[0], userName, StringComparison.Ordinal))
                        return parts[5];
                }
            }
            catch
            {
            }
            return null;
        }

        private static string CombineUnixPath(string directory, string name)
        {
            return directory.TrimEnd('/') + "/" + name;
        }

        private static string ToHostPath(string unixPath)
        {
            if (string.IsNullOrEmpty(unixPath) || !IsRunningUnderWine())
                return unixPath;

            string normalized = unixPath.Replace('/', '\\');
            if (normalized.Length >= 2 && normalized[1] == ':')
                return normalized;

            if (!normalized.StartsWith("\\", StringComparison.Ordinal))
                normalized = "\\" + normalized;
            return "Z:" + normalized;
        }

        private static CultureInfo ParseKdeLocalerc(string path)
        {
            string lcAll = null;
            string lcNumeric = null;
            string lcMonetary = null;
            string lang = null;
            string section = null;

            try
            {
                string hostPath = ToHostPath(path);
                if (string.IsNullOrEmpty(hostPath) || !File.Exists(hostPath))
                    return null;

                foreach (string rawLine in File.ReadAllLines(hostPath))
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';')
                        continue;

                    if (line[0] == '[' && line[line.Length - 1] == ']')
                    {
                        section = line.Substring(1, line.Length - 2).Trim();
                        continue;
                    }

                    // [Translations] only contains UI language (LANGUAGE), formats are in [Formats].
                    if (!string.Equals(section, "Formats", StringComparison.OrdinalIgnoreCase))
                        continue;

                    GatherLocaleVariable(line, ref lcAll, ref lcNumeric, ref lcMonetary, ref lang);
                }
            }
            catch
            {
                return null;
            }

            return PickLocale(lcAll, lcNumeric, lcMonetary, lang);
        }

        private static CultureInfo ParseLocaleShellScript(string path)
        {
            string lcAll = null;
            string lcNumeric = null;
            string lcMonetary = null;
            string lang = null;

            try
            {
                string hostPath = ToHostPath(path);
                if (string.IsNullOrEmpty(hostPath) || !File.Exists(hostPath))
                    return null;

                foreach (string rawLine in File.ReadAllLines(hostPath))
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line[0] == '#')
                        continue;
                    if (line.StartsWith("export ", StringComparison.OrdinalIgnoreCase))
                        line = line.Substring(7).Trim();

                    GatherLocaleVariable(line, ref lcAll, ref lcNumeric, ref lcMonetary, ref lang);
                }
            }
            catch
            {
                return null;
            }

            return PickLocale(lcAll, lcNumeric, lcMonetary, lang);
        }

        private static CultureInfo DetectGnomeCulture()
        {
            string output = RunProcess("gsettings", "get org.gnome.system.locale region");
            return TryParseLocale(CleanProcessOutput(output));
        }

        private static CultureInfo DetectSystemLocale()
        {
            foreach (string path in new[] { "/etc/locale.conf", "/etc/default/locale" })
            {
                CultureInfo culture = ParseSystemLocaleFile(path);
                if (culture != null)
                    return culture;
            }
            return null;
        }

        private static CultureInfo ParseSystemLocaleFile(string path)
        {
            string lcAll = null;
            string lcNumeric = null;
            string lcMonetary = null;
            string lang = null;

            try
            {
                string hostPath = ToHostPath(path);
                if (string.IsNullOrEmpty(hostPath) || !File.Exists(hostPath))
                    return null;

                foreach (string rawLine in File.ReadAllLines(hostPath))
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line[0] == '#')
                        continue;
                    if (line.StartsWith("export ", StringComparison.OrdinalIgnoreCase))
                        line = line.Substring(7).Trim();

                    GatherLocaleVariable(line, ref lcAll, ref lcNumeric, ref lcMonetary, ref lang);
                }
            }
            catch
            {
                return null;
            }

            return PickLocale(lcAll, lcNumeric, lcMonetary, lang);
        }

        private static void GatherLocaleVariable(string line, ref string lcAll, ref string lcNumeric, ref string lcMonetary, ref string lang)
        {
            int index = line.IndexOf('=');
            if (index <= 0)
                return;

            string key = line.Substring(0, index).Trim();
            string value = line.Substring(index + 1).Trim().Trim('"', '\'');

            if (key.Equals("LC_ALL", StringComparison.OrdinalIgnoreCase))
                lcAll = value;
            else if (key.Equals("LC_NUMERIC", StringComparison.OrdinalIgnoreCase))
                lcNumeric = value;
            else if (key.Equals("LC_MONETARY", StringComparison.OrdinalIgnoreCase))
                lcMonetary = value;
            else if (key.Equals("LANG", StringComparison.OrdinalIgnoreCase))
                lang = value;
        }

        private static CultureInfo PickLocale(string lcAll, string lcNumeric, string lcMonetary, string lang)
        {
            return TryParseLocale(lcAll)
                ?? TryParseLocale(lcNumeric)
                ?? TryParseLocale(lcMonetary)
                ?? TryParseLocale(lang);
        }

        private static CultureInfo TryParseLocale(string locale)
        {
            if (string.IsNullOrWhiteSpace(locale))
                return null;

            string value = locale.Trim().Trim('"', '\'');
            if (value.Length == 0)
                return null;

            int colonIndex = value.IndexOf(':');
            if (colonIndex >= 0)
                value = value.Substring(0, colonIndex);

            int modifierIndex = value.IndexOf('@');
            if (modifierIndex >= 0)
                value = value.Substring(0, modifierIndex);

            // Strip encoding, e.g. de_DE.UTF-8 -> de_DE, C.UTF-8 -> C
            int encodingIndex = value.IndexOf('.');
            if (encodingIndex >= 0)
                value = value.Substring(0, encodingIndex);

            value = value.Trim();
            if (value.Length == 0
                || value.Equals("C", StringComparison.OrdinalIgnoreCase)
                || value.Equals("POSIX", StringComparison.OrdinalIgnoreCase))
                return null;

            value = value.Replace('_', '-');

            try
            {
                return CultureInfo.GetCultureInfo(value);
            }
            catch (CultureNotFoundException)
            {
                int dashIndex = value.IndexOf('-');
                if (dashIndex > 0)
                {
                    try
                    {
                        return CultureInfo.GetCultureInfo(value.Substring(0, dashIndex));
                    }
                    catch (CultureNotFoundException)
                    {
                    }
                }
                return null;
            }
        }

        private static string CleanProcessOutput(string output)
        {
            if (string.IsNullOrWhiteSpace(output))
                return null;

            string value = output.Trim();
            if (value.StartsWith("@s ", StringComparison.Ordinal))
                value = value.Substring(3).Trim();
            return value.Trim('"', '\'');
        }

        private static string RunProcess(string fileName, string arguments)
        {
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using (Process process = Process.Start(startInfo))
                {
                    if (process == null)
                        return null;

                    string output = process.StandardOutput.ReadToEnd();
                    if (!process.WaitForExit(1500))
                    {
                        try { process.Kill(); } catch { }
                        return null;
                    }
                    return process.ExitCode == 0 ? output : null;
                }
            }
            catch
            {
                return null;
            }
        }
    }
}

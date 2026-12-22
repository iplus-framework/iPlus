// Copyright (c) 2024, gipSoft d.o.o.
// Licensed under the GNU GPLv3 License. See LICENSE file in the project root for full license information.
﻿using gip.core.ControlScriptSync.VBSettings;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.IO;
using System.IO.Compression;

namespace gip.core.ControlScriptSync.file
{
    /// <summary>
    /// Information about update file stored into VBControlScripts folder
    /// Parses file name and extract all important information: VersionTime, Author
    /// </summary>
    public class ScriptFileInfo
    {
        public ScriptFileInfo(string fileName, string containerFolder)
        {
            FileName = fileName;
            FolderContainer = containerFolder;
            string datePart = "";
            // Exctracting author name from file name:
            if (DirectoryName.Contains('_'))
            {
                string[] nameParts = DirectoryName.Split('_');
                datePart = nameParts[0];
                Author = nameParts[1];
            }
            else
            {
                datePart = DirectoryName;
            }
            // Parsing VersionTime:
            Version = DateTime.ParseExact(datePart, ControlSyncSettings.DateFileFormat, CultureInfo.InvariantCulture);
        }

        public DateTime Version { get; set; }

        public string Author { get; set; }

        public string FileName { get; set; }

        public string FolderContainer { get; set; }

        public string DirectoryName
        {
            get
            {
                return FileName.Replace(".zip", "");
            }
        }

        public string FullDirectoryName
        {
            get
            {
                return System.IO.Path.GetTempPath() + DirectoryName;
            }
        }

        public override string ToString()
        {
            if (string.IsNullOrEmpty(Author))
            {
                return Version.ToString(ControlSyncSettings.DateFileFormat);
            }
            else
            {
                return Version.ToString(ControlSyncSettings.DateFileFormat) + "_" + Author;
            }
        }

        public void ExtractToFolder()
        {
            if (Directory.Exists(FullDirectoryName))
            {
                DeleteFolder();
            }
            
            // Instead of using ZipFile.ExtractToDirectory, we extract manually
            // to correct backslashes in paths (important for Linux)
            using (ZipArchive archive = ZipFile.OpenRead(Path.Combine(FolderContainer, FileName)))
            {
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    // ZIP packages created on Windows may use backslashes in entry names.
                    string effectivePath = entry.FullName.Replace('\\', Path.DirectorySeparatorChar);
                    string tempPath = Path.GetFullPath(System.IO.Path.GetTempPath());
                    string destinationPath = Path.GetFullPath(Path.Combine(tempPath, effectivePath));

                    if (!IsPathWithinDirectory(destinationPath, tempPath))
                        throw new IOException("ZIP entry would extract outside the temp directory: " + entry.FullName);

                    if (entry.FullName.EndsWith("/", StringComparison.Ordinal)
                        || entry.FullName.EndsWith("\\", StringComparison.Ordinal)
                        || string.IsNullOrEmpty(entry.Name))
                    {
                        Directory.CreateDirectory(destinationPath);
                        continue;
                    }

                    string destinationDirectory = Path.GetDirectoryName(destinationPath);
                    if (!string.IsNullOrEmpty(destinationDirectory))
                        Directory.CreateDirectory(destinationDirectory);
                    entry.ExtractToFile(destinationPath, true);
                }
            }
        }

        private static bool IsPathWithinDirectory(string path, string directory)
        {
            string directoryWithSeparator = Path.TrimEndingDirectorySeparator(directory)
                + Path.DirectorySeparatorChar;
            return path.StartsWith(directoryWithSeparator, StringComparison.Ordinal);
        }

        public void DeleteFolder()
        {
            if (Directory.Exists(FullDirectoryName))
                Directory.Delete(FullDirectoryName, true);
        }
    }
}

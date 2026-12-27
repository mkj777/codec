using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;

namespace Codec.Services.Scanning.Scanners
{
    internal readonly record struct FolderFile(string Folder, string Name, long Size)
    {
        public string FullPath => Path.Combine(Folder, Name);
        public bool IsExecutable => Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        public bool IsLibrary => Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// What lies in a folder. The disk is read once, when the first question comes, and never again
    /// however many follow. The folders inside are listings of their own.
    /// </summary>
    internal sealed class FolderListing
    {
        private static readonly EnumerationOptions Everything = new() { AttributesToSkip = 0, IgnoreInaccessible = false };

        private readonly Lazy<Contents> _contents;

        private sealed record Contents(IReadOnlyList<FolderFile> Files, IReadOnlyList<FolderListing> Folders, bool IsReadable);

        public FolderListing(string path)
        {
            FullPath = path;
            Name = Path.GetFileName(path);
            _contents = new(Read);
        }

        public string FullPath { get; }
        public string Name { get; }
        public IReadOnlyList<FolderFile> Files => _contents.Value.Files;
        public IReadOnlyList<FolderListing> Folders => _contents.Value.Folders;
        public bool IsReadable => _contents.Value.IsReadable;

        /// <summary>The files in here and in the folders below, down to the given depth.</summary>
        public IEnumerable<FolderFile> FilesWithin(int depth)
        {
            var open = new Stack<(FolderListing Folder, int Depth)>();
            open.Push((this, 0));
            while (open.TryPop(out var current))
            {
                foreach (FolderFile file in current.Folder.Files)
                    yield return file;
                if (current.Depth >= depth)
                    continue;
                foreach (FolderListing folder in current.Folder.Folders)
                    open.Push((folder, current.Depth + 1));
            }
        }

        private Contents Read()
        {
            var files = new List<FolderFile>();
            var folders = new List<FolderListing>();
            try
            {
                var entries = new FileSystemEnumerable<(string Name, bool IsFolder, long Size)>(
                    FullPath,
                    (ref FileSystemEntry entry) => (entry.FileName.ToString(), entry.IsDirectory, entry.IsDirectory ? 0 : entry.Length),
                    Everything);
                foreach (var (name, isFolder, size) in entries)
                {
                    if (isFolder)
                        folders.Add(new FolderListing(Path.Combine(FullPath, name)));
                    else
                        files.Add(new FolderFile(FullPath, name, size));
                }

                return new Contents(files, folders, IsReadable: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new Contents([], [], IsReadable: false);
            }
        }
    }
}

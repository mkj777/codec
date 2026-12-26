using Codec.Helpers;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Codec.Services.Scanning.Scanners
{
    /// <summary>
    /// Looks for the games no launcher knows about: it goes through the folders where games are
    /// usually installed on every ready non-network drive, and judges each by what lies in it.
    /// </summary>
    public sealed partial class HeuristicScanner
    {
        public const string SourceName = PlatformSourceNames.HeuristicScan;

        // Below the folder itself. An engine keeps its program there, as in Binaries\Win64.
        private const int SearchDepth = 2;
        private const int MostLibraries = 500;
        private const int MostExecutables = 80;
        private const int MostExecutablesOpened = 8;
        private const int LowestGameScore = -15;

        private readonly int _workers;
        private readonly Func<IEnumerable<string>> _roots;

        public HeuristicScanner(ScanConcurrencyOptions? concurrency = null)
            : this(RootsOnAllDrives, concurrency)
        {
        }

        internal HeuristicScanner(Func<IEnumerable<string>> roots, ScanConcurrencyOptions? concurrency = null)
        {
            _roots = roots;
            _workers = (concurrency ?? ScanConcurrencyOptions.CreateAdaptive()).HeuristicWorkers;
        }

        private static readonly string[] ScanRoots =
        {
            "",
            "Program Files",
            "Program Files (x86)",
            "Games",
            "Game",
            "Gaming",
            "XboxGames",
            "GOG Games",
            "EA Games",
            "Origin Games",
            "Epic Games",
            "Riot Games",
            "SteamLibrary\\steamapps\\common",
            "Steam\\steamapps\\common",
            "Program Files\\Steam\\steamapps\\common",
            "Program Files (x86)\\Steam\\steamapps\\common",
            "Program Files\\Epic Games",
            "Program Files (x86)\\Epic Games",
            "Program Files\\GOG Galaxy\\Games",
            "Program Files (x86)\\GOG Galaxy\\Games",
            "Program Files\\Ubisoft\\Ubisoft Game Launcher\\games",
            "Program Files (x86)\\Ubisoft\\Ubisoft Game Launcher\\games",
            "Program Files\\EA Games",
            "Program Files (x86)\\EA Games",
            "Program Files\\Riot Games",
            "Program Files (x86)\\Riot Games",
            "Program Files\\Rockstar Games",
            "Program Files (x86)\\Rockstar Games",
            "Rockstar Games",
        };

        private static readonly HashSet<string> DirectoryBlacklist = new(StringComparer.OrdinalIgnoreCase)
        {
            // OS-level folders that should never be game candidates
            "Users", "AppData", "ProgramData", "Windows", "System32", "SysWOW64",
            "$Recycle.Bin", "Recovery", "PerfLogs", "Config.Msi", "MSOCache",
            "Program Files", "Program Files (x86)",

            // System & Drivers
            "NVIDIA Corporation", "Intel", "AMD", "Realtek", "Common Files", "Drivers",
            "Windows Defender", "Windows NT", "WindowsPowerShell", "Microsoft",
            "Microsoft OneDrive", "Internet Explorer", "Windows Mail", "Windows Media Player",

            // Productivity Software
            "Adobe", "Autodesk", "LibreOffice", "7-Zip", "WinRAR", "Notepad++",
            "Microsoft Office", "VLC", "Zoom", "TeamViewer", "AnyDesk",

            // Launcher containers. Dedicated nested scan roots cover their game folders.
            "Steam", "SteamLibrary", "Epic Games", "Epic Games Launcher", "GOG Galaxy",
            "GOG Games", "Games", "Game", "Gaming", "XboxGames", "Ubisoft",
            "Ubisoft Game Launcher", "Ubisoft Connect", "Battle.net", "EA Desktop",
            "EA App", "EA Games", "Origin", "Origin Games", "Xbox", "Riot Games",
            "Riot Client", "Riot Vanguard", "Rockstar Games", "Electronic Arts",

            // Emulators (not games themselves)
            "BlueStacks", "Nox", "LDPlayer", "MEmu", "Dolphin Emulator",
            "RPCS3", "Cemu", "Yuzu", "Ryujinx", "PCSX2", "ePSXe",

            // Typical dev folders
            "src", "lib", "docs", "test", "bin", "assets", "node_modules", "build",
            "tools", "tool", "utilities", "utility",
            ".git", ".vs", "packages", "obj", "debug", "release"
        };

        private static readonly HashSet<string> ContainerDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "Program Files", "Program Files (x86)",
            "Steam", "SteamLibrary", "Epic Games", "Epic Games Launcher", "GOG Galaxy",
            "GOG Games", "Games", "Game", "Gaming", "XboxGames", "Ubisoft",
            "Ubisoft Game Launcher", "Ubisoft Connect", "Battle.net", "EA Desktop",
            "EA App", "EA Games", "Origin", "Origin Games", "Xbox", "Riot Games",
            "Riot Client", "Rockstar Games", "Electronic Arts", "Library", "Libraries",
            "PC Games", "Installed Games"
        };

        private static readonly HashSet<string> UserGameContainerNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "Games", "Game", "Gaming", "PC Games", "Installed Games",
            "GOG Games", "EA Games", "Origin Games", "XboxGames"
        };

        /// <summary>Folders inside a game that hold its program and say nothing about its name.</summary>
        private static readonly HashSet<string> ProgramFolderNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "Binaries", "Win64", "Win32", "WinGDK", "x64", "x86", "bin", "bin64", "bin32", "Game", "Release", "Retail", "Shipping"
        };

        private static readonly HashSet<string> CollectingFolderNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "Desktop", "Downloads", "Documents", "Temp"
        };

        /// <param name="excluded">The folders a launcher answers for.</param>
        /// <param name="found">Called for every game as soon as its folder was judged, from any thread.</param>
        public Task ScanAsync(IReadOnlyCollection<string> excluded, Action<GameCandidate> found, CancellationToken cancellationToken = default) =>
            Task.Run(() => FindGames(FindFolders(_roots(), excluded, cancellationToken), found, cancellationToken), cancellationToken);

        private static IEnumerable<string> RootsOnAllDrives() =>
            LocalDriveDiscovery.GetReadyNonNetworkDrives()
                .SelectMany(drive => ScanRoots.Select(root => Path.Combine(drive.RootDirectory.FullName, root)));

        /// <summary>The folders that may be a game: those in the roots, and the ones inside where a folder has no program of its own.</summary>
        internal IReadOnlyCollection<FolderListing> FindFolders(IEnumerable<string> roots, IReadOnlyCollection<string> excluded, CancellationToken cancellationToken = default)
        {
            var folders = new ConcurrentDictionary<string, FolderListing>(StringComparer.OrdinalIgnoreCase);
            var inRoots = new ConcurrentBag<FolderListing>();
            InParallel(roots.Where(root => !IsExcluded(root)), cancellationToken, root =>
            {
                foreach (FolderListing folder in new FolderListing(root).Folders)
                    inRoots.Add(folder);
            });

            InParallel(inRoots.Where(folder => !IsExcluded(folder.FullPath)), cancellationToken, inRoot =>
            {
                bool isContainer = ContainerDirectoryNames.Contains(inRoot.Name);
                bool mayBeGame = !IsKnownNonGame(inRoot);
                if (!mayBeGame && !isContainer)
                    return;

                FolderListing folder = mayBeGame ? folders.GetOrAdd(inRoot.FullPath, inRoot) : inRoot;
                if (!isContainer && folder.Files.Any(file => file.IsExecutable))
                    return;

                foreach (FolderListing inner in folder.Folders)
                {
                    if (!IsExcluded(inner.FullPath) && !IsKnownNonGame(inner))
                        folders.TryAdd(inner.FullPath, inner);
                }
            });

            return folders.Values.ToList();

            bool IsExcluded(string path) => excluded.Any(known => IsInside(path, known) || path.Equals(known, StringComparison.OrdinalIgnoreCase));
        }

        internal void FindGames(IEnumerable<FolderListing> folders, Action<GameCandidate> found, CancellationToken cancellationToken = default)
        {
            // A game whose folder holds a folder of the same name is the outer one, so those wait for each other.
            var namesakes = folders
                .GroupBy(folder => GameNameCleaner.RemoveTrailingDomainTag(folder.Name), StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(group => group.Any(IsInUserGameFolder));

            InParallel(namesakes, cancellationToken, group =>
            {
                var games = new List<FolderListing>();
                foreach (FolderListing folder in group.OrderBy(folder => folder.FullPath.Length))
                {
                    if (games.Any(outer => IsInside(folder.FullPath, outer.FullPath)) || JudgeSafely(folder) is not { } game)
                        continue;

                    games.Add(folder);
                    found(game);
                }
            });
        }

        private void InParallel<T>(IEnumerable<T> items, CancellationToken cancellationToken, Action<T> work) =>
            Parallel.ForEach(
                Partitioner.Create(items, EnumerablePartitionerOptions.NoBuffering),
                new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = _workers },
                work);

        private static bool IsInside(string path, string folder) =>
            path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        private static bool IsKnownNonGame(FolderListing folder) =>
            DirectoryBlacklist.Contains(folder.Name) || NonGameSoftwareCatalog.IsNonGameDirectory(folder.Name, folder.FullPath);

        private static bool IsInUserGameFolder(FolderListing folder) =>
            Path.GetFileName(Path.GetDirectoryName(folder.FullPath)) is { } parent && UserGameContainerNames.Contains(parent);

        /// <summary>The game a program belongs to, with the name and folder a scan would give it, or null.</summary>
        internal static GameCandidate? FindGameOf(string executablePath)
        {
            string? folder = Path.GetDirectoryName(executablePath);
            bool isUnreal = false;
            while (folder != null && ProgramFolderNames.Contains(Path.GetFileName(folder)))
            {
                isUnreal |= Path.GetFileName(folder).Equals("Binaries", StringComparison.OrdinalIgnoreCase);
                folder = Path.GetDirectoryName(folder);
            }

            // Unreal keeps the project in a folder of its own beside the engine.
            if (isUnreal && Path.GetDirectoryName(folder) is { } around && Directory.Exists(Path.Combine(around, "Engine")))
                folder = around;

            return Path.GetFileName(folder) is { Length: > 0 } name && !CollectingFolderNames.Contains(name)
                ? JudgeSafely(new FolderListing(folder!))
                : null;
        }

        private static GameCandidate? JudgeSafely(FolderListing folder)
        {
            try
            {
                return Judge(folder);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"  [FOLDER ERROR] {folder.FullPath}: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        /// <summary>The game the folder is, or null.</summary>
        internal static GameCandidate? Judge(FolderListing folder)
        {
            string? rejection =
                IsKnownNonGame(folder) ? "known software" :
                IsDeveloperProject(folder) ? "developer project" :
                IsEmulator(folder) ? "emulator" :
                !folder.FilesWithin(SearchDepth).Any(file => file.IsExecutable) ? "no program" :
                HasElectronOrCefSignals(folder) ? "Electron or CEF" :
                null;

            GameFingerprint fingerprint = default;
            if (rejection is null)
            {
                fingerprint = ComputeGameFingerprint(folder);
                rejection =
                    !fingerprint.HasLocalGameEvidence ? $"no sign of a game (score={fingerprint.Score})" :
                    fingerprint.Score < LowestGameScore ? $"software pattern (score={fingerprint.Score})" :
                    IsDocumentationOrMediaFolder(folder) ? "documents or media" :
                    null;
            }

            if (rejection != null)
            {
                Debug.WriteLine($"  [FOLDER] {folder.FullPath}: {rejection}");
                return null;
            }

            Debug.WriteLine($"  [FOLDER] {folder.FullPath}: game (score={fingerprint.Score}, strong={fingerprint.HasStrongGameSignals})");
            return new GameCandidate(
                GameNameCleaner.RemoveTrailingDomainTag(folder.Name),
                folder.FullPath,
                SourceName,
                HasStrongGameSignals: fingerprint.HasStrongGameSignals);
        }

        private static bool HasElectronOrCefSignals(FolderListing folder)
        {
            HashSet<string> names = NamesOf(folder);
            return names.Any(name => name.EndsWith(".asar", StringComparison.OrdinalIgnoreCase)) ||
                names.Contains("libcef.dll") ||
                names.Contains("icudtl.dat") ||
                names.Contains("v8_context_snapshot.bin") ||
                names.Contains("snapshot_blob.bin") ||
                names.Contains("package.json") ||
                (names.Contains("resources.pak") && folder.Folders.Any(inner => inner.Name.Equals("locales", StringComparison.OrdinalIgnoreCase)));
        }

        private static HashSet<string> NamesOf(FolderListing folder) =>
            folder.Files.Select(file => file.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> StrongEngineDlls = new(StringComparer.OrdinalIgnoreCase)
        {
            "steam_api.dll", "steam_api64.dll",
            "eossdk-win64-shipping.dll",
            "goggameservices.dll", "galaxy.dll",
            "unityplayer.dll",
            "bink2w64.dll", "binkw32.dll",
            "physxdevice64.dll",
        };

        private static readonly HashSet<string> StrongGameAssetDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "textures", "texture", "shaders", "shader", "levels", "maps", "worlds",
            "audio", "sounds", "sound", "music", "meshes", "models", "animations",
            "effects", "particles", "cutscenes", "movies", "savegames"
        };

        private static readonly Dictionary<string, int> GameAssetDirScores = new(StringComparer.OrdinalIgnoreCase)
        {
            ["textures"] = 40,
            ["texture"] = 40,
            ["shaders"] = 30,
            ["shader"] = 30,
            ["levels"] = 40,
            ["maps"] = 35,
            ["worlds"] = 35,
            ["audio"] = 30,
            ["sounds"] = 30,
            ["sound"] = 30,
            ["music"] = 25,
            ["content"] = 35,
            ["assets"] = 20,
            ["meshes"] = 30,
            ["models"] = 25,
            ["animations"] = 20,
            ["save"] = 15,
            ["saves"] = 15,
            ["savegames"] = 20,
            ["effects"] = 25,
            ["particles"] = 25,
            ["cutscenes"] = 30,
            ["movies"] = 20,
            ["localization"] = 15,
        };

        private readonly record struct GameFingerprint(int Score, bool HasLocalGameEvidence, bool HasStrongGameSignals)
        {
            /// <summary>True when nothing an executable says of itself can change the verdict: it only ever adds to these.</summary>
            public bool IsSettled => HasStrongGameSignals && Score >= LowestGameScore;
        }

        private readonly record struct ExecutableIdentity(
            int Score,
            bool HasNameMatch,
            bool HasKnownGamePublisher,
            bool HasUtilityMetadata);

        private static GameFingerprint ComputeGameFingerprint(FolderListing folder)
        {
            if (!folder.IsReadable)
                return default;

            int libraryCount = 0;
            int executableCount = 0;
            bool hasStrongEngineDll = false;
            var executables = new List<FolderFile>();
            foreach (FolderFile file in folder.FilesWithin(SearchDepth))
            {
                if (file.IsLibrary && libraryCount < MostLibraries)
                {
                    libraryCount++;
                    hasStrongEngineDll |= StrongEngineDlls.Contains(file.Name);
                }
                else if (file.IsExecutable && executableCount < MostExecutables)
                {
                    executableCount++;
                    if (!IsUtilityExecutableName(Path.GetFileNameWithoutExtension(file.Name)))
                        executables.Add(file);
                }
                else if (libraryCount == MostLibraries && executableCount == MostExecutables)
                {
                    break;
                }
            }

            HashSet<string> names = NamesOf(folder);
            ILookup<string, FolderFile> byExtension = folder.Files.ToLookup(file => Path.GetExtension(file.Name), StringComparer.OrdinalIgnoreCase);

            int score = 0;
            if (hasStrongEngineDll)
                score += 100;

            bool hasStoreMarker = names.Contains("steam_appid.txt") || names.Any(name =>
                name.StartsWith("goggame-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".info", StringComparison.OrdinalIgnoreCase));
            if (hasStoreMarker)
                score += 80;

            if (names.Contains("crashreportclient.exe") || names.Contains("unrealcrashandler64.exe"))
                score += 60;

            score += libraryCount switch
            {
                0 => -10,
                1 => -25,
                <= 3 => 5,
                <= 10 => 25,
                _ => 45,
            };

            bool hasLargeGamePak = byExtension[".pak"].Any(file =>
                !file.Name.Equals("resources.pak", StringComparison.OrdinalIgnoreCase) &&
                !file.Name.StartsWith("chrome_", StringComparison.OrdinalIgnoreCase) &&
                file.Size > 1024 * 1024);
            if (hasLargeGamePak)
                score += 40;

            bool hasFmodBank = byExtension.Contains(".bank");
            bool hasWwiseBank = byExtension.Contains(".wem") || byExtension.Contains(".bnk");
            if (hasFmodBank)
                score += 50;
            if (hasWwiseBank)
                score += 50;

            bool hasTextureSet = byExtension[".dds"].Count() >= 3;
            if (hasTextureSet)
                score += 35;

            int soundCount = byExtension[".ogg"].Count() + byExtension[".wav"].Count();
            score += soundCount >= 5 ? 25 : soundCount >= 2 ? 10 : 0;

            bool hasSaveGame = byExtension.Contains(".sav");
            if (hasSaveGame)
                score += 15;

            foreach (string extension in new[] { ".dat", ".bin" })
            {
                if (byExtension[extension].Any(file => file.Size > 50L * 1024 * 1024))
                    score += 25;
            }

            int programsInFolders = 0;
            bool hasStrongGameAssetDirectory = false;
            foreach (FolderListing inner in folder.Folders)
            {
                // Unity keeps a game's data in "GameName_Data".
                if (inner.Name.EndsWith("_Data", StringComparison.OrdinalIgnoreCase))
                {
                    score += 60;
                    continue;
                }

                if (inner.Name.Equals("Binaries", StringComparison.OrdinalIgnoreCase))
                    score += 35;

                if (GameAssetDirScores.TryGetValue(inner.Name, out int bonus))
                {
                    score += bonus;
                    hasStrongGameAssetDirectory |= StrongGameAssetDirectoryNames.Contains(inner.Name);
                }

                programsInFolders += inner.Files.Count(file => file.IsExecutable);
            }

            int librariesInFolders = Math.Max(0, libraryCount - byExtension[".dll"].Count());
            bool hasRuntimeInFolders = librariesInFolders >= 4 || libraryCount >= 8;
            // Several programs in folders and hardly a library: a service, unless a program bears the folder's name.
            int servicePenalty = hasRuntimeInFolders ? 0 : programsInFolders >= 3 ? 20 : programsInFolders >= 2 && libraryCount <= 2 ? 15 : 0;

            bool hasAnyGameAsset = byExtension.Contains(".pak") || hasFmodBank || hasWwiseBank ||
                byExtension.Contains(".dds") || soundCount > 0 || hasSaveGame;
            bool hasGameAssetFile = hasLargeGamePak || hasFmodBank || hasWwiseBank || hasTextureSet || hasSaveGame;
            bool isInUserGameFolder = IsInUserGameFolder(folder);

            var identity = new ExecutableIdentity();
            GameFingerprint fingerprint = Weigh(identity);
            if (fingerprint.IsSettled)
                return fingerprint;

            // Opens one executable after the other, until the verdict stands.
            string[] folderWords = WordsOf(folder.Name);
            foreach (FolderFile executable in executables
                .OrderByDescending(file => file.Folder == folder.FullPath)
                .ThenByDescending(file => file.Size)
                .Take(MostExecutablesOpened))
            {
                identity = AskExecutable(executable, isInRoot: executable.Folder == folder.FullPath, folderWords, identity);
                fingerprint = Weigh(identity);
                if (fingerprint.IsSettled)
                    break;
            }

            return fingerprint;

            GameFingerprint Weigh(ExecutableIdentity program)
            {
                int total = score + program.Score;
                if (program.Score < 25)
                    total -= servicePenalty;
                if (!hasAnyGameAsset && total < 60)
                    total -= 20;

                bool hasEvidence = hasStrongEngineDll || hasStoreMarker || hasGameAssetFile || hasStrongGameAssetDirectory ||
                    program.HasKnownGamePublisher || (isInUserGameFolder && program.HasNameMatch);
                if (program.HasUtilityMetadata && !hasEvidence)
                    total -= 30;

                bool hasStrongSignals = hasStrongEngineDll || hasStoreMarker || hasGameAssetFile ||
                    (hasStrongGameAssetDirectory && total >= 40) ||
                    (program.HasKnownGamePublisher && total >= 35);
                return new GameFingerprint(total, hasEvidence, hasStrongSignals);
            }
        }

        private static ExecutableIdentity AskExecutable(FolderFile executable, bool isInRoot, string[] folderWords, ExecutableIdentity before)
        {
            int nameScore = ScoreSharedWords(folderWords, WordsOf(Path.GetFileNameWithoutExtension(executable.Name)), exactBonus: 25);
            int metadataScore = 0;
            int score = (isInRoot ? 10 : 0) + nameScore;
            bool hasPublisher = false;
            bool isUtility = false;

            try
            {
                var info = FileVersionInfo.GetVersionInfo(executable.FullPath);
                string metadata = Normalize(string.Join(' ', new[]
                {
                    info.ProductName,
                    info.FileDescription,
                    info.InternalName,
                    info.OriginalFilename,
                    info.CompanyName
                }.Where(value => !string.IsNullOrWhiteSpace(value))));

                if (metadata.Length > 0 && !IsUtilityExecutableName(metadata))
                {
                    metadataScore = ScoreSharedWords(folderWords, WordsOf(metadata), exactBonus: 35);
                    score += 10 + metadataScore;
                }
                else
                {
                    isUtility = metadata.Length > 0;
                }

                hasPublisher = LooksLikeGamePublisher(info.CompanyName);
                if (hasPublisher)
                    score += 15;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            score = Math.Min(score, 75);
            bool isBest = score > before.Score;
            return new ExecutableIdentity(
                isBest ? score : before.Score,
                isBest ? nameScore > 0 || metadataScore > 0 : before.HasNameMatch,
                before.HasKnownGamePublisher || hasPublisher,
                before.HasUtilityMetadata || isUtility);
        }

        private static int ScoreSharedWords(string[] folderWords, string[] words, int exactBonus)
        {
            int shared = folderWords.Count(words.Contains);
            if (shared == 0)
                return 0;

            return Math.Min(shared * 8 + (shared == folderWords.Length ? exactBonus : 0), exactBonus + 30);
        }

        private static readonly HashSet<string> StopWords = new()
        {
            "the", "and", "of", "for", "game", "launcher", "app", "application",
            "tm", "r", "x64", "x86", "win64", "win32", "exe"
        };

        private static string[] WordsOf(string text) =>
            Normalize(text)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(word => word.Length >= 2 && !StopWords.Contains(word))
                .Distinct()
                .ToArray();

        private static string Normalize(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            string normalized = CamelCaseBoundary().Replace(value, " ");
            normalized = BareTrademark().Replace(normalized, " ");
            return NonWord().Replace(normalized, " ").ToLowerInvariant().Trim();
        }

        [GeneratedRegex(@"(?<=[a-z])(?=[A-Z])")]
        private static partial Regex CamelCaseBoundary();

        [GeneratedRegex(@"\b(tm|r)\b", RegexOptions.IgnoreCase)]
        private static partial Regex BareTrademark();

        [GeneratedRegex(@"[^\p{L}\p{N}]+")]
        private static partial Regex NonWord();

        private static readonly string[] GamePublishers =
        {
            "electronic arts", "ea", "maxis", "ubisoft", "valve", "capcom",
            "bethesda", "rockstar", "square enix", "sega", "bandai namco",
            "2k", "cd projekt", "paradox", "devolver", "riot games"
        };

        private static bool LooksLikeGamePublisher(string? companyName)
        {
            string normalized = Normalize(companyName);
            return GamePublishers.Any(publisher => normalized.Contains(publisher, StringComparison.Ordinal));
        }

        private static readonly string[] UtilityTerms =
        {
            "setup", "install", "installer", "uninstall", "cleanup", "touchup",
            "crash", "report", "redist", "vcredist", "directx", "dxsetup",
            "helper", "service", "daemon", "updater", "repair", "activation"
        };

        private static bool IsUtilityExecutableName(string name)
        {
            string normalized = Normalize(name);
            return UtilityTerms.Any(term => normalized.Contains(term, StringComparison.Ordinal));
        }

        private static readonly string[] DeveloperFolderNames =
        {
            "src", "lib", "test", "tests", "docs", ".git", ".vs", "node_modules", "packages"
        };

        private static bool IsDeveloperProject(FolderListing folder) =>
            folder.Folders.Count(inner => DeveloperFolderNames.Contains(inner.Name, StringComparer.OrdinalIgnoreCase)) >= 3;

        private static readonly string[] EmulatorNames =
        {
            "bluestacks", "nox", "ldplayer", "memu", "dolphin",
            "rpcs3", "cemu", "yuzu", "ryujinx", "pcsx2", "epsxe",
            "duckstation", "retroarch", "ppsspp"
        };

        private static readonly string[] EmulatorFileTerms = { "com.bluestacks", "noxplayer", "androidemulator" };

        private static bool IsEmulator(FolderListing folder) =>
            EmulatorNames.Any(emulator => folder.Name.Contains(emulator, StringComparison.OrdinalIgnoreCase)) ||
            folder.Files.Any(file => EmulatorFileTerms.Any(term => file.Name.Contains(term, StringComparison.OrdinalIgnoreCase)));

        private static bool IsDocumentationOrMediaFolder(FolderListing folder)
        {
            int total = 0;
            int documentsAndMedia = 0;
            int programs = 0;
            foreach (FolderFile file in folder.FilesWithin(int.MaxValue).Take(750))
            {
                total++;
                switch (Path.GetExtension(file.Name).ToLowerInvariant())
                {
                    case ".pdf" or ".txt" or ".docx" or ".md" or ".mp3" or ".mp4" or ".avi" or ".mkv" or ".jpg" or ".png":
                        documentsAndMedia++;
                        break;
                    case ".exe":
                        programs++;
                        break;
                }
            }

            return total > 0 && (double)documentsAndMedia / total > 0.7 && programs < 3;
        }
    }
}

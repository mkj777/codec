using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;

namespace Codec.Services.Scanning
{
    /// <summary>
    /// Heuristic executable detection funnel for identifying the correct game launcher
    /// within a game's installation directory.
    /// </summary>
    internal static class ExecutableDetector
    {
        private readonly record struct Program(string Path, long Size);

        /// <summary>
        /// The program that starts the game: the best rated of all programs in the folder, or empty
        /// when there is none.
        /// </summary>
        public static string ExecuteDetectionFunnel(string gameFolderPath, string gameName)
        {
            if (!Directory.Exists(gameFolderPath))
                return "";

            List<Program> programs = FindPrograms(gameFolderPath).Where(program => !IsExcluded(program.Path)).ToList();
            if (programs.Count == 0)
                return "";

            long largestSize = programs.Max(program => program.Size);
            List<string> best = programs
                .OrderByDescending(program => CalculateHeuristicScore(program, gameName, gameFolderPath, largestSize))
                .Take(3)
                .Select(program => program.Path)
                .ToList();

            // Anti-cheat only lets a game run that its launcher started.
            string? launcher = best.Find(path => Path.GetFileNameWithoutExtension(path).Contains("launcher", StringComparison.OrdinalIgnoreCase));
            return launcher != null && DetectAntiCheat(gameFolderPath) ? launcher : best[0];
        }

        private static IEnumerable<Program> FindPrograms(string folder) =>
            new FileSystemEnumerable<Program>(
                folder,
                (ref FileSystemEntry entry) => new Program(entry.ToFullPath(), entry.Length),
                new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 32, AttributesToSkip = 0, BufferSize = 16 * 1024 })
            {
                ShouldIncludePredicate = (ref FileSystemEntry entry) =>
                    !entry.IsDirectory && entry.FileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            };

        private static bool IsExcluded(string exePath)
        {
            var fileName = Path.GetFileName(exePath).ToLowerInvariant();
            var directory = Path.GetDirectoryName(exePath)?.ToLowerInvariant() ?? "";

            var excludedKeywords = new[]
            {
                "uninstall", "unins", "setup", "redist", "dxsetup", "vcredist", "dotnet",
                "crashreporter", "crashhandler", "unitycrashhandler", "crashpad",
                "activation", "support", "easyanticheat_setup",
                "eaanticheat.installer", "prereq", "directx", "battleye"
            };

            if (excludedKeywords.Any(kw => fileName.Contains(kw)))
                return true;

            var excludedDirs = new[] { "redist", "_commonredist", "support", "directx", "prerequisites", "installers", "tools", "docs" };
            if (excludedDirs.Any(dir => directory.Contains(dir)))
                return true;

            return false;
        }

        private static int CalculateHeuristicScore(Program program, string gameName, string gameFolderPath, long largestSize)
        {
            int score = 0;
            string exePath = program.Path;
            var fileName = Path.GetFileNameWithoutExtension(exePath);
            var fileNameLower = fileName.ToLowerInvariant();
            var gameNameLower = gameName.ToLowerInvariant();
            var directory = Path.GetDirectoryName(exePath) ?? "";
            var relativePath = exePath.Replace(gameFolderPath, "").ToLowerInvariant();
            var isRootDirectory = directory == gameFolderPath;

            // === POSITIVE FACTORS ===

            // CRITICAL PRIORITY: Launcher in Root Directory (+60)
            if (fileNameLower.Contains("launcher") && isRootDirectory)
            {
                score += 60;
            }

            // Title Match (+50): Fuzzy matching with Levenshtein distance
            double similarity = CalculateSimilarity(fileNameLower, gameNameLower);
            if (similarity > 0.8) score += 50;
            else if (similarity > 0.6) score += 30;
            else if (similarity > 0.4) score += 15;

            // Engine Build Suffix (+40): -shipping.exe (Unreal Engine)
            if (fileNameLower.EndsWith("-shipping"))
                score += 40;

            // "Launcher" Keyword (+35): Often the correct entry point
            if (fileNameLower.Contains("launcher") && !isRootDirectory)
                score += 35;

            // Architecture Match (+30): x64/win64 on 64-bit system
            if (Environment.Is64BitOperatingSystem)
            {
                bool hasX64InName = fileNameLower.Contains("x64") || fileNameLower.Contains("win64") || fileNameLower.Contains("64bit");
                bool hasX64InPath = relativePath.Contains(@"\x64\") || relativePath.Contains(@"\x64vk\") || relativePath.Contains(@"win64");

                if (hasX64InName || hasX64InPath)
                    score += 30;
            }

            // "Game" Keyword (+20)
            if (fileNameLower.Contains("game"))
                score += 20;

            // Root Directory (+10)
            if (isRootDirectory)
                score += 10;

            // Standard Engine Directory (+40)
            if (relativePath.Contains(@"\binaries\win64") || relativePath.Contains(@"\bin\") || relativePath.Contains(@"\x64\"))
                score += 40;

            // Largest File Size (+25)
            if (program.Size == largestSize) score += 25;
            else if (program.Size > 50 * 1024 * 1024) score += 15;
            else if (program.Size > 10 * 1024 * 1024) score += 10;

            // === NEGATIVE FACTORS ===

            // "Editor" Keyword (-100)
            if (fileNameLower.Contains("editor"))
                score -= 100;

            // Generic Engine Names (-20)
            var genericNames = new[] { "ue4game", "unityplayer", "unitycrashandler" };
            if (genericNames.Any(name => fileNameLower == name))
                score -= 20;

            // Render API in Path (-10)
            var renderApiMarkers = new[] { "vk", "vulkan", "gl", "opengl", "dx11", "dx12" };
            if (renderApiMarkers.Any(api => relativePath.Contains(api)))
                score -= 10;

            // Config/Update Launchers in Tools/Utils directories (-20)
            if (fileNameLower.Contains("launcher") && (relativePath.Contains("tools") || relativePath.Contains("utils") || relativePath.Contains("config")))
                score -= 20;

            return score;
        }

        private static double CalculateSimilarity(string source, string target)
            => Helpers.StringSimilarity.Calculate(source, target);

        private static bool DetectAntiCheat(string gameFolderPath)
        {
            try
            {
                var subDirs = Directory.GetDirectories(gameFolderPath, "*", SearchOption.TopDirectoryOnly);
                return subDirs.Any(dir => dir.ToLowerInvariant().Contains("easyanticheat") || dir.ToLowerInvariant().Contains("battleye"));
            }
            catch { return false; }
        }
    }
}

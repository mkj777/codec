using System;
using System.IO;

namespace Codec.Services.Storage
{
    /// <summary>
    /// The one place that knows where Sundown keeps its data. Everything that reads or writes the
    /// app data folder resolves it here, so a test host can redirect all of it at once.
    /// </summary>
    public static class AppDataPaths
    {
        private static string? _override;

        // Evaluated once, on the first access without a redirect. The guard does not depend on the
        // redirect being armed: a test host that forgets it is still caught, because the xunit
        // assemblies are loaded in it and never in production.
        private static readonly Lazy<bool> UnderTestHost = new(() =>
            Array.Exists(AppDomain.CurrentDomain.GetAssemblies(),
                assembly => assembly.GetName().Name?.StartsWith("xunit", StringComparison.OrdinalIgnoreCase) == true));

        /// <summary>The guard: true when a test host has no redirect and so would reach the real folder.</summary>
        internal static bool WouldReachRealRoot(string? redirected, bool underTestHost)
            => redirected is null && underTestHost;

        /// <summary>%LOCALAPPDATA%/Codec Game Library, unless a test host redirected it.</summary>
        public static string Root
        {
            get
            {
                string? redirected = _override;
                if (redirected is not null)
                    return redirected;

                if (WouldReachRealRoot(redirected, UnderTestHost.Value))
                    throw new InvalidOperationException(
                        "A test resolved the real app data folder. Tests must run against the redirected root.");

                return RealRoot;
            }
        }

        /// <summary>True only in a test host that redirected <see cref="Root"/>.</summary>
        internal static bool IsRedirected => _override is not null;

        private static string RealRoot => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            LibraryStorageService.AppDataFolderName);

        /// <summary>Points <see cref="Root"/> at another folder, for measuring runs started with --data-dir.</summary>
        public static void Redirect(string root)
        {
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            Directory.CreateDirectory(full);
            _override = full;
        }

        /// <summary>Test hosts only: redirects <see cref="Root"/>.</summary>
        internal static void RedirectForTests(string root)
        {
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            string real = Path.TrimEndingDirectorySeparator(Path.GetFullPath(RealRoot));
            if (full.Equals(real, StringComparison.OrdinalIgnoreCase) ||
                full.StartsWith(real + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Tests must not redirect app data to the real folder.");
            }

            _override = full;
        }
    }
}

using System.Runtime.CompilerServices;
using Codec.Services.Storage;
using Xunit;

namespace Codec.Tests
{
    /// <summary>
    /// Runs before any test. Points every app data path at a throwaway folder and arms the guard in
    /// <see cref="AppDataPaths"/>, so no test can read or overwrite the user's real library.
    /// </summary>
    internal static class TestAppData
    {
        public static string Root { get; private set; } = "";

        [ModuleInitializer]
        internal static void Init()
        {
            Root = Path.Combine(Path.GetTempPath(), "codec-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            AppDataPaths.RedirectForTests(Root);

            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                try { Directory.Delete(Root, recursive: true); }
                catch { /* best effort: it is a temp folder */ }
            };
        }
    }

    public sealed class TestAppDataTests
    {
        [Fact]
        public void StoragePath_IsUnderTheTempRoot_NotTheRealAppData()
        {
            string path = Path.GetFullPath(new LibraryStorageService().GetLibraryPathForDiagnostics());
            string real = Path.GetFullPath(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                LibraryStorageService.AppDataFolderName));

            Assert.StartsWith(Path.GetFullPath(TestAppData.Root), path, StringComparison.OrdinalIgnoreCase);
            Assert.False(path.StartsWith(real, StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void ResetValidation_AcceptsTheRedirectedTempRoot()
        {
            Assert.Equal(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(TestAppData.Root)),
                AppResetService.GetValidatedAppDataDirectory());
        }

        [Fact]
        public void RedirectingToTheRealFolder_IsRefused()
        {
            string real = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                LibraryStorageService.AppDataFolderName);

            Assert.Throws<InvalidOperationException>(() => AppDataPaths.RedirectForTests(real));
        }
    }
}

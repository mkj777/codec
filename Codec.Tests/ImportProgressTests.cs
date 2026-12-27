using Codec.Notices;
using Codec.Services.Importing;
using Xunit;

namespace Codec.Tests
{
    [Trait("Story", "US-090")]
    [Trait("QA", "UI-007")]
    public sealed class ImportProgressTests
    {
        private static GameImportStatusSnapshot Status(bool scanning, int queued, int processing, int added) =>
            new(true, scanning, string.Empty, queued, processing, added, 0, 0);

        [Fact]
        public void WhileTheScanStillLooks_ItSaysSoInsteadOfAdding()
        {
            var progress = new ImportProgress();

            ImportActivity activity = progress.Update(Status(scanning: true, 0, 0, 0));

            Assert.Equal("Looking for games", activity.Text);
            Assert.Null(activity.Percent);
        }

        [Fact]
        public void OnceGamesAreQueued_ItAddsThemWithAPercentage()
        {
            var progress = new ImportProgress();

            ImportActivity activity = progress.Update(Status(scanning: false, queued: 3, processing: 1, added: 4));

            Assert.Equal("Adding games", activity.Text);
            Assert.Equal(50d, activity.Percent);
        }

        [Fact]
        public void ThePercentageNeverMovesBackWhenMoreGamesAreFound()
        {
            var progress = new ImportProgress();
            progress.Update(Status(scanning: true, queued: 1, processing: 0, added: 9));

            ImportActivity later = progress.Update(Status(scanning: true, queued: 20, processing: 0, added: 9));

            Assert.True(later.Percent >= 90d);
        }

        [Fact]
        public void WhenTheWorkEnds_ItShowsNothing()
        {
            var progress = new ImportProgress();
            progress.Update(Status(scanning: false, queued: 1, processing: 0, added: 1));

            ImportActivity ended = progress.Update(new GameImportStatusSnapshot(false, false, string.Empty, 0, 0, 2, 0, 0));

            Assert.Equal(string.Empty, ended.Text);
            Assert.Null(ended.Percent);
        }
    }
}

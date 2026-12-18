using Avalonia.Headless;
using TypeDitor.View.Dialogs.Project;

namespace TypeDitorTest;

[Collection("Avalonia UI")]
public class StartupProgressTests
{
    [Fact]
    public async Task AlreadyVisibleStartupProgressCanWaitForItsFirstFrame()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(DockAutoHideTests.TestAppBuilder));
        await session.Dispatch(async () =>
        {
            var progress = new OpenProjectProgressDialog();
            try
            {
                Task firstFrame = null;
                progress.Opened += (_, _) => firstFrame = progress.ShowAndWaitForFirstFrameAsync();
                progress.Show();
                Assert.NotNull(firstFrame);
                await firstFrame;
                Assert.True(progress.IsVisible);
            }
            finally
            {
                progress.Close();
            }
        }, CancellationToken.None);
    }
}

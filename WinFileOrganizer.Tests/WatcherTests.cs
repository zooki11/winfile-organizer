using WinFileOrganizer.Core;
using Xunit;

namespace WinFileOrganizer.Tests;

public sealed class WatcherTests
{
    [Fact]
    public async Task Watcher_waits_for_exclusive_writer_and_coalesces_events()
    {
        if (!OperatingSystem.IsWindows()) return; // Windows sharing violations are the contract under test.
        var directory = Path.Combine(Path.GetTempPath(), "WinFileOrganizer.Watcher-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, "incoming.txt");
        var done = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var deliveries = 0;
        try
        {
            using var watcher = new FolderWatcherService(async (path, token) =>
            {
                if (!string.Equals(path, file, StringComparison.OrdinalIgnoreCase)) return;
                Interlocked.Increment(ref deliveries);
                done.TrySetResult(await File.ReadAllBytesAsync(path, token));
            });
            watcher.Start([directory]);
            Assert.True(watcher.IsRunning);
            using (var writer = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                writer.WriteByte(42);
                writer.Flush();
                // Give a callback time to encounter the sharing violation before finishing the file.
                await Task.Delay(TimeSpan.FromMilliseconds(850));
                Assert.Equal(0, Volatile.Read(ref deliveries));
                writer.WriteByte(24);
            }
            Assert.Equal(new byte[] { 42, 24 }, await done.Task.WaitAsync(TimeSpan.FromSeconds(15)));
            await Task.Delay(TimeSpan.FromMilliseconds(850));
            Assert.Equal(1, Volatile.Read(ref deliveries));
            watcher.Stop();
            Assert.False(watcher.IsRunning);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

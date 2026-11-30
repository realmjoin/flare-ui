using Xunit;

namespace Flare.Tests;

public class LoadingToastHandleTests
{
    private static LoadingToastHandle Start(Action notify, int delayMs = 0) =>
        new("Uploading", _ => { }, _ => { }, notify, delayMs);

    [Fact]
    public void Update_notifies_only_when_message_or_progress_change()
    {
        var notifications = 0;
        var handle = Start(() => notifications++);

        handle.Update(progress: 10);
        handle.Update(progress: 10);
        handle.Update("Uploading", progress: 10);
        handle.Update("Almost done", progress: 10);
        handle.Update("Almost done", progress: 10);
        handle.Update(); // keeps the message, back to indeterminate

        Assert.Equal(3, notifications);
        Assert.Equal("Almost done", handle.State.Message);
        Assert.Null(handle.State.Progress);
    }

    [Fact]
    public void Update_before_the_toast_appears_does_not_notify_but_is_kept()
    {
        var notifications = 0;
        using var handle = Start(() => notifications++, delayMs: 60_000);

        handle.Update("Still waiting", progress: 40);

        Assert.Equal(0, notifications);
        Assert.Equal("Still waiting", handle.State.Message);
        Assert.Equal(40, handle.State.Progress);
    }
}

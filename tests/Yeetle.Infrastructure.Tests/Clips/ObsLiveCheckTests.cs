using Yeetle.Infrastructure.Clips;

namespace Yeetle.Infrastructure.Tests.Clips;

// Live or not, from OBS's log of the run (#141).
public class ObsLiveCheckTests
{
    private const string Start = "21:02:11.120: ==== Streaming Start ===============================================\n";
    private const string Stop = "22:40:03.004: ==== Streaming Stop ================================================\n";
    private const string Recording = "21:05:00.000: ==== Recording Start ===============================================\n";

    [Fact]
    public void A_stream_started_and_not_stopped_is_live() =>
        Assert.True(ObsLiveCheck.IsStreaming("OBS 31.0.0\n" + Start + Recording));

    [Fact]
    public void A_stopped_stream_is_not_live() => Assert.False(ObsLiveCheck.IsStreaming(Start + Stop));

    [Fact]
    public void A_second_stream_after_one_stopped_is_live() => Assert.True(ObsLiveCheck.IsStreaming(Start + Stop + Start));

    [Fact]
    public void Recording_and_the_replay_buffer_are_read_too()
    {
        const string recording = "21:05:00.000: ==== Recording Start ===============================================\n";
        const string replay = "21:06:00.000: ==== Replay Buffer Start ===========================================\n";
        const string replayStop = "23:00:00.000: ==== Replay Buffer Stop ============================================\n";

        Assert.Equal(new ObsState(Streaming: false, Recording: true, ReplayBuffer: true), ObsLiveCheck.Read(recording + replay));
        Assert.Equal(new ObsState(Streaming: true, Recording: false, ReplayBuffer: false), ObsLiveCheck.Read(Start + replay + replayStop));
    }

    [Fact]
    public void Recording_alone_is_not_live() => Assert.False(ObsLiveCheck.IsStreaming("OBS 31.0.0\n" + Recording));
}

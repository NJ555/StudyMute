using System.Threading;
using System.Threading.Tasks;
using Moq;
using StudyMute.Core.Interfaces;
using StudyMute.Infrastructure.Audio;
using StudyMute.Infrastructure.Services;
using Xunit;

namespace StudyMute.Tests;

public class AudioCoordinatorServiceTests
{
    private readonly Mock<IAudioSessionMonitor> _monitorMock;
    private readonly Mock<IVolumeControlService> _volumeServiceMock;
    private readonly Mock<IActivityEngine> _activityEngineMock;
    private readonly CoreAudioSessionResolver _resolver;
    private readonly AudioCoordinatorService _sut;

    public AudioCoordinatorServiceTests()
    {
        _monitorMock = new Mock<IAudioSessionMonitor>();
        _volumeServiceMock = new Mock<IVolumeControlService>();
        _activityEngineMock = new Mock<IActivityEngine>();
        
        // Resolver does not touch hardware in ctor, safe to instantiate natively
        _resolver = new CoreAudioSessionResolver(); 
        
        _sut = new AudioCoordinatorService(
            _monitorMock.Object,
            _volumeServiceMock.Object,
            _resolver,
            _activityEngineMock.Object);
    }

    [Fact]
    public async Task StartAsync_ShouldSetIsRunningToTrue()
    {
        await _sut.StartAsync(CancellationToken.None);
        Assert.True(_sut.IsRunning);
    }

    [Fact]
    public async Task Start_Stop_Start_Should_ResetRunningToken()
    {
        // 1. Initial Start
        await _sut.StartAsync(CancellationToken.None);
        Assert.True(_sut.IsRunning);

        // 2. Stop 
        _sut.Stop();
        Assert.False(_sut.IsRunning);

        // 3. Restart successfully
        await _sut.StartAsync(CancellationToken.None);
        Assert.True(_sut.IsRunning);
    }

    [Fact]
    public async Task DoubleStart_ShouldBeIdempotent()
    {
        await _sut.StartAsync(CancellationToken.None);
        // Repeated start should early exit and not throw
        await _sut.StartAsync(CancellationToken.None);
        
        Assert.True(_sut.IsRunning);
    }

    [Fact]
    public void DoubleStop_ShouldBeIdempotent()
    {
        // Initial stop (when not even running)
        _sut.Stop();
        // Repeated stop
        _sut.Stop();
        
        Assert.False(_sut.IsRunning);
    }

    [Fact]
    public async Task Start_Stop_Repeatedly_ShouldNotCrash()
    {
        for (int i = 0; i < 50; i++)
        {
            await _sut.StartAsync(CancellationToken.None);
            Assert.True(_sut.IsRunning, $"Failed on iteration {i} (Start)");
            
            _sut.Stop();
            Assert.False(_sut.IsRunning, $"Failed on iteration {i} (Stop)");
        }
    }
}

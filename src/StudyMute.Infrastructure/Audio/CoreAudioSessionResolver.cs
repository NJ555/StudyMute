using NAudio.CoreAudioApi;
using Serilog;

namespace StudyMute.Infrastructure.Audio;

/// <summary>
/// Resolves and caches AudioSessionControl objects keyed by SessionIdentifier.
/// Thread-safe via ReaderWriterLockSlim.
/// </summary>
public sealed class CoreAudioSessionResolver : IDisposable
{
    private readonly Dictionary<string, AudioSessionControl> _cache = new();
    private readonly ReaderWriterLockSlim _lock = new(LockRecursionPolicy.NoRecursion);
    private bool _disposed;

    public void AddOrUpdate(AudioSessionControl session)
    {
        try
        {
            string sessionId = session.GetSessionIdentifier;
            _lock.EnterWriteLock();
            _cache[sessionId] = session;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "CoreAudioSessionResolver: failed to cache session");
        }
        finally
        {
            if (_lock.IsWriteLockHeld) _lock.ExitWriteLock();
        }
    }

    public void Remove(string sessionId)
    {
        _lock.EnterWriteLock();
        try   { _cache.Remove(sessionId); }
        finally { _lock.ExitWriteLock(); }
    }

    public bool TryResolve(string sessionId, out AudioSessionControl? session)
    {
        _lock.EnterReadLock();
        try   { return _cache.TryGetValue(sessionId, out session); }
        finally { _lock.ExitReadLock(); }
    }

    public IReadOnlyList<string> GetAllSessionIds()
    {
        _lock.EnterReadLock();
        try   { return _cache.Keys.ToList(); }
        finally { _lock.ExitReadLock(); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lock.EnterWriteLock();
        try   
        { 
            foreach (var session in _cache.Values)
            {
                try { System.Runtime.InteropServices.Marshal.ReleaseComObject(session); } catch { }
            }
            _cache.Clear(); 
        }
        finally
        {
            _lock.ExitWriteLock();
            _lock.Dispose();
        }
    }
}

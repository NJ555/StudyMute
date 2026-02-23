using System.Collections.Concurrent;
using NAudio.CoreAudioApi;
using Serilog;
using StudyMute.Core.Interfaces;
using StudyMute.Core.Models;

namespace StudyMute.Infrastructure.Audio;

public sealed record SessionVolumeState(float OriginalVolume)
{
    public bool IsModified { get; set; } = false;
}

public sealed class VolumeControlService : IVolumeControlService, IDisposable
{
    private readonly CoreAudioSessionResolver _resolver;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _activeFades = new();
    private readonly ConcurrentDictionary<string, SessionVolumeState> _sessionStates = new();
    
    // Fine-grained locking per session instead of a single global lock causing thread contention
    private readonly ConcurrentDictionary<string, object> _sessionLocks = new();
    
    private bool _disposed;

    public VolumeControlService(CoreAudioSessionResolver resolver)
    {
        _resolver = resolver;
    }

    private object GetSessionLock(string sessionId) => _sessionLocks.GetOrAdd(sessionId, _ => new object());

    public float GetCurrentVolume(string sessionId)
    {
        if (_resolver.TryResolve(sessionId, out var ctrl) && ctrl != null)
        {
            try
            {
                if (ctrl.SimpleAudioVolume == null)
                {
                    Log.Warning("GetCurrentVolume: SimpleAudioVolume is null for Session={SessionId} — session may not support per-app volume", sessionId);
                    return -1f; // sentinel: skip fade for this session
                }
                return ctrl.SimpleAudioVolume.Volume;
            }
            catch (System.Runtime.InteropServices.COMException ex)
            {
                Log.Warning(ex, "GetCurrentVolume COMException Session={SessionId}", sessionId);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "GetCurrentVolume failed Session={SessionId}", sessionId);
            }
        }
        return -1f; // can't read volume — skip
    }

    public void SnapshotOriginalVolume(string sessionId)
    {
        float current = GetCurrentVolume(sessionId);
        if (current < 0f) return; // SimpleAudioVolume unavailable for this session
        
        // Only ever write to the registry if it doesn't exist to guarantee we never overwrite with a modified volume
        if (_sessionStates.TryAdd(sessionId, new SessionVolumeState(current)))
            Log.Debug("Snapshotted Session={SessionId} vol={Vol:F2}", sessionId, current);
    }

    public void SetVolume(string sessionId, float volume)
    {
        TrySetVolume(sessionId, volume);
    }

    public async Task FadeAsync(string sessionId, float targetVolume, FadeSettings settings, CancellationToken ct)
    {
        if (_activeFades.TryRemove(sessionId, out var old))
        {
            old.Cancel();
            old.Dispose();
        }

        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _activeFades[sessionId] = cts;

        try
        {
            float start = GetCurrentVolume(sessionId);
            if (start < 0f)
            {
                Log.Warning("FadeAsync: skipping Session={SessionId} — SimpleAudioVolume unavailable", sessionId);
                return;
            }
            if (Math.Abs(start - targetVolume) < 0.001f)
                return;

            int steps = Math.Max(1, settings.DurationMs / 16);

            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(16));

            for (int i = 1; i <= steps; i++)
            {
                if (cts.Token.IsCancellationRequested)
                    break;

                bool ticked;
                try
                {
                    ticked = await timer.WaitForNextTickAsync(cts.Token)
                                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (!ticked)
                    break;

                float t = (float)i / steps;
                float eased = settings.Mode == InterpolationMode.EaseInOut
                                ? EaseInOut(t)
                                : t;

                float vol = start + (targetVolume - start) * eased;

                // Final check before hitting COM boundary
                if (cts.Token.IsCancellationRequested) break;

                if (!TrySetVolume(sessionId, vol))
                    break;
            }

            if (!cts.Token.IsCancellationRequested)
                TrySetVolume(sessionId, targetVolume);
        }
        catch (Exception ex)
        {
            if (ex is not OperationCanceledException)
                Log.Warning(ex, "FadeAsync error Session={SessionId}", sessionId);
        }
        finally
        {
            // CRITICAL BUG FIX: Only remove the dictionary entry if it is EXACTLY the same CTS instance
            // that this method created. Otherwise, an overlapping concurrent FadeAsync could have just 
            // replaced it in the dictionary and we will accidentally delete the new fade's CTS tracker.
            var kvp = new KeyValuePair<string, CancellationTokenSource>(sessionId, cts);
            ((ICollection<KeyValuePair<string, CancellationTokenSource>>)_activeFades).Remove(kvp);
            
            cts.Dispose();
        }
    }

    public void RestoreOriginalVolume(string sessionId)
    {
        // Cancel any in-progress fade first
        if (_activeFades.TryRemove(sessionId, out var cts))
        {
            cts.Cancel();
            cts.Dispose();
        }

        if (_sessionStates.TryGetValue(sessionId, out var state) && state.IsModified)
        {
            TrySetVolume(sessionId, state.OriginalVolume, isRestore: true);
            // Do NOT remove the snapshot — keep it so subsequent fade/restore
            // cycles (second, third play etc.) can always restore to the same
            // original volume.
            
            Log.Debug("Restored Session={SessionId} vol={Vol:F2}", sessionId, state.OriginalVolume);
        }
    }

    public void RestoreAllOriginalVolumes()
    {
        foreach (var sessionId in _sessionStates.Keys.ToList())
            RestoreOriginalVolume(sessionId);
    }

    private bool TrySetVolume(string sessionId, float volume, bool isRestore = false)
    {
        float clamped = Math.Clamp(volume, 0f, 1f);

        if (!_resolver.TryResolve(sessionId, out var ctrl) || ctrl == null)
            return false;

        if (ctrl.SimpleAudioVolume == null)
        {
            Log.Warning("TrySetVolume: SimpleAudioVolume null for Session={SessionId} — cannot control volume", sessionId);
            return false;
        }

        try
        {
            lock (GetSessionLock(sessionId))
            {
                if (!isRestore && _sessionStates.TryGetValue(sessionId, out var state))
                {
                    state.IsModified = true;
                }
                
                ctrl.SimpleAudioVolume.Volume = clamped;
                
                if (isRestore && _sessionStates.TryGetValue(sessionId, out var resState))
                {
                    resState.IsModified = false;
                }
            }
            Log.Information("Volume set Session={SessionId} → {Vol:P0}", sessionId, clamped);
            return true;
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            Log.Warning(ex, "TrySetVolume COMException Session={SessionId}", sessionId);
            return false;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "TrySetVolume failed Session={SessionId}", sessionId);
            return false;
        }
    }

    private static float EaseInOut(float t) =>
        t < 0.5f
            ? 2f * t * t
            : 1f - MathF.Pow(-2f * t + 2f, 2f) / 2f;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        foreach (var cts in _activeFades.Values)
        {
            cts.Cancel();
            cts.Dispose();
        }

        _activeFades.Clear();
    }
}

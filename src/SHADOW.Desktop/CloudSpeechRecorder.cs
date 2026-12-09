using System.IO;
using NAudio.Wave;

namespace SHADOW.Desktop;

internal sealed class CloudSpeechRecorder : IDisposable
{
    private readonly object _gate = new();
    private readonly WaveInEvent _capture;
    private readonly WaveFileWriter _writer;
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _disposed;
    private bool _started;
    private int _limitReached;
    private int _stopRequested;

    internal const int MaxRecordingBytes = 24 * 1024 * 1024;

    public string FilePath { get; }
    public bool LimitReached => Volatile.Read(ref _limitReached) == 1;

    internal static int GetSafeWriteLength(long currentLength, int requestedBytes)
    {
        if (currentLength < 0 || requestedBytes <= 0 || currentLength >= MaxRecordingBytes)
            return 0;
        var remaining = MaxRecordingBytes - currentLength;
        var bytesToWrite = (int)Math.Min(requestedBytes, remaining);
        // Mono 16-bit PCM requires complete two-byte samples.
        return bytesToWrite - bytesToWrite % 2;
    }

    public CloudSpeechRecorder(int deviceNumber)
    {
        FilePath = Path.Combine(Path.GetTempPath(), $"shadow-voice-{Guid.NewGuid():N}.wav");
        _capture = new WaveInEvent
        {
            DeviceNumber = deviceNumber,
            WaveFormat = new WaveFormat(16000, 16, 1),
            BufferMilliseconds = 100,
            NumberOfBuffers = 3
        };
        _writer = new WaveFileWriter(FilePath, _capture.WaveFormat);
        _capture.DataAvailable += Capture_DataAvailable;
        _capture.RecordingStopped += Capture_RecordingStopped;
    }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _capture.StartRecording();
        _started = true;
    }

    private void Capture_DataAvailable(object? sender, WaveInEventArgs e)
    {
        var stopAtLimit = false;
        lock (_gate)
        {
            if (_disposed || e.BytesRecorded <= 0 || LimitReached) return;

            var bytesToWrite = GetSafeWriteLength(_writer.Length, e.BytesRecorded);
            if (bytesToWrite > 0)
                _writer.Write(e.Buffer, 0, bytesToWrite);
            _writer.Flush();

            if (_writer.Length >= MaxRecordingBytes &&
                Interlocked.Exchange(ref _limitReached, 1) == 0)
                stopAtLimit = true;
        }

        if (stopAtLimit)
        {
            // Stop outside the capture callback's writer lock; the stopped event
            // will complete StopAsync and preserve a valid, bounded WAV file.
            ThreadPool.QueueUserWorkItem(_ =>
            {
                RequestStopRecording();
            });
        }
    }

    private void RequestStopRecording()
    {
        if (Interlocked.Exchange(ref _stopRequested, 1) != 0)
            return;
        try { _capture.StopRecording(); }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    private void Capture_RecordingStopped(object? sender, StoppedEventArgs e)
    {
        lock (_gate)
        {
            if (!_disposed) _writer.Flush();
            _stopped.TrySetResult();
        }
    }

    public async Task<string> StopAsync(CancellationToken cancellationToken = default)
    {
        if (_started && !_stopped.Task.IsCompleted)
        {
            RequestStopRecording();
            await _stopped.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        }
        lock (_gate)
        {
            _writer.Flush();
            _writer.Dispose();
            _disposed = true;
        }
        _capture.DataAvailable -= Capture_DataAvailable;
        _capture.RecordingStopped -= Capture_RecordingStopped;
        _capture.Dispose();
        return FilePath;
    }

    public void Dispose()
    {
        if (_disposed) return;
        try
        {
            if (_started && !_stopped.Task.IsCompleted)
            {
                RequestStopRecording();
                _stopped.Task.Wait(TimeSpan.FromSeconds(2));
            }
        }
        catch (InvalidOperationException) { }
        lock (_gate)
        {
            if (!_disposed)
            {
                _writer.Dispose();
                _disposed = true;
            }
        }
        _capture.DataAvailable -= Capture_DataAvailable;
        _capture.RecordingStopped -= Capture_RecordingStopped;
        _capture.Dispose();
        try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch { }
    }
}

using System.IO;
using NAudio.Wave;

namespace SHADOW.Desktop;

internal sealed class CloudSpeechRecorder : IDisposable
{
    internal const long MaximumRecordingBytes = 24L * 1024 * 1024;
    private readonly object _gate = new();
    private readonly WaveInEvent _capture;
    private readonly WaveFileWriter _writer;
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _disposed;
    private bool _started;
    private long _bytesWritten;
    private bool _limitExceeded;

    public string FilePath { get; }

    internal static int GetBytesToWrite(long bytesWritten, int incomingBytes)
    {
        if (bytesWritten < 0) throw new ArgumentOutOfRangeException(nameof(bytesWritten));
        if (incomingBytes <= 0) return 0;
        var remaining = MaximumRecordingBytes - Math.Min(bytesWritten, MaximumRecordingBytes);
        return (int)Math.Min(incomingBytes, remaining);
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
        lock (_gate)
        {
            if (_disposed || _limitExceeded || e.BytesRecorded <= 0) return;
            var bytesToWrite = GetBytesToWrite(_bytesWritten, e.BytesRecorded);
            if (bytesToWrite <= 0)
            {
                _limitExceeded = e.BytesRecorded > 0;
                return;
            }

            _writer.Write(e.Buffer, 0, bytesToWrite);
            _bytesWritten += bytesToWrite;
            if (bytesToWrite < e.BytesRecorded) _limitExceeded = true;
            _writer.Flush();
        }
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
            _capture.StopRecording();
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
        if (_limitExceeded)
            throw new InvalidOperationException("The voice recording reached SHADOW's 24 MB safety limit. Please record a shorter message.");
        return FilePath;
    }

    public void Dispose()
    {
        if (_disposed) return;
        try
        {
            if (_started && !_stopped.Task.IsCompleted)
            {
                _capture.StopRecording();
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

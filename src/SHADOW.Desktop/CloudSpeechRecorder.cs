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
    private bool _disposeStarted;
    private bool _started;
    private Exception? _recordingError;

    public string FilePath { get; }
    public Exception? RecordingError
    {
        get { lock (_gate) return _recordingError; }
    }
    public event Action<Exception>? RecordingFailed;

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
        Exception? failure = null;
        lock (_gate)
        {
            if (_disposed || e.BytesRecorded <= 0) return;
            try
            {
                _writer.Write(e.Buffer, 0, e.BytesRecorded);
                _writer.Flush();
            }
            catch (Exception ex)
            {
                _recordingError = MicrophoneFailurePolicy.PreserveFirst(_recordingError, ex);
                failure = _recordingError;
            }
        }

        if (failure is not null)
        {
            MicrophoneFailurePolicy.NotifySafely(RecordingFailed, failure);
            try { _capture.StopRecording(); }
            catch (Exception ex)
            {
                lock (_gate)
                    _recordingError = MicrophoneFailurePolicy.PreserveFirst(_recordingError, ex);
            }
        }
    }

    private void Capture_RecordingStopped(object? sender, StoppedEventArgs e)
    {
        Exception? failure = e.Exception;
        lock (_gate)
        {
            if (!_disposed)
            {
                try { _writer.Flush(); }
                catch (Exception ex) { failure ??= ex; }
            }

            if (failure is not null)
                _recordingError = MicrophoneFailurePolicy.PreserveFirst(_recordingError, failure);

            failure = _recordingError;
            _stopped.TrySetResult();
        }

        if (failure is not null)
            MicrophoneFailurePolicy.NotifySafely(RecordingFailed, failure);
    }

    public async Task<string> StopAsync(CancellationToken cancellationToken = default)
    {
        Exception? recordingError = null;
        var wasCancelled = false;

        try
        {
            if (_started && !_stopped.Task.IsCompleted)
            {
                _capture.StopRecording();
                await _stopped.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            wasCancelled = true;
        }
        catch (Exception ex)
        {
            recordingError = ex;
        }
        finally
        {
            lock (_gate)
            {
                recordingError = MicrophoneFailurePolicy.PreserveFirst(_recordingError, recordingError);
                if (!_disposed)
                {
                    if (recordingError is null)
                    {
                        try { _writer.Flush(); }
                        catch (Exception ex)
                        {
                            recordingError = MicrophoneFailurePolicy.PreserveFirst(recordingError, ex);
                        }
                    }

                    try { _writer.Dispose(); }
                    catch (Exception ex)
                    {
                        recordingError = MicrophoneFailurePolicy.PreserveFirst(recordingError, ex);
                    }
                    finally { _disposed = true; }
                }
            }

            _capture.DataAvailable -= Capture_DataAvailable;
            _capture.RecordingStopped -= Capture_RecordingStopped;
            try { _capture.Dispose(); }
            catch (Exception ex)
            {
                recordingError = MicrophoneFailurePolicy.PreserveFirst(recordingError, ex);
            }
        }

        if (wasCancelled)
            throw new OperationCanceledException("Microphone recording was cancelled and discarded.", cancellationToken);

        if (recordingError is not null)
            throw new InvalidOperationException(
                "The microphone recording could not be finalized safely. The recording was discarded and was not uploaded.",
                recordingError);

        return FilePath;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed || _disposeStarted) return;
            _disposeStarted = true;
        }

        Exception? cleanupError = null;
        if (_started && !_stopped.Task.IsCompleted)
        {
            cleanupError = MicrophoneFailurePolicy.RunCleanupSafely(
                cleanupError,
                _capture.StopRecording,
                () => _stopped.Task.Wait(TimeSpan.FromSeconds(2)));
        }

        lock (_gate)
        {
            if (!_disposed)
            {
                _disposed = true;
                cleanupError = MicrophoneFailurePolicy.RunCleanupSafely(cleanupError, _writer.Dispose);
            }
        }

        cleanupError = MicrophoneFailurePolicy.RunCleanupSafely(
            cleanupError,
            () => _capture.DataAvailable -= Capture_DataAvailable,
            () => _capture.RecordingStopped -= Capture_RecordingStopped,
            _capture.Dispose,
            () => { if (File.Exists(FilePath)) File.Delete(FilePath); });

        if (cleanupError is not null)
            AppLog.Warning("voice.microphone.dispose_cleanup_failed", cleanupError);
    }
}

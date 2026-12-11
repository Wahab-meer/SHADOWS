using System.IO;
using NAudio.Wave;

namespace SHADOW.Desktop;

internal sealed class MicrophoneAudioStream : Stream
{
    private readonly object _lifecycleGate = new();
    private readonly WaveInEvent _capture;
    private readonly BufferedWaveProvider _buffer;
    private readonly AutoResetEvent _dataAvailable = new(false);
    private int _completed;
    private int _disposed;
    private bool _started;
    private Exception? _recordingError;

    public Exception? RecordingError => Volatile.Read(ref _recordingError);

    public MicrophoneAudioStream(int deviceNumber)
    {
        _capture = new WaveInEvent
        {
            DeviceNumber = deviceNumber,
            WaveFormat = new WaveFormat(16000, 16, 1),
            BufferMilliseconds = 100,
            NumberOfBuffers = 3
        };

        _buffer = new BufferedWaveProvider(_capture.WaveFormat)
        {
            BufferDuration = TimeSpan.FromSeconds(2),
            DiscardOnBufferOverflow = true,
            ReadFully = false
        };

        _capture.DataAvailable += Capture_DataAvailable;
        _capture.RecordingStopped += Capture_RecordingStopped;
    }

    public void Start()
    {
        lock (_lifecycleGate)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0 ||
                Volatile.Read(ref _completed) != 0, this);
            _capture.StartRecording();
            _started = true;
        }
    }

    private void Capture_DataAvailable(object? sender, WaveInEventArgs e)
    {
        if (Volatile.Read(ref _completed) != 0 || e.BytesRecorded <= 0) return;
        try
        {
            _buffer.AddSamples(e.Buffer, 0, e.BytesRecorded);
            SignalReader();
        }
        catch (Exception ex)
        {
            RecordFailure(ex);
            Complete();
        }
    }

    private void Capture_RecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception is not null)
            RecordFailure(e.Exception);
        Complete();
    }

    private void RecordFailure(Exception exception) =>
        Interlocked.CompareExchange(ref _recordingError, exception, null);

    private void SignalReader()
    {
        try { _dataAvailable.Set(); }
        catch (ObjectDisposedException) { }
    }

    public void Complete()
    {
        lock (_lifecycleGate)
        {
            if (Interlocked.Exchange(ref _completed, 1) != 0)
            {
                SignalReader();
                return;
            }

            SignalReader();
            if (!_started) return;

            try { _capture.StopRecording(); }
            catch (InvalidOperationException) { }
            catch (Exception ex) { RecordFailure(ex); }
        }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (offset < 0 || count < 0 || offset > buffer.Length - count)
            throw new ArgumentOutOfRangeException(nameof(offset));
        if (count == 0) return 0;

        while (true)
        {
            var available = _buffer.BufferedBytes;
            if (available > 0)
            {
                var requested = Math.Min(count, available);
                requested -= requested % _capture.WaveFormat.BlockAlign;
                if (requested > 0)
                    return _buffer.Read(buffer, offset, requested);
            }

            if (Volatile.Read(ref _completed) != 0 || Volatile.Read(ref _disposed) != 0) return 0;
            try { _dataAvailable.WaitOne(250); }
            catch (ObjectDisposedException) when (Volatile.Read(ref _disposed) != 0) { return 0; }
        }
    }

    public override bool CanRead => Volatile.Read(ref _disposed) == 0;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            lock (_lifecycleGate)
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0)
                {
                    base.Dispose(disposing);
                    return;
                }
            }

            var cleanupError = MicrophoneFailurePolicy.RunCleanupSafely(
                null,
                Complete,
                () => _capture.DataAvailable -= Capture_DataAvailable,
                () => _capture.RecordingStopped -= Capture_RecordingStopped,
                _capture.Dispose,
                _dataAvailable.Dispose);
            if (cleanupError is not null)
                AppLog.Warning("voice.microphone.stream_cleanup_failed", cleanupError);
        }

        base.Dispose(disposing);
    }
}

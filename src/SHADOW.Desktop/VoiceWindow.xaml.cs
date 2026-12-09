using System;
using System.Diagnostics;
using System.IO;
using System.Speech.AudioFormat;
using System.Speech.Recognition;
using System.Speech.Synthesis;
using System.Windows;
using NAudio.Wave;

namespace SHADOW.Desktop;

public partial class VoiceWindow : Window
{
    private SpeechRecognitionEngine? _recognizer;
    private SpeechSynthesizer? _synthesizer;
    private MicrophoneAudioStream? _microphoneStream;
    private CloudSpeechRecorder? _cloudRecorder;
    private bool _isListening;
    private bool _isCloudTranscribing;
    private CancellationTokenSource? _speechPlaybackCancellation;

    private sealed record MicrophoneDevice(int DeviceNumber, string Name);

    public Action<string>? TranscriptSubmitted { get; set; }

    public VoiceWindow()
    {
        InitializeComponent();
        RefreshMicrophones();
        StartCloudButton.IsEnabled = AppSettingsStore.Load().EnableCloudSpeechRecognition;
        StopCloudButton.IsEnabled = false;
        DiscardCloudButton.IsEnabled = false;

        try
        {
            _synthesizer = new SpeechSynthesizer();
        }
        catch (Exception ex)
        {
            AppLog.Error("voice.synthesizer.initialize_failed", ex);
            StatusText.Text = "Text-to-speech is unavailable: " + ex.Message;
        }
    }

    private void RefreshMicrophones()
    {
        if (_isListening) return;

        try
        {
            var previous = MicrophoneChoice.SelectedValue as int?;
            var devices = Enumerable.Range(0, WaveInEvent.DeviceCount)
                .Select(index => new MicrophoneDevice(index, $"{WaveInEvent.GetCapabilities(index).ProductName} (Device {index + 1})"))
                .ToList();

            MicrophoneChoice.ItemsSource = devices;
            var selected = devices.FirstOrDefault(device => device.DeviceNumber == previous);
            MicrophoneChoice.SelectedItem = selected ?? devices.FirstOrDefault();
            StartButton.IsEnabled = devices.Count > 0;

            StatusText.Text = devices.Count == 0
                ? "No microphone input device was found. Connect a microphone and press Refresh."
                : $"Found {devices.Count} microphone device(s). Choose one, then press Start listening.";
        }
        catch (Exception ex)
        {
            AppLog.Error("voice.microphones.enumeration_failed", ex);
            MicrophoneChoice.ItemsSource = null;
            StartButton.IsEnabled = false;
            StatusText.Text = "Could not list microphone devices: " + ex.Message;
        }
    }

    private void OpenMicrophonePrivacy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:privacy-microphone")
            {
                UseShellExecute = true
            });
            StatusText.Text = "Windows microphone privacy settings opened. Enable microphone access and desktop-app access, then return and press Refresh.";
            AppLog.Info("voice.microphone_privacy.settings_opened");
        }
        catch (Exception ex)
        {
            AppLog.Error("voice.microphone_privacy.settings_failed", ex);
            StatusText.Text = "Could not open Windows microphone privacy settings. Open Settings > Privacy & security > Microphone manually.";
        }
    }

    private void RefreshMicrophones_Click(object sender, RoutedEventArgs e) => RefreshMicrophones();

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_isListening) return;
        if (_cloudRecorder is not null || _isCloudTranscribing)
        {
            StatusText.Text = "Stop the online recording first before starting local listening.";
            return;
        }
        if (MicrophoneChoice.SelectedItem is not MicrophoneDevice device)
        {
            StatusText.Text = "Select an available microphone first.";
            return;
        }

        var speechCulture = AppSettingsStore.Load().SpeechRecognitionCulture;
        try
        {
            var installedRecognizer = SpeechRecognitionEngine.InstalledRecognizers()
                .FirstOrDefault(item => string.Equals(item.Culture.Name, speechCulture, StringComparison.OrdinalIgnoreCase));
            if (installedRecognizer is null)
            {
                StatusText.Text = $"Windows does not have the {speechCulture} speech recognizer installed. Install that Windows speech language component or choose another installed language in SHADOW Settings. SHADOW will not silently interpret Urdu as Hindi or English.";
                AppLog.Info("voice.recognition.language_unavailable", speechCulture);
                return;
            }

            _recognizer = new SpeechRecognitionEngine(installedRecognizer);
            _recognizer.LoadGrammar(new DictationGrammar());
            _microphoneStream = new MicrophoneAudioStream(device.DeviceNumber);
            _recognizer.SetInputToAudioStream(
                _microphoneStream,
                new SpeechAudioFormatInfo(16000, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
            _recognizer.SpeechRecognized += Recognizer_SpeechRecognized;
            _recognizer.RecognizeCompleted += Recognizer_RecognizeCompleted;

            _microphoneStream.Start();
            _recognizer.RecognizeAsync(RecognizeMode.Multiple);
            _isListening = true;
            MicrophoneChoice.IsEnabled = false;
            StartButton.IsEnabled = false;
            StopButton.IsEnabled = true;
            StatusText.Text = $"Listening in {speechCulture} through {device.Name}… Press Stop when finished.";
            AppLog.Info("voice.listening.started", $"device={device.DeviceNumber}");
        }
        catch (Exception ex)
        {
            AppLog.Error("voice.listening.start_failed", ex);
            StatusText.Text = "Could not start microphone or speech recognition: " + ex.Message;
            CleanupRecognitionInput();
            StartButton.IsEnabled = MicrophoneChoice.Items.Count > 0;
        }
    }


    private void StartCloud_Click(object sender, RoutedEventArgs e)
    {
        if (_isListening || _cloudRecorder is not null || _isCloudTranscribing)
        {
            StatusText.Text = "Stop the current voice operation before starting another recording.";
            return;
        }

        var settings = AppSettingsStore.Load();
        if (!settings.EnableCloudSpeechRecognition)
        {
            StatusText.Text = "Online speech recognition is disabled. Open Settings and explicitly enable it first.";
            return;
        }

        if (MicrophoneChoice.SelectedItem is not MicrophoneDevice device)
        {
            StatusText.Text = "Select an available microphone first.";
            return;
        }

        string? apiKey;
        try { apiKey = WindowsCredentialStore.Read(); }
        catch (Exception ex)
        {
            StatusText.Text = "Could not read the saved provider key: " + ex.Message;
            return;
        }
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            StatusText.Text = "Save your AI provider API key in Settings before using online transcription.";
            return;
        }

        var consent = MessageBox.Show(
            this,
            $"SHADOW will record from the selected microphone. When you press Stop & transcribe, the recording will be sent over HTTPS to the AI provider configured in Settings for {settings.SpeechRecognitionCulture} transcription. The audio is not sent before you press Stop. Continue?",
            "Permission to send voice recording",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (consent != MessageBoxResult.Yes)
        {
            StatusText.Text = "Online recording cancelled. No audio was recorded or uploaded.";
            return;
        }

        try
        {
            _cloudRecorder = new CloudSpeechRecorder(device.DeviceNumber);
            _cloudRecorder.Start();
            MicrophoneChoice.IsEnabled = false;
            StartButton.IsEnabled = false;
            StartCloudButton.IsEnabled = false;
            StopCloudButton.IsEnabled = true;
            DiscardCloudButton.IsEnabled = true;
            StatusText.Text = $"Recording {settings.SpeechRecognitionCulture} audio locally through {device.Name}. Nothing is uploaded until you press Stop & transcribe.";
            AppLog.Info("voice.cloud_recording.started", $"device={device.DeviceNumber}");
        }
        catch (Exception ex)
        {
            AppLog.Error("voice.cloud_recording.start_failed", ex);
            _cloudRecorder?.Dispose();
            _cloudRecorder = null;
            MicrophoneChoice.IsEnabled = true;
            StartButton.IsEnabled = MicrophoneChoice.Items.Count > 0;
            StartCloudButton.IsEnabled = true;
            StopCloudButton.IsEnabled = false;
            DiscardCloudButton.IsEnabled = false;
            StatusText.Text = "Could not start online recording: " + ex.Message;
        }
    }

    private async void StopCloud_Click(object sender, RoutedEventArgs e)
    {
        if (_cloudRecorder is null || _isCloudTranscribing) return;

        var recorder = _cloudRecorder;
        _cloudRecorder = null;
        _isCloudTranscribing = true;
        StopCloudButton.IsEnabled = false;
        DiscardCloudButton.IsEnabled = false;
        StatusText.Text = "Finishing recording…";

        string? wavPath = null;
        try
        {
            wavPath = await recorder.StopAsync();
            var recordingLimitNote = recorder.LimitReached
                ? " The recording reached the 24 MB safety limit and was stopped automatically."
                : string.Empty;
            recorder.Dispose();
            var settings = AppSettingsStore.Load();
            var apiKey = WindowsCredentialStore.Read();
            if (string.IsNullOrWhiteSpace(apiKey))
                throw new InvalidOperationException("The saved API key is missing. Add it again in Settings.");

            StatusText.Text = $"Sending the confirmed recording securely for {settings.SpeechRecognitionCulture} transcription…";
            var transcript = await new CloudSpeechTranscriptionService().TranscribeAsync(
                wavPath,
                settings.ApiBaseUrl,
                apiKey,
                settings.CloudSpeechModel,
                settings.SpeechRecognitionCulture);
            TranscriptBox.AppendText(transcript + Environment.NewLine);
            TranscriptBox.ScrollToEnd();
            StatusText.Text = $"{settings.SpeechRecognitionCulture} transcription completed. Review the text before sending it to AI Chat.{recordingLimitNote}";
            AppLog.Info("voice.cloud_transcription.completed", $"characters={transcript.Length}");
        }
        catch (Exception ex)
        {
            AppLog.Error("voice.cloud_transcription.failed", ex);
            StatusText.Text = "Online transcription failed: " + ex.Message;
        }
        finally
        {
            wavPath ??= recorder.FilePath;
            recorder.Dispose();
            if (wavPath is not null)
            {
                try { if (File.Exists(wavPath)) File.Delete(wavPath); }
                catch (Exception ex) { AppLog.Warning("voice.cloud_recording.temp_cleanup_failed", ex); }
            }
            _isCloudTranscribing = false;
            MicrophoneChoice.IsEnabled = true;
            StartButton.IsEnabled = MicrophoneChoice.Items.Count > 0;
            StartCloudButton.IsEnabled = AppSettingsStore.Load().EnableCloudSpeechRecognition;
            StopCloudButton.IsEnabled = false;
            DiscardCloudButton.IsEnabled = false;
        }
    }

    private async void DiscardCloud_Click(object sender, RoutedEventArgs e)
    {
        if (_cloudRecorder is null || _isCloudTranscribing) return;

        var recorder = _cloudRecorder;
        _cloudRecorder = null;
        _isCloudTranscribing = true;
        StopCloudButton.IsEnabled = false;
        DiscardCloudButton.IsEnabled = false;
        StatusText.Text = "Stopping and securely discarding the local recording…";

        string? wavPath = null;
        try
        {
            wavPath = await recorder.StopAsync();
            recorder.Dispose();
            if (File.Exists(wavPath))
                File.Delete(wavPath);
            StatusText.Text = "Recording discarded. The audio was deleted locally and nothing was uploaded.";
            AppLog.Info("voice.cloud_recording.discarded", "audio was not uploaded");
        }
        catch (Exception ex)
        {
            AppLog.Error("voice.cloud_recording.discard_failed", ex);
            StatusText.Text = "Could not fully discard the recording: " + ex.Message;
        }
        finally
        {
            wavPath ??= recorder.FilePath;
            recorder.Dispose();
            if (File.Exists(wavPath))
            {
                try { File.Delete(wavPath); }
                catch (Exception ex) { AppLog.Warning("voice.cloud_recording.discard_cleanup_failed", ex); }
            }
            _isCloudTranscribing = false;
            MicrophoneChoice.IsEnabled = true;
            StartButton.IsEnabled = MicrophoneChoice.Items.Count > 0;
            StartCloudButton.IsEnabled = AppSettingsStore.Load().EnableCloudSpeechRecognition;
            StopCloudButton.IsEnabled = false;
            DiscardCloudButton.IsEnabled = false;
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (!_isListening) return;

        try
        {
            _microphoneStream?.Complete();
            _recognizer?.RecognizeAsyncCancel();
            StatusText.Text = "Stopping microphone…";
        }
        catch (Exception ex)
        {
            AppLog.Error("voice.listening.stop_failed", ex);
            StatusText.Text = "Could not stop microphone cleanly: " + ex.Message;
            CleanupRecognitionInput();
        }
    }

    private void Recognizer_SpeechRecognized(object? sender, SpeechRecognizedEventArgs e)
    {
        if (e.Result.Confidence < 0.45 || string.IsNullOrWhiteSpace(e.Result.Text))
            return;

        Dispatcher.BeginInvoke(new Action(() =>
        {
            TranscriptBox.AppendText(e.Result.Text + Environment.NewLine);
            TranscriptBox.ScrollToEnd();
        }));
    }

    private void Recognizer_RecognizeCompleted(object? sender, RecognizeCompletedEventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _isListening = false;
            CleanupRecognitionInput();
            MicrophoneChoice.IsEnabled = true;
            StartButton.IsEnabled = MicrophoneChoice.Items.Count > 0;
            StopButton.IsEnabled = false;

            if (e.Error is not null)
            {
                AppLog.Error("voice.recognition.failed", e.Error);
                StatusText.Text = "Recognition error: " + e.Error.Message;
            }
            else
            {
                StatusText.Text = "Stopped • Transcript is ready.";
            }
        }));
    }

    private void CleanupRecognitionInput()
    {
        try { _microphoneStream?.Complete(); } catch { }
        try { _microphoneStream?.Dispose(); } catch (Exception ex) { AppLog.Warning("voice.microphone.cleanup.failed", ex); }
        _microphoneStream = null;
        try { _recognizer?.Dispose(); } catch (Exception ex) { AppLog.Warning("voice.recognizer.cleanup.failed", ex); }
        _recognizer = null;
    }

    private async void Speak_Click(object sender, RoutedEventArgs e)
    {
        var text = TranscriptBox.Text.Trim();
        if (text.Length == 0)
        {
            StatusText.Text = "There is no transcript to speak yet.";
            return;
        }

        var settings = AppSettingsStore.Load();
        string? apiKey;
        try { apiKey = WindowsCredentialStore.Read(); }
        catch (Exception ex)
        {
            StatusText.Text = "Could not read the saved provider key: " + ex.Message;
            return;
        }
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            StatusText.Text = "Save your provider API key in Settings to use the natural Urdu voice.";
            return;
        }

        _speechPlaybackCancellation?.Cancel();
        _speechPlaybackCancellation?.Dispose();
        _speechPlaybackCancellation = new CancellationTokenSource();
        var token = _speechPlaybackCancellation.Token;
        try
        {
            StatusText.Text = "Creating a natural spoken reply…";
            var audio = await new CloudSpeechSynthesisService().SynthesizeAsync(
                text, settings.ApiBaseUrl, apiKey,
                settings.CloudSpeechSynthesisModel, settings.CloudSpeechVoice, token);
            token.ThrowIfCancellationRequested();
            StatusText.Text = "Playing natural voice…";
            using var audioStream = new MemoryStream(audio, writable: false);
            using var reader = new Mp3FileReader(audioStream);
            using var output = new WaveOutEvent();
            output.Init(reader);
            output.Play();
            while (output.PlaybackState == PlaybackState.Playing)
            {
                token.ThrowIfCancellationRequested();
                await Task.Delay(100, token);
            }
            StatusText.Text = "Voice playback completed.";
            AppLog.Info("voice.cloud_speech.completed", $"characters={text.Length}; voice={settings.CloudSpeechVoice}");
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Voice playback stopped.";
        }
        catch (Exception ex)
        {
            AppLog.Error("voice.cloud_speech.failed", ex);
            StatusText.Text = "Natural voice failed: " + ex.Message;
        }
    }

    private void Clear_Click(object sender, RoutedEventArgs e) => TranscriptBox.Clear();

    private void SendToChat_Click(object sender, RoutedEventArgs e)
    {
        var prompt = TranscriptBox.Text.Trim();
        if (prompt.Length == 0)
        {
            StatusText.Text = "Record or type a transcript first.";
            return;
        }

        if (TranscriptSubmitted is not null)
        {
            TranscriptSubmitted(prompt);
            Close();
            return;
        }

        var chat = new ChatWindow { Owner = this, InitialPrompt = prompt };
        chat.ShowDialog();
    }

    protected override void OnClosed(EventArgs e)
    {
        try
        {
            _microphoneStream?.Complete();
            _recognizer?.RecognizeAsyncCancel();
            CleanupRecognitionInput();
            _cloudRecorder?.Dispose();
            _cloudRecorder = null;
            _speechPlaybackCancellation?.Cancel();
            _speechPlaybackCancellation?.Dispose();
            _speechPlaybackCancellation = null;
            _synthesizer?.SpeakAsyncCancelAll();
            _synthesizer?.Dispose();
        }
        catch (Exception ex)
        {
            AppLog.Warning("voice.cleanup.failed", ex);
        }

        base.OnClosed(e);
    }
}

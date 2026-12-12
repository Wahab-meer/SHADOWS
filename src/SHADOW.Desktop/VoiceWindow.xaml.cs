using System;
using System.Diagnostics;
using System.IO;
using System.Speech.AudioFormat;
using System.Speech.Recognition;
using System.Speech.Synthesis;
using System.Windows;
using System.Windows.Threading;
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
    private bool _isSpeaking;
    private bool _pushToTalkActive;
    private CancellationTokenSource? _speechPlaybackCancellation;
    private readonly DispatcherTimer _microphoneMonitor = new() { Interval = TimeSpan.FromSeconds(3) };
    private string _microphoneDeviceSignature = string.Empty;

    public Action<string>? TranscriptSubmitted { get; set; }

    public VoiceWindow()
    {
        InitializeComponent();
        RefreshMicrophones();
        _microphoneMonitor.Tick += MicrophoneMonitor_Tick;
        Loaded += (_, _) => _microphoneMonitor.Start();
        StopCloudButton.IsEnabled = false;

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
            var devices = MicrophoneDeviceDiscovery.Discover(
                WaveInEvent.DeviceCount,
                index => WaveInEvent.GetCapabilities(index).ProductName,
                (index, exception) => AppLog.Warning("voice.microphones.device_unavailable", $"device={index}; {exception.GetType().Name}"));
            var displayDevices = devices
                .Select(device => new MicrophoneInputDevice(device.DeviceNumber, $"{device.Name} (Device {device.DeviceNumber + 1})"))
                .ToList();

            _microphoneDeviceSignature = MicrophoneDeviceDiscovery.CreateSignature(devices);
            MicrophoneChoice.ItemsSource = displayDevices;
            var selected = displayDevices.FirstOrDefault(device => device.DeviceNumber == previous);
            MicrophoneChoice.SelectedItem = selected ?? displayDevices.FirstOrDefault();
            StartButton.IsEnabled = displayDevices.Count > 0;
            PushToTalkButton.IsEnabled = displayDevices.Count > 0;
            StartCloudButton.IsEnabled = VoiceOperationPolicy.CanOfferCloudCapture(
                displayDevices.Count > 0, AppSettingsStore.Load().EnableCloudSpeechRecognition, _cloudRecorder is not null, _isCloudTranscribing);

            StatusText.Text = displayDevices.Count == 0
                ? "No microphone input device was found. Voice capture is unavailable, but you can type or paste a command in the transcript area and send it to AI Chat."
                : $"Found {displayDevices.Count} microphone device(s). Choose one, then press Start listening.";
        }
        catch (Exception ex)
        {
            AppLog.Error("voice.microphones.enumeration_failed", ex);
            _microphoneDeviceSignature = "unavailable";
            MicrophoneChoice.ItemsSource = null;
            StartButton.IsEnabled = false;
            PushToTalkButton.IsEnabled = false;
            StartCloudButton.IsEnabled = false;
            StatusText.Text = "Could not list microphone devices: " + ex.Message + " You can still type or paste a command in the transcript area and send it to AI Chat.";
        }
    }

    private void MicrophoneMonitor_Tick(object? sender, EventArgs e)
    {
        // Do not enumerate devices while an audio stream is active or being transcribed.
        if (_isListening || _cloudRecorder is not null || _isCloudTranscribing || !IsLoaded)
            return;

        try
        {
            var devices = MicrophoneDeviceDiscovery.Discover(
                WaveInEvent.DeviceCount,
                index => WaveInEvent.GetCapabilities(index).ProductName,
                (index, exception) => AppLog.Warning("voice.microphones.device_unavailable", $"device={index}; {exception.GetType().Name}"));
            var signature = MicrophoneDeviceDiscovery.CreateSignature(devices);
            if (string.Equals(signature, _microphoneDeviceSignature, StringComparison.Ordinal))
                return;

            RefreshMicrophones();
            AppLog.Info("voice.microphones.device_change_detected", $"devices={MicrophoneChoice.Items.Count}");
        }
        catch (Exception ex)
        {
            // A transient driver enumeration failure must not close the Voice window.
            AppLog.Warning("voice.microphones.monitor_failed", ex);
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
        if (!VoiceOperationPolicy.CanStartCapture(_isListening, _cloudRecorder is not null, _isCloudTranscribing, _isSpeaking))
        {
            StatusText.Text = "Stop the online recording first before starting local listening.";
            return;
        }
        if (MicrophoneChoice.SelectedItem is not MicrophoneInputDevice device)
        {
            StatusText.Text = "Select an available microphone first.";
            return;
        }

        var speechCulture = AppSettingsStore.Load().SpeechRecognitionCulture;
        if (string.Equals(speechCulture, "auto", StringComparison.OrdinalIgnoreCase))
        {
            StatusText.Text = "Automatic language detection is available with online transcription. Choose a specific installed language for local listening.";
            return;
        }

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
            AssistantRuntime.SetState(AssistantRuntimeState.Listening);
            MicrophoneChoice.IsEnabled = false;
            StartButton.IsEnabled = false;
            StopButton.IsEnabled = true;
            StatusText.Text = _pushToTalkActive
                ? $"Listening in {speechCulture} through {device.Name}… Release Hold to talk to stop."
                : $"Listening in {speechCulture} through {device.Name}… Press Stop when finished.";
            if (!_pushToTalkActive) PushToTalkButton.IsEnabled = false;
            AppLog.Info("voice.listening.started", $"device={device.DeviceNumber}");
        }
        catch (Exception ex)
        {
            AppLog.Error("voice.listening.start_failed", ex);
            StatusText.Text = "Could not start microphone or speech recognition: " + ex.Message;
            CleanupRecognitionInput();
            AssistantRuntime.SetState(AssistantRuntimeState.Idle);
            StartButton.IsEnabled = MicrophoneChoice.Items.Count > 0;
            PushToTalkButton.IsEnabled = MicrophoneChoice.Items.Count > 0;
        }
    }

    private void PushToTalk_Pressed(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_isListening || _cloudRecorder is not null || _isCloudTranscribing)
            return;

        if (sender is not UIElement element || !element.CaptureMouse())
        {
            StatusText.Text = "Could not capture the Hold to talk button. Try pressing it again.";
            return;
        }

        _pushToTalkActive = true;
        Start_Click(sender, e);
        e.Handled = true;
    }

    private void PushToTalk_Released(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!_pushToTalkActive)
            return;

        _pushToTalkActive = false;
        if (_isListening)
            Stop_Click(sender, e);
        if (sender is UIElement element && element.IsMouseCaptured)
            element.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void PushToTalk_LostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_pushToTalkActive)
            return;

        _pushToTalkActive = false;
        if (_isListening)
            Stop_Click(sender, e);
    }

    private void StartCloud_Click(object sender, RoutedEventArgs e)
    {
        if (!VoiceOperationPolicy.CanStartCapture(_isListening, _cloudRecorder is not null, _isCloudTranscribing, _isSpeaking))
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
            "SHADOW will record from the selected microphone. When you press Stop & transcribe, the recording will be sent over HTTPS to the AI provider configured in Settings for speech transcription using the language selected in Settings. The audio is not sent before you press Stop. Continue?",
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
            _cloudRecorder.RecordingFailed += CloudRecorder_RecordingFailed;
            _cloudRecorder.Start();
            AssistantRuntime.SetState(AssistantRuntimeState.Listening);
            MicrophoneChoice.IsEnabled = false;
            StartButton.IsEnabled = false;
            StartCloudButton.IsEnabled = false;
            StopCloudButton.IsEnabled = true;
            StatusText.Text = $"Recording audio locally through {device.Name}. Nothing is uploaded until you press Stop & transcribe.";
            AppLog.Info("voice.cloud_recording.started", $"device={device.DeviceNumber}");
        }
        catch (Exception ex)
        {
            AppLog.Error("voice.cloud_recording.start_failed", ex);
            if (_cloudRecorder is not null)
                _cloudRecorder.RecordingFailed -= CloudRecorder_RecordingFailed;
            _cloudRecorder?.Dispose();
            _cloudRecorder = null;
            MicrophoneChoice.IsEnabled = true;
            StartButton.IsEnabled = MicrophoneChoice.Items.Count > 0;
            StartCloudButton.IsEnabled = VoiceOperationPolicy.CanOfferCloudCapture(
                MicrophoneChoice.Items.Count > 0, AppSettingsStore.Load().EnableCloudSpeechRecognition, false, false);
            StopCloudButton.IsEnabled = false;
            StatusText.Text = "Could not start online recording: " + ex.Message;
        }
    }

    private void CloudRecorder_RecordingFailed(Exception exception)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            AppLog.Error("voice.cloud_recording.device_failed", exception);
            StatusText.Text = "Microphone stopped unexpectedly. Press Stop & transcribe to discard this recording; it will not be uploaded.";
        }));
    }

    private async void StopCloud_Click(object sender, RoutedEventArgs e)
    {
        if (_cloudRecorder is null || _isCloudTranscribing) return;

        var recorder = _cloudRecorder;
        _cloudRecorder = null;
        _isCloudTranscribing = true;
        AssistantRuntime.SetState(AssistantRuntimeState.Thinking);
        StopCloudButton.IsEnabled = false;
        StatusText.Text = "Finishing recording…";

        string? wavPath = null;
        try
        {
            wavPath = await recorder.StopAsync();
            recorder.Dispose();
            var settings = AppSettingsStore.Load();
            var apiKey = WindowsCredentialStore.Read();
            if (string.IsNullOrWhiteSpace(apiKey))
                throw new InvalidOperationException("The saved API key is missing. Add it again in Settings.");

            StatusText.Text = "Sending the confirmed recording securely for speech transcription…";
            var transcript = await new CloudSpeechTranscriptionService().TranscribeAsync(
                wavPath,
                settings.ApiBaseUrl,
                apiKey,
                settings.CloudSpeechModel, settings.SpeechRecognitionCulture);
            TranscriptBox.AppendText(transcript + Environment.NewLine);
            TranscriptBox.ScrollToEnd();
            StatusText.Text = "Speech transcription completed. Review the text before sending it to AI Chat.";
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
            AssistantRuntime.SetState(AssistantRuntimeState.Idle);
            MicrophoneChoice.IsEnabled = true;
            StartButton.IsEnabled = MicrophoneChoice.Items.Count > 0;
            StartCloudButton.IsEnabled = VoiceOperationPolicy.CanOfferCloudCapture(
                MicrophoneChoice.Items.Count > 0, AppSettingsStore.Load().EnableCloudSpeechRecognition, false, false);
            StopCloudButton.IsEnabled = false;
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
            ResetLocalListeningState();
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
        var microphoneError = _microphoneStream?.RecordingError;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            ResetLocalListeningState();

            if (microphoneError is not null)
            {
                AppLog.Error("voice.microphone.device_failed", microphoneError);
                StatusText.Text = "Microphone stopped unexpectedly: " + microphoneError.Message + " Connect or select a working device, then press Refresh.";
            }
            else if (e.Error is not null)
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

    private void ResetLocalListeningState()
    {
        _isListening = false;
        _pushToTalkActive = false;
        AssistantRuntime.SetState(AssistantRuntimeState.Idle);
        CleanupRecognitionInput();
        MicrophoneChoice.IsEnabled = true;
        StartButton.IsEnabled = MicrophoneChoice.Items.Count > 0;
        PushToTalkButton.IsEnabled = MicrophoneChoice.Items.Count > 0;
        StopButton.IsEnabled = false;
    }

    private void CleanupRecognitionInput()
    {
        try { _microphoneStream?.Complete(); }
        catch (Exception ex) { AppLog.Warning("voice.microphone.complete_during_cleanup.failed", ex); }
        try { _microphoneStream?.Dispose(); } catch (Exception ex) { AppLog.Warning("voice.microphone.cleanup.failed", ex); }
        _microphoneStream = null;
        try { _recognizer?.Dispose(); } catch (Exception ex) { AppLog.Warning("voice.recognizer.cleanup.failed", ex); }
        _recognizer = null;
    }

    private async void Speak_Click(object sender, RoutedEventArgs e)
    {
        if (!VoiceOperationPolicy.CanStartSpeech(_isListening, _cloudRecorder is not null, _isCloudTranscribing))
        {
            StatusText.Text = "Stop microphone recording or transcription before speaking.";
            return;
        }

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
        var playbackCancellation = new CancellationTokenSource();
        _speechPlaybackCancellation = playbackCancellation;
        _isSpeaking = true;
        StopSpeakingButton.IsEnabled = true;
        var token = playbackCancellation.Token;
        AssistantRuntime.SetState(AssistantRuntimeState.Speaking);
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
        finally
        {
            // An interrupted playback must not reset the runtime while its replacement is still speaking.
            if (ReferenceEquals(_speechPlaybackCancellation, playbackCancellation))
            {
                _isSpeaking = false;
                _speechPlaybackCancellation = null;
                StopSpeakingButton.IsEnabled = false;
                playbackCancellation.Dispose();
                AssistantRuntime.SetState(AssistantRuntimeState.Idle);
            }
        }
    }

    private void StopSpeaking_Click(object sender, RoutedEventArgs e)
    {
        if (_speechPlaybackCancellation is null || _speechPlaybackCancellation.IsCancellationRequested)
            return;

        StopSpeakingButton.IsEnabled = false;
        StatusText.Text = "Stopping voice playback…";
        AppLog.Info("voice.cloud_speech.stop_requested");
        _speechPlaybackCancellation.Cancel();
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
        _microphoneMonitor.Stop();
        _microphoneMonitor.Tick -= MicrophoneMonitor_Tick;
        var playbackCancellation = _speechPlaybackCancellation;
        _speechPlaybackCancellation = null;
        var cloudRecorder = _cloudRecorder;
        _cloudRecorder = null;
        var synthesizer = _synthesizer;
        _synthesizer = null;

        var cleanupError = MicrophoneFailurePolicy.RunCleanupSafely(
            null,
            () =>
            {
                _pushToTalkActive = false;
                if (PushToTalkButton.IsMouseCaptured)
                    PushToTalkButton.ReleaseMouseCapture();
            },
            () => _recognizer?.RecognizeAsyncCancel(),
            CleanupRecognitionInput,
            () => cloudRecorder?.Dispose(),
            () => playbackCancellation?.Cancel(),
            () => playbackCancellation?.Dispose(),
            () => AssistantRuntime.SetState(AssistantRuntimeState.Idle),
            () => synthesizer?.SpeakAsyncCancelAll(),
            () => synthesizer?.Dispose());

        if (cleanupError is not null)
            AppLog.Warning("voice.cleanup.failed", cleanupError);

        base.OnClosed(e);
    }
}

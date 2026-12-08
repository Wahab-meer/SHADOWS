using System;
using System.Diagnostics;
using System.Speech.AudioFormat;
using System.Speech.Recognition;
using System.Speech.Synthesis;
using System.Globalization;
using System.Windows;
using NAudio.Wave;

namespace SHADOW.Desktop;

public partial class VoiceWindow : Window
{
    private SpeechRecognitionEngine? _recognizer;
    private SpeechSynthesizer? _synthesizer;
    private MicrophoneAudioStream? _microphoneStream;
    private bool _isListening;

    private sealed record MicrophoneDevice(int DeviceNumber, string Name);

    public VoiceWindow()
    {
        InitializeComponent();
        RefreshMicrophones();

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
                AppLog.Warning("voice.recognition.language_unavailable", speechCulture);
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

    private void Speak_Click(object sender, RoutedEventArgs e)
    {
        var text = TranscriptBox.Text.Trim();
        if (text.Length == 0)
        {
            StatusText.Text = "There is no transcript to speak yet.";
            return;
        }

        if (_synthesizer is null)
        {
            StatusText.Text = "Text-to-speech is unavailable on this Windows installation.";
            return;
        }

        try
        {
            var responseLanguage = AppSettingsStore.Load().ResponseLanguage;
            var voiceCulture = responseLanguage == "auto" ? "ur-PK" : responseLanguage;
            var installedVoice = _synthesizer.GetInstalledVoices()
                .FirstOrDefault(item => item.Enabled && string.Equals(item.VoiceInfo.Culture.Name, voiceCulture, StringComparison.OrdinalIgnoreCase));
            if (installedVoice is null)
            {
                StatusText.Text = $"No installed Windows speech voice matches {voiceCulture}. Text replies still work; install a matching voice in Windows language settings to speak them aloud.";
                return;
            }
            _synthesizer.SelectVoice(installedVoice.VoiceInfo.Name);
            _synthesizer.SpeakAsyncCancelAll();
            _synthesizer.SpeakAsync(text);
            StatusText.Text = "Speaking transcript…";
            AppLog.Info("voice.speech.started", $"characters={text.Length}");
        }
        catch (Exception ex)
        {
            AppLog.Error("voice.speech.failed", ex);
            StatusText.Text = "Text-to-speech error: " + ex.Message;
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

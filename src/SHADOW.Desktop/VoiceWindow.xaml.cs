using System;
using System.Speech.Recognition;
using System.Speech.Synthesis;
using System.Windows;

namespace SHADOW.Desktop;

public partial class VoiceWindow : Window
{
    private SpeechRecognitionEngine? _recognizer;
    private SpeechSynthesizer? _synthesizer;
    private bool _isListening;

    public VoiceWindow()
    {
        InitializeComponent();
        try
        {
            _synthesizer = new SpeechSynthesizer();
        }
        catch (Exception ex)
        {
            AppLog.Error("voice.synthesizer.initialize_failed", ex);
            StatusText.Text = "Text-to-speech is unavailable: " + ex.Message;
        }

        try
        {
            _recognizer = new SpeechRecognitionEngine();
            _recognizer.LoadGrammar(new DictationGrammar());
            _recognizer.SetInputToDefaultAudioDevice();
            _recognizer.SpeechRecognized += Recognizer_SpeechRecognized;
            _recognizer.RecognizeCompleted += Recognizer_RecognizeCompleted;
            StatusText.Text = "Ready • Default Windows microphone selected.";
            StartButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            AppLog.Error("voice.initialize.failed", ex);
            StatusText.Text = "Voice recognition is unavailable: " + ex.Message;
            StartButton.IsEnabled = false;
        }
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_recognizer is null || _isListening)
            return;

        try
        {
            _recognizer.RecognizeAsync(RecognizeMode.Multiple);
            _isListening = true;
            StartButton.IsEnabled = false;
            StopButton.IsEnabled = true;
            StatusText.Text = "Listening… Speak clearly, then press Stop.";
            AppLog.Info("voice.listening.started");
        }
        catch (Exception ex)
        {
            AppLog.Error("voice.listening.start_failed", ex);
            StatusText.Text = "Could not start microphone: " + ex.Message;
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (_recognizer is null || !_isListening)
            return;

        try
        {
            _recognizer.RecognizeAsyncCancel();
            StatusText.Text = "Stopping microphone…";
        }
        catch (Exception ex)
        {
            AppLog.Error("voice.listening.stop_failed", ex);
            StatusText.Text = "Could not stop microphone: " + ex.Message;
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
            StartButton.IsEnabled = _recognizer is not null;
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
            if (_isListening)
                _recognizer?.RecognizeAsyncCancel();
            _recognizer?.Dispose();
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

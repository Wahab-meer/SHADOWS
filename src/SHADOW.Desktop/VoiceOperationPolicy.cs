namespace SHADOW.Desktop;

internal static class VoiceOperationPolicy
{
    public static bool CanStartCapture(bool localListening, bool cloudRecording, bool cloudTranscribing, bool speaking) =>
        !localListening && !cloudRecording && !cloudTranscribing && !speaking;

    public static bool CanStartSpeech(bool localListening, bool cloudRecording, bool cloudTranscribing) =>
        !localListening && !cloudRecording && !cloudTranscribing;
}

using System.Runtime.Versioning;
using System.Speech.Recognition;
using System.Text;

namespace Webignite.Tools;

/// <summary>
/// Turns a voice note (a WAV file) into words on this PC with Windows' own speech engine: nothing is sent anywhere.
/// It writes down what it hears, roughly; the person reads the tasks made from it before any is added. Other kinds
/// of recording (a phone's .m4a or .ogg) need saving as WAV first, or the phone's own written-out words pasted in.
/// </summary>
public static class VoiceNoteReader
{
    /// <summary>Whether this PC can write a voice note out (Windows with a speech engine installed).</summary>
    public static bool CanRead
    {
        get
        {
            if (!OperatingSystem.IsWindows())
                return false;
            try
            {
                return SpeechRecognitionEngine.InstalledRecognizers().Count > 0;
            }
            catch (Exception e) when (e is PlatformNotSupportedException or InvalidOperationException or TypeInitializationException)
            {
                return false;
            }
        }
    }

    /// <summary>The words in a WAV recording, or null with nothing heard.</summary>
    [SupportedOSPlatform("windows")]
    public static async Task<string?> ReadAsync(string wavPath, CancellationToken cancel)
    {
        var words = new StringBuilder();
        var finished = new TaskCompletionSource();
        using var engine = new SpeechRecognitionEngine();
        engine.LoadGrammar(new DictationGrammar());
        engine.SetInputToWaveFile(wavPath);
        engine.SpeechRecognized += (_, e) => words.Append(e.Result.Text).Append(". ");
        engine.RecognizeCompleted += (_, e) => finished.TrySetResult();
        engine.RecognizeAsync(RecognizeMode.Multiple);
        using (cancel.Register(() => engine.RecognizeAsyncCancel()))
            await finished.Task.WaitAsync(TimeSpan.FromMinutes(10), cancel);
        var text = words.ToString().Trim();
        return text.Length == 0 ? null : text;
    }
}

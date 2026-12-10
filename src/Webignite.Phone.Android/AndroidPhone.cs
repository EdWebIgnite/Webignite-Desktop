using System.Security.Cryptography;
using Android.App;
using Android.Content;
using AndroidX.Biometric;
using AndroidX.Core.Content;
using AndroidX.Fragment.App;
using Webignite.Data;
using Xamarin.Google.MLKit.Vision.Barcode.Common;
using Xamarin.Google.MLKit.Vision.CodeScanner;

namespace Webignite.Phone.Android;

/// <summary>What the phone gives Ignis: its private folder, its key store, the fingerprint prompt, Google's QR scanner and the mail viewer.</summary>
internal sealed class AndroidPhone(Context app, Func<FragmentActivity?> activity) : IPhone
{
    private readonly Lazy<AndroidSecretStore> secrets = new(() => new AndroidSecretStore(Path.Combine(app.FilesDir!.AbsolutePath, "ignis")));

    public string DataFolder => Path.Combine(app.FilesDir!.AbsolutePath, "ignis");

    public ISecretStore Secrets => secrets.Value;

    /// <summary>
    /// The database key, made the first time and kept locked by the key store. A database without its key is never
    /// given a new one, which would make everything in it unreadable: as on the PC, that stops with a clear message.
    /// </summary>
    public byte[] VaultKey()
    {
        Directory.CreateDirectory(DataFolder);
        var path = Path.Combine(DataFolder, "vault.key");
        if (File.Exists(path))
            return KeyStoreLock.Unlock(File.ReadAllBytes(path));
        if (File.Exists(Path.Combine(DataFolder, "ignis-phone.db")))
            throw new InvalidOperationException("Ignis's data on this phone can't be unlocked. Remove the app's data in Android's settings and add your mailbox again.");
        var key = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(path, KeyStoreLock.Lock(key));
        return key;
    }

    public bool CanLock => (app.GetSystemService(Context.KeyguardService) as KeyguardManager)?.IsDeviceSecure == true;

    public Task<bool> UnlockAsync()
    {
        if (activity() is not { } host)
            return Task.FromResult(false);
        var answer = new TaskCompletionSource<bool>();
        var builder = new BiometricPrompt.PromptInfo.Builder()
            .SetTitle("Unlock Ignis")
            .SetSubtitle("Use your fingerprint, face or the phone's PIN");
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
            builder.SetAllowedAuthenticators(BiometricManager.Authenticators.BiometricWeak | BiometricManager.Authenticators.DeviceCredential);
        else
#pragma warning disable CA1422, CS0618 // Android 10 has no other way to offer the PIN beside the fingerprint.
            builder.SetDeviceCredentialAllowed(true);
#pragma warning restore CA1422, CS0618
        var prompt = new BiometricPrompt(host, ContextCompat.GetMainExecutor(host)!, new Answer(answer));
        prompt.Authenticate(builder.Build());
        return answer.Task;
    }

    public Task<string?> ScanQrAsync()
    {
        if (activity() is not { } host)
            return Task.FromResult<string?>(null);
        var answer = new TaskCompletionSource<string?>();
        var options = new GmsBarcodeScannerOptions.Builder().SetBarcodeFormats(Barcode.FormatQrCode)!.Build();
        var scan = GmsBarcodeScanning.GetClient(host, options).StartScan();
        var listener = new Scanned(answer);
        scan.AddOnSuccessListener(listener);
        scan.AddOnFailureListener(listener);
        scan.AddOnCanceledListener(listener);
        return answer.Task;
    }

    public IMailViewer NewMailViewer() => new AndroidMailViewer(activity() ?? app, OpenLink);

    public void OpenLink(Uri link)
    {
        if (link.Scheme is not ("http" or "https" or "mailto" or "tel"))
            return;
        var open = new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(link.AbsoluteUri));
        open.AddFlags(ActivityFlags.NewTask);
        app.StartActivity(open);
    }

    private sealed class Answer(TaskCompletionSource<bool> answer) : BiometricPrompt.AuthenticationCallback
    {
        public override void OnAuthenticationSucceeded(BiometricPrompt.AuthenticationResult result) => answer.TrySetResult(true);

        public override void OnAuthenticationError(int errorCode, Java.Lang.ICharSequence errString) => answer.TrySetResult(false);
    }

    private sealed class Scanned(TaskCompletionSource<string?> answer) : Java.Lang.Object,
        global::Android.Gms.Tasks.IOnSuccessListener, global::Android.Gms.Tasks.IOnFailureListener, global::Android.Gms.Tasks.IOnCanceledListener
    {
        public void OnSuccess(Java.Lang.Object? result) => answer.TrySetResult((result as Barcode)?.RawValue);

        public void OnFailure(Java.Lang.Exception e) => answer.TrySetResult(null);

        public void OnCanceled() => answer.TrySetResult(null);
    }
}

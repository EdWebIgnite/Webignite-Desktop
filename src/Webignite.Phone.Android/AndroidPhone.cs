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

    public int Version => (int)Package().LongVersionCode;

    public string VersionName => Package().VersionName ?? "";

    public string DeviceName => ("Ignis on " + global::Android.OS.Build.Manufacturer + " " + global::Android.OS.Build.Model).Trim();

    private global::Android.Content.PM.PackageInfo Package()
    {
        var packages = app.PackageManager!;
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            return packages.GetPackageInfo(app.PackageName!, global::Android.Content.PM.PackageManager.PackageInfoFlags.Of(0L))!;
#pragma warning disable CA1422, CS0618 // Before Android 13 there's only the older way to ask.
        return packages.GetPackageInfo(app.PackageName!, (global::Android.Content.PM.PackageInfoFlags)0)!;
#pragma warning restore CA1422, CS0618
    }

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

    public IMailViewer NewMailViewer() => new AndroidMailViewer(activity() ?? app, link =>
    {
        // Through the app's frame, so a mail link opens here and a link nothing opens is said.
        if (PhoneApp.Shell is { } shell)
            shell.OpenLink(link);
        else
            OpenLink(link);
    });

    public bool OpenLink(Uri link)
    {
        if (link.Scheme is not ("http" or "https" or "mailto" or "tel" or "geo"))
            return false;
        var open = new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(link.AbsoluteUri));
        open.AddFlags(ActivityFlags.NewTask);
        try
        {
            app.StartActivity(open);
            return true;
        }
        catch (ActivityNotFoundException)
        {
            return false;
        }
    }

    private static Avalonia.Platform.Storage.IStorageProvider? Storage =>
        PhoneApp.View is { } view ? Avalonia.Controls.TopLevel.GetTopLevel(view)?.StorageProvider : null;

    /// <summary>Android's own file picker: phone storage, Downloads, Google Drive and anything else that offers files.</summary>
    public async Task<IReadOnlyList<PickedFile>> PickFilesAsync()
    {
        if (Storage is not { } storage)
            return [];
        var files = await storage.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions { Title = "Attach files", AllowMultiple = true });
        var picked = new List<PickedFile>();
        foreach (var file in files)
        {
            await using var read = await file.OpenReadAsync();
            using var data = new MemoryStream();
            await read.CopyToAsync(data);
            picked.Add(new PickedFile(file.Name, data.ToArray()));
            file.Dispose();
        }
        return picked;
    }

    /// <summary>Android's save screen, so the person picks the folder (Downloads, Drive) and can change the name.</summary>
    public async Task<bool> SaveFileAsync(string name, byte[] data)
    {
        if (Storage is not { } storage)
            return false;
        using var file = await storage.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions { Title = "Save", SuggestedFileName = name });
        if (file is null)
            return false;
        await using var write = await file.OpenWriteAsync();
        await write.WriteAsync(data);
        return true;
    }

    /// <summary>
    /// Opens a file in the app the phone uses for its kind. It is written to the app's cache (emptied first, so only
    /// the one being opened is ever there) and handed over through the file provider, which lets that app read it.
    /// </summary>
    public Task OpenFileAsync(string name, string contentType, byte[] data)
    {
        var folder = new DirectoryInfo(Path.Combine(app.CacheDir!.AbsolutePath, "open"));
        if (folder.Exists)
            folder.Delete(recursive: true);
        folder.Create();
        var safe = string.Concat(Path.GetFileName(name).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var path = Path.Combine(folder.FullName, safe.Length > 0 ? safe : "attachment");
        File.WriteAllBytes(path, data);
        var uri = FileProvider.GetUriForFile(app, "za.co.webignite.ignis.files", new Java.IO.File(path));
        var open = new Intent(Intent.ActionView);
        open.SetDataAndType(uri, string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);
        open.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.NewTask);
        // Throws when no app on the phone opens this kind of file; the reader then says to save it instead.
        (activity() as Context ?? app).StartActivity(open);
        return Task.CompletedTask;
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

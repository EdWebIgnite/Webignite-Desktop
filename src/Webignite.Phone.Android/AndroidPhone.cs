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

    public bool CanNotify => (app.GetSystemService(Context.NotificationService) as NotificationManager)?.AreNotificationsEnabled() != false;

    public void OpenNotificationSettings()
    {
        var open = new Intent(global::Android.Provider.Settings.ActionAppNotificationSettings);
        open.PutExtra(global::Android.Provider.Settings.ExtraAppPackage, app.PackageName);
        open.AddFlags(ActivityFlags.NewTask);
        app.StartActivity(open);
    }

    public bool CanLock => (app.GetSystemService(Context.KeyguardService) as KeyguardManager)?.IsDeviceSecure == true;

    public Task<bool> UnlockAsync()
    {
        if (activity() is not { } host)
            return Task.FromResult(false);
        var answer = new TaskCompletionSource<bool>();
        var builder = new BiometricPrompt.PromptInfo.Builder()
            .SetTitle("Quotes and invoices")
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
            // Its size is asked first: a video of a few hundred MB read into memory only to be refused would end the app,
            // and the mail being written with it.
            if ((await file.GetBasicPropertiesAsync()).Size is > Webignite.Core.Mail.OutgoingRules.MaxAttachmentBytes)
            {
                PhoneApp.Shell?.Tell($"{file.Name} is too big to email (18 MB at most), so it wasn't attached.", problem: true);
                file.Dispose();
                continue;
            }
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

    public void LookAgainAt(DateTimeOffset when) => MailCheckWorker.ScheduleAt(app, when);

    public void RemindAt(DateTimeOffset? when) => ReminderNotes.WakeAt(app, when);

    public void DrawWidgets() => Task.Run(() => HomeWidgets.DrawAsync(app)).Forget("Drawing the widgets");

    /// <summary>The phone's own camera app takes it, into a file of Ignis's own that goes once it's read.</summary>
    public async Task<PickedFile?> TakePhotoAsync()
    {
        if (activity() is not MainActivity host)
            return null;
        var folder = Directory.CreateDirectory(Path.Combine(app.CacheDir!.AbsolutePath, "open"));
        var path = Path.Combine(folder.FullName, "photo.jpg");
        File.Delete(path);
        var into = FileProvider.GetUriForFile(app, "za.co.webignite.ignis.files", new Java.IO.File(path));
        var take = new Intent(global::Android.Provider.MediaStore.ActionImageCapture);
        take.PutExtra(global::Android.Provider.MediaStore.ExtraOutput, into);
        take.AddFlags(ActivityFlags.GrantWriteUriPermission | ActivityFlags.GrantReadUriPermission);
        if (!await host.AskAsync(take) || !File.Exists(path) || new FileInfo(path).Length == 0)
            return null;
        var data = await Task.Run(() => Smaller(File.ReadAllBytes(path)));
        File.Delete(path);
        return new PickedFile(DateTime.Now.ToString("'Photo' yyyy-MM-dd HH.mm.ss", System.Globalization.CultureInfo.InvariantCulture) + ".jpg", data);
    }

    // A phone's photo is 5 MB and more; at 2 000 dots across it still shows everything a mail needs, in well under one.
    private static byte[] Smaller(byte[] photo)
    {
        const int across = 2000;
        var size = new global::Android.Graphics.BitmapFactory.Options { InJustDecodeBounds = true };
        global::Android.Graphics.BitmapFactory.DecodeByteArray(photo, 0, photo.Length, size);
        var longest = Math.Max(size.OutWidth, size.OutHeight);
        if (longest <= across)
            return photo;
        using var source = global::Android.Graphics.ImageDecoder.CreateSource(Java.Nio.ByteBuffer.Wrap(photo)!);
        // Decoded this way round too: the camera only notes which way up it was held.
        using var smaller = global::Android.Graphics.ImageDecoder.DecodeBitmap(source, new To((double)across / longest));
        using var data = new MemoryStream();
        smaller.Compress(global::Android.Graphics.Bitmap.CompressFormat.Jpeg!, 85, data);
        return data.ToArray();
    }

    private sealed class To(double scale) : Java.Lang.Object, global::Android.Graphics.ImageDecoder.IOnHeaderDecodedListener
    {
        public void OnHeaderDecoded(global::Android.Graphics.ImageDecoder decoder, global::Android.Graphics.ImageDecoder.ImageInfo info, global::Android.Graphics.ImageDecoder.Source source) =>
            decoder.SetTargetSize((int)(info.Size.Width * scale), (int)(info.Size.Height * scale));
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

        // Google Play services fetches the scanner the first time it is asked for, and until it has come, or on a phone
        // without Play services, asking fails. Said, as otherwise the Scan button seems to do nothing.
        public void OnFailure(Java.Lang.Exception e)
        {
            global::Android.Util.Log.Warn("Ignis", "The QR scanner: " + e.Message);
            PhoneApp.Shell?.Tell("The QR scanner isn't ready yet. Google Play services fetches it the first time, which needs a connection. Try again in a minute.", problem: true);
            answer.TrySetResult(null);
        }

        public void OnCanceled() => answer.TrySetResult(null);
    }
}

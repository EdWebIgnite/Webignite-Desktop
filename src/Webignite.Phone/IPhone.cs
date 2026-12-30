using Avalonia.Controls;
using Webignite.Data;

namespace Webignite.Phone;

/// <summary>
/// What only the phone can do, given by the Android app (<c>Webignite.Phone.Android</c>). Screenshots and tests use
/// a stand-in, so the screens never reach Android directly.
/// </summary>
public interface IPhone
{
    /// <summary>The installed app's number, which goes up with each release; GitHub's build sets it.</summary>
    int Version { get; }

    /// <summary>The installed app's version as people see it, such as 0.1.42.</summary>
    string VersionName { get; }

    /// <summary>What the sync server calls this phone in the list of signed-in devices, e.g. "Ignis on Samsung SM-A546E".</summary>
    string DeviceName { get; }

    /// <summary>The app's own folder, which only Ignis can read.</summary>
    string DataFolder { get; }

    /// <summary>The 32-byte key the database is locked with, kept by the phone's key store.</summary>
    byte[] VaultKey();

    /// <summary>Mailbox passwords, locked by the phone's key store.</summary>
    ISecretStore Secrets { get; }

    /// <summary>Whether the phone has a fingerprint, face or screen lock Ignis can ask for.</summary>
    bool CanLock { get; }

    /// <summary>Asks for the fingerprint, face or the phone's PIN; true once the person is let in.</summary>
    Task<bool> UnlockAsync();

    /// <summary>Opens the phone's QR scanner; the text in the code, or null when the person backed out.</summary>
    Task<string?> ScanQrAsync();

    /// <summary>Something to show a mail's HTML in: Android's built-in viewer on the phone.</summary>
    IMailViewer NewMailViewer();

    /// <summary>Opens a link in the app the phone has for it: the browser, the dialler, maps. False when there's none.</summary>
    bool OpenLink(Uri link);

    /// <summary>Lets the person pick files on the phone to attach; none when they back out.</summary>
    Task<IReadOnlyList<PickedFile>> PickFilesAsync();

    /// <summary>Lets the person save a file where they choose (Downloads, Drive); true once it's saved.</summary>
    Task<bool> SaveFileAsync(string name, byte[] data);

    /// <summary>Has Android run the look for mail at this time too, open or not, for a snoozed mail or one set to go later.</summary>
    void LookAgainAt(DateTimeOffset when);

    /// <summary>Has Android wake Ignis at this time to say a reminder (<see cref="PhoneReminders"/>), open or not; null for none. One at a time: the next asked for takes the place of the last.</summary>
    void RemindAt(DateTimeOffset? when);

    /// <summary>Whether Android lets Ignis show notifications. Once turned off, or refused twice when asked, new mail and reminders never show and Android doesn't ask again.</summary>
    bool CanNotify { get; }

    /// <summary>Opens Android's own page with Ignis's notifications, the one place they can be let through again.</summary>
    void OpenNotificationSettings();

    /// <summary>What the widgets on the home screen show has changed (<see cref="PhoneWidgets"/>): they're drawn again.</summary>
    void DrawWidgets();

    /// <summary>Takes a photo with the phone's camera app; null when the person backed out.</summary>
    Task<PickedFile?> TakePhotoAsync();

    /// <summary>Opens a file in whatever app on the phone shows that kind (a PDF viewer, Photos, Word).</summary>
    Task OpenFileAsync(string name, string contentType, byte[] data);
}

/// <summary>A file picked on the phone, read in full.</summary>
public sealed record PickedFile(string Name, byte[] Data);

/// <summary>Shows one mail's HTML. Made when the reader opens and disposed when it closes, which frees the viewer.</summary>
public interface IMailViewer : IDisposable
{
    Control View { get; }

    void Show(string html, bool pictures);

    /// <summary>
    /// Its screen is coming in (<see cref="Controls.ScreenChange"/>): out of sight while the screen before fades out,
    /// then fading in, sliding from <paramref name="fromX"/> to its place all the while.
    /// </summary>
    void Arrive(double fromX, TimeSpan takes);

    /// <summary>Its screen is going: fades out as that does, sliding to <paramref name="toX"/>.</summary>
    void Leave(double toX, TimeSpan takes);

    /// <summary>Its screen lies still: all in sight, in its place.</summary>
    void Rest();
}

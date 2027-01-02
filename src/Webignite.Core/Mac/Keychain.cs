using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Webignite.Core.Mac;

/// <summary>
/// One secret in the Mac's Keychain, under the signed-in person: what Credential Manager is on Windows. The Mac asks
/// before it hands a secret to a program it doesn't know yet, and every update of Ignis counts as one, so new keys
/// are kept through <see cref="KeychainTool"/>. This reads the ones from before that.
/// </summary>
[SupportedOSPlatform("macos")]
public static class Keychain
{
    private const string Security = "/System/Library/Frameworks/Security.framework/Security";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const int NotFound = -25300;
    private const int AlreadyThere = -25299;

    [DllImport(Security)]
    private static extern int SecItemAdd(IntPtr attributes, IntPtr result);

    [DllImport(Security)]
    private static extern int SecItemCopyMatching(IntPtr query, out IntPtr result);

    [DllImport(CoreFoundation)]
    private static extern void CFRelease(IntPtr thing);

    /// <summary>The secret, or null when there is none. Throws <see cref="KeychainException"/> when the Mac won't give it.</summary>
    public static byte[]? Read(string service, string account) => InPool(() =>
    {
        var query = Entry(service, account);
        Put(query, "kSecReturnData", Constant(CoreFoundation, "kCFBooleanTrue"));
        var status = SecItemCopyMatching(query, out var data);
        if (status == NotFound)
            return null;
        if (status != 0)
            throw new KeychainException(status);
        try
        {
            var bytes = new byte[(int)ObjC.Send(data, "length")];
            Marshal.Copy(ObjC.Send(data, "bytes"), bytes, 0, bytes.Length);
            return bytes;
        }
        finally
        {
            CFRelease(data);
        }
    });

    /// <summary>Adds the secret. False, changing nothing, when there is one already: another program just made it.</summary>
    public static bool Add(string service, string account, byte[] secret) => InPool(() =>
    {
        var held = GCHandle.Alloc(secret, GCHandleType.Pinned);
        try
        {
            var entry = Entry(service, account);
            Put(entry, "kSecValueData", ObjC.Send(ObjC.Class("NSData"), "dataWithBytes:length:", held.AddrOfPinnedObject(), secret.Length));
            var status = SecItemAdd(entry, IntPtr.Zero);
            return status switch
            {
                0 => true,
                AlreadyThere => false,
                _ => throw new KeychainException(status),
            };
        }
        finally
        {
            held.Free();
        }
    });

    private static IntPtr Entry(string service, string account)
    {
        var entry = ObjC.Send(ObjC.Class("NSMutableDictionary"), "dictionary");
        Put(entry, "kSecClass", Constant(Security, "kSecClassGenericPassword"));
        Put(entry, "kSecAttrService", ObjC.Text(service));
        Put(entry, "kSecAttrAccount", ObjC.Text(account));
        return entry;
    }

    private static void Put(IntPtr entry, string name, IntPtr value) => ObjC.Send(entry, "setObject:forKey:", value, Constant(Security, name));

    private static IntPtr Constant(string library, string name) =>
        Marshal.ReadIntPtr(NativeLibrary.GetExport(NativeLibrary.Load(library), name));

    // The connector has no window, so nothing else loads Foundation or clears up the Mac's passing objects for it.
    private static T InPool<T>(Func<T> work)
    {
        ObjC.Load("Foundation");
        var pool = ObjC.New("NSAutoreleasePool");
        try
        {
            return work();
        }
        finally
        {
            ObjC.Send(pool, "drain");
        }
    }
}

/// <summary>The Mac wouldn't open the Keychain for Ignis, usually because the person clicked Deny.</summary>
public sealed class KeychainException(int status) : InvalidOperationException(
    $"The Mac didn't let Ignis use its key in the Keychain (code {status}). Nothing was changed. " +
    "Start Ignis again, and when the Mac asks, type your Mac password and click Always Allow.");

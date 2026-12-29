using Android.App;

namespace Webignite.Phone.Android;

/// <summary>Work Android runs while Ignis may be closed: with the open app's services when it's running, otherwise its own, let go of afterwards.</summary>
internal static class InBackground
{
    /// <param name="work">What to do with them.</param>
    /// <param name="otherwise">The answer when Ignis was never set up on this phone.</param>
    public static async Task<T> WithServicesAsync<T>(Func<PhoneServices, Task<T>> work, T otherwise)
    {
        if (PhoneApp.Shell?.Services is { } open)
            return await work(open);
        var phone = PhoneApp.Phone ?? new AndroidPhone(Application.Context, () => null);
        if (!File.Exists(Path.Combine(phone.DataFolder, "ignis-phone.db")))
            return otherwise;
        await using var services = new PhoneServices(phone);
        return await work(services);
    }
}

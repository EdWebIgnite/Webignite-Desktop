using System.Runtime.CompilerServices;
using Webignite.Data;

namespace Webignite;

/// <summary>
/// Every test project has this file in it. Before the first test, the saved passwords, the data folder, Documents,
/// Downloads, OneDrive and the client folders are swapped for empty ones of its own, so the tests can be run on a PC
/// that Ignis is used on. They once replaced a real backup password.
/// </summary>
internal static class ThrowawayPc
{
#pragma warning disable CA2255 // It has to be in place before any test, whichever runs first.
    [ModuleInitializer]
    internal static void Use() => OwnPlaces.UseThrowaway("webignite-tests-pc-");
#pragma warning restore CA2255
}

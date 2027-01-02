using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace Webignite.Core.Mac;

/// <summary>
/// One secret in the Keychain, made and read by the Mac's own <c>security</c> program. The Mac ties an entry to the
/// exact build that made it, unless an Apple account stands behind the app, so one that Ignis makes itself is asked
/// about again after every update, and by the connector. An entry made by <c>security</c> opens to <c>security</c>
/// without a question, whichever version asks it to. The cost: so can any other program this person runs, as with
/// Windows' own lock (docs/mac.md).
/// </summary>
public sealed class KeychainTool(Func<IReadOnlyList<string>, string?, (int Code, string Said)> run)
{
    private const int AlreadyThere = 45;
    private const int NotFound = 44;
    private const int NoAnswer = -1;

    // Long enough to type the Mac's password if the Keychain itself is locked.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    public KeychainTool()
        : this(Run)
    {
    }

    /// <summary>The secret, or null when there is none. Throws <see cref="KeychainException"/> when it can't be read.</summary>
    public byte[]? Read(string service, string account)
    {
        var (code, said) = run(["find-generic-password", "-s", service, "-a", account, "-w"], null);
        if (code == NotFound)
            return null;
        var secret = new byte[said.Length];
        return code == 0 && Convert.TryFromBase64String(said.Trim(), secret, out var length) && length > 0
            ? secret[..length]
            : throw new KeychainException(code);
    }

    /// <summary>Adds the secret. False, changing nothing, when there is one already.</summary>
    public bool Add(string service, string account, byte[] secret)
    {
        // Typed into the program, not put on its command line, where every program on the Mac could see it.
        var (code, _) = run(["-i"], string.Create(CultureInfo.InvariantCulture,
            $"add-generic-password -s \"{service}\" -a \"{account}\" -w {Convert.ToBase64String(secret)}\n"));
        return code switch
        {
            0 => true,
            AlreadyThere => false,
            _ => throw new KeychainException(code),
        };
    }

    private static (int Code, string Said) Run(IReadOnlyList<string> arguments, string? typed)
    {
        try
        {
            using var tool = Process.Start(new ProcessStartInfo("/usr/bin/security", arguments)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            })!;
            tool.ErrorDataReceived += (_, _) => { };
            tool.BeginErrorReadLine();
            var said = tool.StandardOutput.ReadToEndAsync();
            tool.StandardInput.Write(typed);
            tool.StandardInput.Close();
            if (tool.WaitForExit(Limit) && said.Wait(Limit))
                return (tool.ExitCode, said.Result);
            tool.Kill();
            return (NoAnswer, "");
        }
        catch (Exception e) when (e is Win32Exception or IOException or AggregateException or InvalidOperationException)
        {
            return (NoAnswer, "");
        }
    }
}
